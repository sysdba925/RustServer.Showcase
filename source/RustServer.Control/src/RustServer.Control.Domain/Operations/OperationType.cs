namespace RustServer.Control.Domain.Operations;

public enum OperationType
{
    RustUpdate,
    OxideUpdate,
    Wipe,
    ReleaseApply,
    ManualCheckSource,
    ManualPrepareRust,
    ManualApplyRust,
    ManualApplyOxide,
    ManualPublishRelease
}
