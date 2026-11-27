using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.Operations;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ManualUpdateInfrastructureApiTests
{
    [Fact]
    public async Task GetStateReadsStableDurableSnapshotWithNoImplicitExecution()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();

        using var first = await client.GetAsync("/api/releases/management/state");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var data = JsonNode.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("Idle", data?["status"]?.GetValue<string>());
        Assert.Equal("Source", data?["currentStage"]?.GetValue<string>());
        Assert.Empty(data?["operationHistory"]?.AsArray() ?? []);

        var identity = data?["workflowId"]?.GetValue<Guid>();
        Assert.NotNull(identity);
        using var second = await client.GetAsync("/api/releases/management/state");
        var after = JsonNode.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(identity, after?["workflowId"]?.GetValue<Guid>());
    }

    [Fact]
    public async Task RequestValidationRejectsBlankOxideVersionWithoutScheduling()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(
            "/api/releases/management/oxide/apply",
            new StringContent("{\"oxideVersionId\":\" \"}",
                System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var store = factory.Services.GetRequiredService<IManualUpdateWorkflowStore>();
        Assert.Empty((await store.LoadAsync()).OperationHistory);
    }

    [Fact]
    public async Task SharedOperationsRouteReturnsDurableManualDetailsWithoutChangingLegacyResponse()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();

        var machine = factory.Services.GetRequiredService<ManualUpdateWorkflowStateMachine>();
        var store = factory.Services.GetRequiredService<IManualUpdateWorkflowStore>();
        var id = Guid.NewGuid();

        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, id));
        await store.ChangeAsync(snapshot => machine.StartOperation(snapshot, id));
        await store.ChangeAsync(snapshot => machine.AdvanceOperation(
            snapshot, id, CheckSourceStep.ValidatingAppliedRelease, "Checking installed Release", 15));
        await store.ChangeAsync(snapshot => machine.AppendOperationLog(snapshot, id, "source validation underway"));

        using var manualResponse = await client.GetAsync($"/api/operations/{id}");
        Assert.Equal(HttpStatusCode.OK, manualResponse.StatusCode);
        var manual = JsonNode.Parse(await manualResponse.Content.ReadAsStringAsync());
        Assert.Equal(id, manual?["id"]?.GetValue<Guid>());
        Assert.Equal("CheckSource", manual?["type"]?.GetValue<string>());
        Assert.Equal("Running", manual?["status"]?.GetValue<string>());
        Assert.Equal("ValidatingAppliedRelease", manual?["step"]?.GetValue<string>());
        Assert.Equal(15, manual?["progress"]?.GetValue<int>());
        Assert.Equal("source validation underway", manual?["logs"]?[0]?.GetValue<string>());
        Assert.Equal((await store.LoadAsync()).WorkflowId,
            manual?["workflowId"]?.GetValue<Guid>());

        var legacy = factory.Services.GetRequiredService<IOperationStore>()
            .Create(OperationType.RustUpdate);
        using var legacyResponse = await client.GetAsync($"/api/operations/{legacy.Id}");
        Assert.Equal(HttpStatusCode.OK, legacyResponse.StatusCode);
        var legacyJson = JsonNode.Parse(await legacyResponse.Content.ReadAsStringAsync());
        Assert.Equal("RustUpdate", legacyJson?["type"]?.GetValue<string>());
        Assert.Null(legacyJson?["workflowId"]);
        Assert.Null(legacyJson?["logs"]);
    }

    [Fact]
    public async Task HostStartupMarksPersistedRunningOperationInterruptedWithoutExecutingIt()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        var machine = new ManualUpdateWorkflowStateMachine();
        var store = root.Store(machine);
        var operationId = Guid.NewGuid();

        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, operationId));
        await store.ChangeAsync(snapshot => machine.StartOperation(snapshot, operationId));
        await store.ChangeAsync(snapshot => machine.AppendOperationLog(
            snapshot, operationId, "interrupted before restart"));

        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/releases/management/state");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Interrupted", state?["status"]?.GetValue<string>());
        Assert.Equal("Interrupted",
            state?["operationHistory"]?[0]?["status"]?.GetValue<string>());
        Assert.Equal("interrupted before restart",
            state?["operationHistory"]?[0]?["logs"]?[0]?.GetValue<string>());
        Assert.Empty(state?["completedStages"]?.AsArray() ?? []);

        using var operationResponse = await client.GetAsync($"/api/operations/{operationId}");
        var operation = JsonNode.Parse(await operationResponse.Content.ReadAsStringAsync());
        Assert.Equal("Interrupted", operation?["status"]?.GetValue<string>());
        Assert.True(operation?["errorDetails"] is not null);
    }

    [Fact]
    public async Task ArchivedManualOperationIsStillAvailableAfterReleaseApplyReset()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();

        var id = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<IManualUpdateWorkflowStore>();
        var machine = factory.Services.GetRequiredService<ManualUpdateWorkflowStateMachine>();
        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, id));

        var committer = new FileReleaseApplyCommitter(root.Options);
        var package = new RustServer.Control.Domain.ReleaseApply.ReleasePackage(
            "same", "build", "oxide",
            new RustServer.Control.Domain.ReleaseApply.ReleaseArchive("rust.zip", new string('a', 64), 100),
            new RustServer.Control.Domain.ReleaseApply.ReleaseArchive("oxide.zip", new string('b', 64), 200));
        await committer.CommitAsync(package, Guid.NewGuid());

        using var response = await client.GetAsync($"/api/operations/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(id, data?["id"]?.GetValue<Guid>());
        Assert.Equal("Interrupted", data?["status"]?.GetValue<string>());
        Assert.Equal("WorkflowInvalidated",
            data?["errorDetails"]?["code"]?.GetValue<string>());

        using var stateResponse = await client.GetAsync("/api/releases/management/state");
        var state = JsonNode.Parse(await stateResponse.Content.ReadAsStringAsync());
        Assert.Empty(state?["operationHistory"]?.AsArray() ?? []);
    }

    [Fact]
    public async Task MissingStateConfigurationIsVisibleInsteadOfInventingNewWorkflow()
    {
        using var factory = new ApiFactory(new ReleaseApplyOptions());
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/releases/management/state");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var unknownOperation = await client.GetAsync($"/api/operations/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, unknownOperation.StatusCode);
    }

    private sealed class ApiFactory(ReleaseApplyOptions options) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureTestServices(services => services.AddSingleton(options));
        }
    }
}
