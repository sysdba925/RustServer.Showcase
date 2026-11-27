using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseApplyResetApiTests
{
    [Fact]
    public async Task ResetEndpointReturnsToUnselectedStateWithoutChangingInstalledPair()
    {
        var stateRoot = Path.Combine(
            Path.GetTempPath(), "release-reset-api-" + Guid.NewGuid().ToString("N"));

        try
        {
            using var factory = new ResetApiFactory(stateRoot);
            using var client = factory.CreateClient();

            var package = new ReleasePackage(
                "release-1",
                "rust-build",
                "oxide-version",
                new ReleaseArchive("rust.zip", new string('a', 64), 100),
                new ReleaseArchive("oxide.zip", new string('b', 64), 100));
            var attemptId = Guid.NewGuid();
            var failed = new ReleaseApplySession(
                attemptId,
                package,
                ReleaseApplyStage.RustApplied,
                ReleaseApplyExecution.Failed,
                "Test Oxide installation failure",
                true);

            var sessionStore = factory.Services.GetRequiredService<IReleaseApplySessionStore>();
            var committer = factory.Services.GetRequiredService<IReleaseApplyCommitter>();

            await sessionStore.SaveAsync(failed);
            await committer.CommitAsync(package, attemptId);

            var installedPath = Path.Combine(stateRoot, "installed-release.json");
            var installedBefore = File.ReadAllText(installedPath);

            using var resetResponse = await client.PostAsync("/api/releases/apply/reset", null);

            Assert.Equal(HttpStatusCode.NoContent, resetResponse.StatusCode);

            using var stateResponse = await client.GetAsync("/api/releases/apply/state");

            Assert.Equal(HttpStatusCode.NoContent, stateResponse.StatusCode);
            Assert.Null(await sessionStore.LoadAsync());
            Assert.Equal(installedBefore, File.ReadAllText(installedPath));
        }
        finally
        {
            if (Directory.Exists(stateRoot))
            {
                Directory.Delete(stateRoot, recursive: true);
            }
        }
    }

    private sealed class ResetApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _stateRoot;

        public ResetApiFactory(string stateRoot)
        {
            _stateRoot = stateRoot;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(new ReleaseApplyOptions
                {
                    StateRoot = _stateRoot
                });
            });
        }
    }
}
