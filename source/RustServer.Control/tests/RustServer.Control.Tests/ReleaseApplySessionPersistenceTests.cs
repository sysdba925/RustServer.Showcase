using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseApplySessionPersistenceTests
{
    [Fact]
    public async Task ResetClearsOnlyCurrentSessionAndPreservesInstalledReleaseMetadata()
    {
        var root = Path.Combine(Path.GetTempPath(), "release-reset-" + Guid.NewGuid().ToString("N"));
        var stateRoot = Path.Combine(root, "state");
        var options = new ReleaseApplyOptions
        {
            StateRoot = stateRoot
        };

        try
        {
            var pair = new ReleasePackage(
                "release-1",
                "rust-build-1",
                "oxide-build-1",
                new ReleaseArchive("rust.zip", new string('a', 64), 4),
                new ReleaseArchive("oxide.zip", new string('b', 64), 5));
            var attemptId = Guid.NewGuid();
            var session = new ReleaseApplySession(
                attemptId, pair, ReleaseApplyStage.Extracted,
                ReleaseApplyExecution.Failed, "simulated installation failure", true);

            var sessions = new FileReleaseApplySessionStore(options);
            var committer = new FileReleaseApplyCommitter(options);

            await committer.CommitAsync(pair, attemptId);
            await sessions.SaveAsync(session);

            var installedRecordPath = Path.Combine(stateRoot, "installed-release.json");
            var installedBefore = File.ReadAllText(installedRecordPath);

            await sessions.ClearAsync();
            await sessions.ClearAsync();

            Assert.Null(await sessions.LoadAsync());
            Assert.Equal(installedBefore, File.ReadAllText(installedRecordPath));

            var freshAttempt = session with
            {
                Id = Guid.NewGuid(),
                Stage = ReleaseApplyStage.Selected,
                Execution = ReleaseApplyExecution.Ready,
                RequiresReconciliation = false,
                Error = null
            };

            await sessions.SaveAsync(freshAttempt);

            var reloaded = new FileReleaseApplySessionStore(options);
            var current = await reloaded.LoadAsync();

            Assert.NotNull(current);
            Assert.Equal(freshAttempt.Id, current.Id);
            Assert.Equal(ReleaseApplyStage.Selected, current.Stage);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
