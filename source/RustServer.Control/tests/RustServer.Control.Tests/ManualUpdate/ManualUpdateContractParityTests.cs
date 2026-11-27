using ManualApi = global::RustServer.Control.Api.Releases.ManualUpdate;
using ManualDomain = global::RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

/// <summary>
/// The API project is intentionally not referenced by Domain/Application.
/// Check published enum names from the test assembly to prevent contract drift.
/// </summary>
public sealed class ManualUpdateContractParityTests
{
    [Fact]
    public void DomainOperationTypesAndStatusesMatchThePublishedApi()
    {
        Assert.Equal(Enum.GetNames<ManualApi.ManualUpdateOperationType>(),
            Enum.GetNames<ManualDomain.ManualUpdateOperationType>());
        Assert.Equal(Enum.GetNames<ManualApi.ManualUpdateOperationStatus>(),
            Enum.GetNames<ManualDomain.ManualUpdateOperationStatus>());
        Assert.Equal(Enum.GetNames<ManualApi.PrepareRustMode>(),
            Enum.GetNames<ManualDomain.ManualUpdatePreparationMode>());
    }

    [Fact]
    public void EveryCommandUsesExactlyItsPublishedStepNames()
    {
        Assert.Equal(Enum.GetNames<ManualApi.CheckSourceStep>(),
            Enum.GetNames<ManualDomain.CheckSourceStep>());
        Assert.Equal(Enum.GetNames<ManualApi.PrepareRustStep>(),
            Enum.GetNames<ManualDomain.PrepareRustStep>());
        Assert.Equal(Enum.GetNames<ManualApi.ApplyRustStep>(),
            Enum.GetNames<ManualDomain.ApplyRustStep>());
        Assert.Equal(Enum.GetNames<ManualApi.ApplyOxideStep>(),
            Enum.GetNames<ManualDomain.ApplyOxideStep>());
        Assert.Equal(Enum.GetNames<ManualApi.PublishReleaseStep>(),
            Enum.GetNames<ManualDomain.PublishReleaseStep>());
    }
}
