using RustServer.Control.Domain.Wipe;
using System.Text.Json.Serialization;

/// <summary>
/// Explicit semantic wipe plan. It contains no filesystem paths.
/// </summary>
public sealed record WipePlanRequest(
    [property: JsonRequired] WipeAction World,
    [property: JsonRequired] WipeAction Blueprints,
    IReadOnlyList<PluginDataWipeActionRequest>? PluginData)
{
    public WipePlan ToDomain() => new(
        World,
        Blueprints,
        PluginData?.Select(action => new PluginDataWipeAction(action.Target, action.Action)).ToArray() ?? []);
}

/// <summary>
/// Requested handling of one registered plugin-data target.
/// </summary>
public sealed record PluginDataWipeActionRequest(
    [property: JsonRequired] string Target,
    [property: JsonRequired] WipeAction Action);

/// <summary>
/// Path-free result for a wipe operation.
/// </summary>
public sealed record WipeOperationResultResponse(
    bool Succeeded,
    IReadOnlyList<WipeTargetResultResponse> Targets)
{
    public static WipeOperationResultResponse From(WipeExecutionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new WipeOperationResultResponse(
            report.Succeeded,
            report.Targets.Select(target => new WipeTargetResultResponse(
                target.Target,
                ToApiValue(target.Action),
                ToApiValue(target.Outcome),
                target.AffectedItems,
                target.Error)).ToArray());
    }

    private static string ToApiValue<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}

/// <summary>
/// Result for one semantic wipe target.
/// </summary>
public sealed record WipeTargetResultResponse(
    string Target,
    string Action,
    string Outcome,
    int AffectedItems,
    string? Error);
