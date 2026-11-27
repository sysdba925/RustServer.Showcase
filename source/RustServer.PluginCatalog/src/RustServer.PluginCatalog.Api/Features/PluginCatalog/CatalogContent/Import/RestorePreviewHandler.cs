using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class RestorePreviewHandler
{
    private readonly CatalogContentPreviewInputReader _inputReader;
    private readonly CatalogContentNormalizer _normalizer;
    private readonly CatalogContentMissingMediaFilter _missingMediaFilter;
    private readonly CatalogContentMediaValidator _mediaValidator;
    private readonly CatalogContentRelationshipValidator _relationshipValidator;
    private readonly CatalogImportOrchestrator _orchestrator;

    public RestorePreviewHandler(IPluginMediaContentValidator mediaContentValidator, CatalogImportOrchestrator orchestrator)
    {
        _orchestrator = orchestrator;
        _inputReader = new CatalogContentPreviewInputReader(mediaContentValidator);
        _normalizer = new CatalogContentNormalizer();
        _missingMediaFilter = new CatalogContentMissingMediaFilter();
        _mediaValidator = new CatalogContentMediaValidator();
        _relationshipValidator = new CatalogContentRelationshipValidator();
    }

    public async Task<CatalogResult<CatalogRestorePreview>> HandleAsync(
        Stream content,
        string? contentType,
        CancellationToken cancellationToken)
    {
        try
        {
            var preparation = await PrepareAsync(content, contentType, cancellationToken);
            if (preparation.Preview.Summary.Status == CatalogRestorePreviewStatus.Error)
            {
                return CatalogResult<CatalogRestorePreview>.Success(preparation.Preview);
            }

            var check = await _orchestrator.PreviewAsync(preparation.Normalized.Prepared, cancellationToken);
            var plugins = preparation.Preview.Plugins.Select((plugin, index) => new CatalogRestorePreviewPlugin(
                plugin.PluginId, plugin.Name, plugin.Issues,
                preparation.Normalized.Plugins[index].Id is { } id && check.PluginsToAdd.Contains(id)
                    ? "Add" : "Skip")).ToArray();
            var preview = new CatalogRestorePreview(
                preparation.Preview.Summary, plugins, preparation.Preview.GlobalIssues, check.Outcome);
            return CatalogResult<CatalogRestorePreview>.Success(preview);
        }
        catch (CatalogContentInputException exception)
        {
            return CatalogResult<CatalogRestorePreview>.Fail(CreateFailure(exception));
        }
    }

    internal async Task<CatalogContentImportPreparation> PrepareAsync(
        Stream content, string? contentType, CancellationToken cancellationToken,
        bool retainOriginals = false)
    {
        var input = await _inputReader.ReadAsync(content, contentType, cancellationToken, retainOriginals);
        _missingMediaFilter.Apply(input);
        var normalized = _normalizer.Normalize(input);
        _mediaValidator.Validate(input, normalized);
        _relationshipValidator.Validate(normalized);
        var preview = CreatePreview(normalized, input.Document);
        if (preview.Summary.Status != CatalogRestorePreviewStatus.Error)
        {
            normalized.Prepared.ConnectRelationships(normalized.Plugins);
        }

        return new CatalogContentImportPreparation(input, normalized, preview);
    }

    private static CatalogRestorePreview CreatePreview(
        CatalogContentNormalizationResult normalized, CatalogContentDocument document)
    {
        var plugins = normalized.Plugins
            .Select((plugin, index) => new CatalogRestorePreviewPlugin(
                GetPreviewPluginId(plugin, document.Plugins[index]),
                plugin.Name,
                plugin.Issues.ToArray()))
            .ToArray();
        var globalIssues = normalized.GlobalIssues.ToArray();
        var overallStatus = ResolveOverallStatus(plugins, globalIssues);
        var summary = new CatalogRestorePreviewSummary(
            overallStatus,
            plugins.Length,
            plugins.Count(plugin => plugin.Status == CatalogRestorePreviewStatus.OK),
            plugins.Count(plugin => plugin.Status == CatalogRestorePreviewStatus.Warning),
            plugins.Count(plugin => plugin.Status == CatalogRestorePreviewStatus.Error),
            globalIssues.Length);

        return new CatalogRestorePreview(summary, plugins, globalIssues);
    }

    private static Guid? GetPreviewPluginId(CatalogContentPluginState plugin, CatalogContentRecord? source)
    {
        // A JSON skeleton has no persistent ID until Commit; do not expose a temporary UUID.
        if (source is null
            || !source.Fields.TryGetValue("id", out var id)
            || id.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return plugin.Id;
    }

    private static CatalogRestorePreviewStatus ResolveOverallStatus(
        IReadOnlyList<CatalogRestorePreviewPlugin> plugins,
        IReadOnlyList<CatalogRestorePreviewIssue> globalIssues)
    {
        if (plugins.Any(plugin => plugin.Status == CatalogRestorePreviewStatus.Error)
            || globalIssues.Any(issue => issue.IsError))
        {
            return CatalogRestorePreviewStatus.Error;
        }

        return plugins.Any(plugin => plugin.Status == CatalogRestorePreviewStatus.Warning)
               || globalIssues.Count > 0
            ? CatalogRestorePreviewStatus.Warning
            : CatalogRestorePreviewStatus.OK;
    }

    internal static CatalogFailure CreateFailure(CatalogContentInputException exception)
    {
        return exception.Kind switch
        {
            CatalogContentInputFailureKind.TooLarge => CatalogFailures.TransferInputTooLarge(),
            CatalogContentInputFailureKind.UnsupportedMediaType => CatalogFailures.UnsupportedTransferMediaType(),
            _ => CatalogFailures.InvalidTransferInput(exception.Message)
        };
    }
}
