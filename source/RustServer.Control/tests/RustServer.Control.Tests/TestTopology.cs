using System.Runtime.CompilerServices;

namespace RustServer.Control.Tests;

internal static class TestTopology
{
    [ModuleInitializer]
    public static void Initialize()
    {
        Environment.SetEnvironmentVariable("RUSTSERVER_AUTH_URL", "http://127.0.0.1:15286");
        Environment.SetEnvironmentVariable("RUSTSERVER_CONTROL_URL", "http://127.0.0.1:5112");
        Environment.SetEnvironmentVariable("RUSTSERVER_CONTROL_BIND_HOST", "127.0.0.1");
        Environment.SetEnvironmentVariable("RUSTSERVER_RCON_URL", "ws://127.0.0.1:28016");
        Environment.SetEnvironmentVariable("RUSTSERVER_RCON_GRPC_URL", "http://127.0.0.1:50051");
    }
}
