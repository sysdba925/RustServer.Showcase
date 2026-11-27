using RustServer.Control.Domain.StartupTracking;
using System.Text.Json.Serialization;

/// <summary>
/// Fixed presentation schema for Rust server startup milestones.
/// </summary>
/// <param name="Version">Schema version.</param>
/// <param name="Milestones">Ordered milestone definitions.</param>
public sealed record StartupSchemaResponse(
    int Version,
    IReadOnlyList<StartupMilestoneResponse> Milestones)
{
    public static StartupSchemaResponse From(StartupTrackingSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        return new StartupSchemaResponse(
            schema.Version,
            schema.Milestones
                .Select(milestone => new StartupMilestoneResponse(milestone.Id, milestone.Label))
                .ToArray());
    }
}

/// <summary>
/// Presentation information for one startup milestone.
/// </summary>
/// <param name="Id">Stable milestone identifier.</param>
/// <param name="Label">Human-readable milestone label.</param>
public sealed record StartupMilestoneResponse(string Id, string Label);

/// <summary>
/// Current startup progress for the active Rust server run.
/// </summary>
/// <param name="SessionId">Opaque startup-session identifier, or <see langword="null"/> when no Rust container is running.</param>
/// <param name="Started">Whether the final Steam server connection milestone has been observed.</param>
/// <param name="Milestones">Nine positional milestone states: pending, reached, or skipped.</param>
public sealed record StartupSnapshotResponse(
    [property: JsonRequired] string? SessionId,
    bool Started,
    IReadOnlyList<StartupMilestoneStateResponse> Milestones)
{
    public static StartupSnapshotResponse From(StartupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new StartupSnapshotResponse(
            snapshot.SessionId,
            snapshot.Started,
            snapshot.Milestones.Select(ToApiValue).ToArray());
    }

    private static StartupMilestoneStateResponse ToApiValue(StartupMilestoneState state) => state switch
    {
        StartupMilestoneState.Pending => StartupMilestoneStateResponse.Pending,
        StartupMilestoneState.Reached => StartupMilestoneStateResponse.Reached,
        StartupMilestoneState.Skipped => StartupMilestoneStateResponse.Skipped,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown startup milestone state.")
    };
}

/// <summary>
/// A startup milestone's current progress state.
/// </summary>
public enum StartupMilestoneStateResponse
{
    Pending,
    Reached,
    Skipped
}
