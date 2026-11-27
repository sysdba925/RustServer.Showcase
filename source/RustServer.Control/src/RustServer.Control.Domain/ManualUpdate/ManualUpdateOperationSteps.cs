namespace RustServer.Control.Domain.ManualUpdate;

// Values mirror the API's published future step contracts, without referencing API.
public enum CheckSourceStep
{
    ValidatingAppliedRelease,
    CheckingCleanArchive
}

public enum PrepareRustStep
{
    Validating,
    RestoringWorkspace,
    UpdatingWithSteamCMD,
    ReusingCurrentRust,
    CreatingRustDraft,
    Verifying
}

public enum ApplyRustStep
{
    ValidatingStoppedRuntime,
    ApplyingWorkspaceToRuntime,
    VerifyingBuild
}

public enum ApplyOxideStep
{
    Validating,
    Downloading,
    Extracting,
    ApplyingToRuntime,
    VerifyingAndRetainingArchive
}

public enum PublishReleaseStep
{
    ValidatingPairAndDrafts,
    PreparingManifest,
    CreatingGitHubRelease,
    UploadingAssets,
    VerifyingPublication
}
