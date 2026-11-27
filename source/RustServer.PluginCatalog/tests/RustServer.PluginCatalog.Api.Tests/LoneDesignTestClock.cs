namespace RustServer.PluginCatalog.Api.Tests;

public sealed class LoneDesignTestClock : TimeProvider
{
    private DateTimeOffset _utcNow = new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan interval) => _utcNow = _utcNow.Add(interval);
}
