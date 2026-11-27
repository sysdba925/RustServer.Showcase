using RustServer.Auth.Configuration;

namespace RustServer.Auth.Tests.Integration;

public sealed class AuthTopologyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://127.0.0.1:0")]
    [InlineData("http://127.0.0.1:65536")]
    [InlineData("http://0.0.0.0:15286")]
    [InlineData("http://127.0.0.1:15286/path")]
    public void RejectsMissingOrInvalidTopology(string? value) =>
        Assert.Throws<InvalidOperationException>(() => AuthTopology.RequireUrl(value));

    [Theory]
    [InlineData("http://127.0.0.1:15286")]
    [InlineData("http://localhost:15286/")]
    [InlineData("http://[::1]:15286")]
    public void PreservesExplicitPort(string value) =>
        Assert.Equal(15286, AuthTopology.RequireUrl(value).Port);
}
