namespace RustServer.PluginCatalog.Api.Features.PluginCatalog;

public enum CatalogFailureKind
{
    Validation,
    NotFound,
    Conflict,
    UnprocessableEntity,
    PayloadTooLarge,
    UnsupportedMediaType,
    Unavailable
}

public sealed record CatalogFailure(
    CatalogFailureKind Kind,
    string Code,
    string Title,
    string Detail);

public sealed class CatalogResult<T>
{
    private CatalogResult(T? value, CatalogFailure? failure)
    {
        Value = value;
        Failure = failure;
    }

    public T? Value { get; }

    public CatalogFailure? Failure { get; }

    public bool IsSuccess => Failure is null;

    public static CatalogResult<T> Success(T value) => new(value, null);

    public static CatalogResult<T> Fail(CatalogFailure failure) => new(default, failure);
}

public static class CatalogFailures
{
    public static CatalogFailure Validation(string detail) =>
        new(CatalogFailureKind.Validation, "validation_failed", "The request is invalid.", detail);

    public static CatalogFailure PluginNotFound() =>
        new(CatalogFailureKind.NotFound, "plugin_not_found", "Plugin was not found.", "No catalog plugin has the requested ID.");

    public static CatalogFailure SourceNotFound() =>
        new(CatalogFailureKind.NotFound, "source_not_found", "Plugin source was not found.", "No source belonging to the requested plugin has the requested ID.");

    public static CatalogFailure SlugConflict() =>
        new(CatalogFailureKind.Conflict, "slug_conflict", "Slug is already in use.", "Another catalog plugin already uses this slug.");

    public static CatalogFailure ScriptNameConflict() =>
        new(CatalogFailureKind.Conflict, "script_name_conflict", "Script name already in use.", "Another catalog plugin uses this file name.");

    public static CatalogFailure PluginHasNoSources() =>
        new(CatalogFailureKind.UnprocessableEntity, "plugin_has_no_sources", "Plugin has no sources.", "Configure a source before refreshing the plugin version.");

    public static CatalogFailure VersionProviderNotSupported() =>
        new(CatalogFailureKind.UnprocessableEntity, "version_provider_not_supported", "Source URL is not supported.", "No registered version provider supports the first plugin source URL.");

    public static CatalogFailure VersionProviderReturnedNoUsableVersion() =>
        new(CatalogFailureKind.UnprocessableEntity, "version_provider_returned_no_usable_version", "Version provider returned no usable version.", "The provider did not return a non-empty supported version value.");

    public static CatalogFailure CodeflingPluginNotFound() =>
        new(CatalogFailureKind.UnprocessableEntity, "codefling_plugin_not_found", "Plugin not found on Codefling.", "Plugin was not found on Codefling. Check the plugin name and source URL.");

    public static CatalogFailure CodeflingUnavailable(string detail) =>
        new(CatalogFailureKind.Unavailable, "codefling_unavailable", "Codefling is unavailable.", detail);

    public static CatalogFailure UmodPluginNotFound(string detail) =>
        new(CatalogFailureKind.UnprocessableEntity, "umod_plugin_not_found", "Plugin not found on uMod.", detail);

    public static CatalogFailure UmodUnavailable(string detail) =>
        new(CatalogFailureKind.Unavailable, "umod_unavailable", "uMod is unavailable.", detail);

    public static CatalogFailure RustHqPluginNotFound(string detail) =>
        new(CatalogFailureKind.UnprocessableEntity, "rusthq_plugin_not_found", "Plugin not found on RustHQ.", detail);

    public static CatalogFailure RustHqUnavailable(string detail) =>
        new(CatalogFailureKind.Unavailable, "rusthq_unavailable", "RustHQ is unavailable.", detail);

    public static CatalogFailure RogueDepotPluginNotFound(string detail) =>
        new(CatalogFailureKind.UnprocessableEntity, "rogue_depot_plugin_not_found", "Plugin not found on RogueDepot.", detail);

    public static CatalogFailure RogueDepotUnavailable(string detail) =>
        new(CatalogFailureKind.Unavailable, "rogue_depot_unavailable", "RogueDepot is unavailable.", detail);

    public static CatalogFailure LoneDesignPluginNotFound(string detail) =>
        new(CatalogFailureKind.UnprocessableEntity, "lone_design_plugin_not_found", "Plugin not found on Lone.Design.", detail);

    public static CatalogFailure LoneDesignUnavailable(string detail) =>
        new(CatalogFailureKind.Unavailable, "lone_design_unavailable", "Lone.Design is unavailable.", detail);

    public static CatalogFailure OnlyPluginsPluginNotFound(string detail) =>
        new(CatalogFailureKind.UnprocessableEntity, "onlyplugins_plugin_not_found", "Plugin not found on OnlyPlugins.", detail);

    public static CatalogFailure OnlyPluginsUnavailable(string detail) =>
        new(CatalogFailureKind.Unavailable, "onlyplugins_unavailable", "OnlyPlugins is unavailable.", detail);

    public static CatalogFailure MediaNotFound() =>
        new(CatalogFailureKind.NotFound, "media_not_found", "Plugin media was not found.", "No media belonging to the requested plugin has the requested ID.");

    public static CatalogFailure MediaIsNotIcon() =>
        new(CatalogFailureKind.Conflict, "media_is_not_icon", "Media cannot be selected as an icon.", "Only media with kind Icon can be selected as the plugin icon.");

    public static CatalogFailure ExternalMediaHasNoContent() =>
        new(CatalogFailureKind.Conflict, "external_media_has_no_content", "External media has no local content.", "Open the media accessUrl directly instead of requesting catalog content.");

    public static CatalogFailure UploadTooLarge() =>
        new(CatalogFailureKind.PayloadTooLarge, "upload_too_large", "The upload is too large.", "The uploaded file exceeds the configured media size limit.");

    public static CatalogFailure TransferInputTooLarge() =>
        new(CatalogFailureKind.PayloadTooLarge, "transfer_input_too_large", "The transfer input is too large.", "The request or ZIP archive exceeds the supported transfer input limit.");

    public static CatalogFailure UnsupportedTransferMediaType() =>
        new(CatalogFailureKind.UnsupportedMediaType, "unsupported_transfer_media_type", "The transfer media type is not supported.", "Only application/json and application/zip transfer inputs are supported.");

    public static CatalogFailure InvalidTransferInput(string detail) =>
        new(CatalogFailureKind.Validation, "invalid_transfer_input", "The transfer input is invalid.", detail);

    public static CatalogFailure UnsupportedMediaType() =>
        new(CatalogFailureKind.UnsupportedMediaType, "unsupported_media_type", "The media type is not supported.", "Only PNG, JPEG, WebP and GIF image uploads are supported.");

    public static CatalogFailure MediaStorageUnavailable() =>
        new(CatalogFailureKind.Unavailable, "media_storage_unavailable", "Media storage is unavailable.", "The server could not store the uploaded media.");

    public static CatalogFailure MediaContentUnavailable() =>
        new(CatalogFailureKind.Unavailable, "media_content_unavailable", "Media content is unavailable.", "The server could not read the stored media content.");
}
