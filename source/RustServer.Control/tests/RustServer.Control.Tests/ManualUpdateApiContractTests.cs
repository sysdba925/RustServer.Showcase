using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Api.Releases.ManualUpdate;

namespace RustServer.Control.Tests;

public sealed class ManualUpdateApiContractTests
{
    public static TheoryData<string, string, bool> CommandRoutes => new()
    {
        { "/api/releases/management/source/check", nameof(CheckSourceRequest), false },
        { "/api/releases/management/rust/prepare", nameof(PrepareRustRequest), true },
        { "/api/releases/management/rust/apply", nameof(ApplyRustRequest), false },
        { "/api/releases/management/oxide/apply", nameof(ApplyOxideRequest), true },
        { "/api/releases/management/publish", nameof(PublishReleaseRequest), false }
    };

    [Theory]
    [MemberData(nameof(CommandRoutes))]
    public async Task CommandsAdvertiseRequestSchemasAndSourceAcceptance(
        string route,
        string requestModel,
        bool requiresBody)
    {
        using var factory = new ContractApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi.json");
        response.EnsureSuccessStatusCode();

        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        var operation = document?["paths"]?[route]?["post"];

        Assert.NotNull(operation);
        if (route.EndsWith("/source/check", StringComparison.Ordinal) ||
            route.EndsWith("/rust/prepare", StringComparison.Ordinal) ||
            route.EndsWith("/rust/apply", StringComparison.Ordinal) ||
            route.EndsWith("/oxide/apply", StringComparison.Ordinal) ||
            route.EndsWith("/publish", StringComparison.Ordinal))
        {
            Assert.NotNull(operation["responses"]?["202"]);
            Assert.NotNull(operation["responses"]?["409"]);
            Assert.Null(operation["responses"]?["501"]);
        }
        
        var requestBody = operation["requestBody"];
        Assert.NotNull(requestBody);
        Assert.Equal(requiresBody, requestBody["required"]?.GetValue<bool>() == true);

        var schema = requestBody["content"]?["application/json"]?["schema"];
        Assert.NotNull(schema);
        Assert.Contains(requestModel, schema.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrepareRustModeOpenApiUsesStringWireValuesNotIntegers()
    {
        using var factory = new ContractApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi.json");
        response.EnsureSuccessStatusCode();

        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        var mode = document?["components"]?["schemas"]?["PrepareRustRequest"]?
            ["properties"]?["mode"];

        Assert.NotNull(mode);
        var schema = mode.ToJsonString();
        Assert.Contains("steamCMD", schema, StringComparison.Ordinal);
        Assert.Contains("keepCurrent", schema, StringComparison.Ordinal);
        Assert.DoesNotContain("\"integer\"", schema, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyRequestsDoNotSelectReleaseOrClaimTesting()
    {
        Assert.Equal("{}", JsonSerializer.Serialize(new CheckSourceRequest(), JsonOptions));
        Assert.Equal("{}", JsonSerializer.Serialize(new ApplyRustRequest(), JsonOptions));
        Assert.Equal("{}", JsonSerializer.Serialize(new PublishReleaseRequest(), JsonOptions));
    }

    [Theory]
    [InlineData("steamCMD", PrepareRustMode.SteamCMD)]
    [InlineData("keepCurrent", PrepareRustMode.KeepCurrent)]
    public void PrepareRustAcceptsOnlyNamedModes(string jsonMode, PrepareRustMode expected)
    {
        var request = JsonSerializer.Deserialize<PrepareRustRequest>(
            "{\"mode\":\"" + jsonMode + "\"}", JsonOptions);
        Assert.NotNull(request);
        Assert.Equal(expected, request.Mode);
        Assert.Empty(request.Validate());
    }

    [Fact]
    public void PrepareRustRejectsMissingUnknownAndNumericMode()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PrepareRustRequest>("{}", JsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PrepareRustRequest>("{\"mode\":\"invalid\"}", JsonOptions));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PrepareRustRequest>("{\"mode\":12}", JsonOptions));
        Assert.Contains("mode", new PrepareRustRequest((PrepareRustMode)12).Validate().Keys);
    }

    [Fact]
    public void ApplyOxideRequiresSelectedVersionIdentifier()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ApplyOxideRequest>("{}", JsonOptions));
        Assert.Contains("oxideVersionId", new ApplyOxideRequest("").Validate().Keys);
        Assert.Contains("oxideVersionId", new ApplyOxideRequest(" \t ").Validate().Keys);

        var request = JsonSerializer.Deserialize<ApplyOxideRequest>(
            "{\"oxideVersionId\":\"oxide-123\"}", JsonOptions);
        Assert.NotNull(request);
        Assert.Equal("oxide-123", request.OxideVersionId);
        Assert.Empty(request.Validate());
    }

    [Fact]
    public void FutureAcceptanceContractCarriesBothIdentifiers()
    {
        var operationId = Guid.NewGuid();
        var workflowId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(
            new ManualUpdateOperationAcceptedResponse(operationId, workflowId), JsonOptions);
        var fields = JsonNode.Parse(json);

        Assert.Equal(operationId, fields?["operationId"]?.GetValue<Guid>());
        Assert.Equal(workflowId, fields?["workflowId"]?.GetValue<Guid>());
    }

    [Fact]
    public void OperationStepsAreDistinctForEachCommand()
    {
        Assert.Equal(
            ["ValidatingAppliedRelease", "CheckingCleanArchive"],
            Enum.GetNames<CheckSourceStep>());
        Assert.Equal(
            ["Validating", "RestoringWorkspace", "UpdatingWithSteamCMD",
                "ReusingCurrentRust", "CreatingRustDraft", "Verifying"],
            Enum.GetNames<PrepareRustStep>());
        Assert.Equal(
            ["ValidatingStoppedRuntime", "ApplyingWorkspaceToRuntime", "VerifyingBuild"],
            Enum.GetNames<ApplyRustStep>());
        Assert.Equal(
            ["Validating", "Downloading", "Extracting",
                "ApplyingToRuntime", "VerifyingAndRetainingArchive"],
            Enum.GetNames<ApplyOxideStep>());
        Assert.Equal(
            ["ValidatingPairAndDrafts", "PreparingManifest", "CreatingGitHubRelease",
                "UploadingAssets", "VerifyingPublication"],
            Enum.GetNames<PublishReleaseStep>());
    }

    private static JsonSerializerOptions JsonOptions
    {
        get
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(
                new JsonStringEnumConverter<PrepareRustMode>(
                    JsonNamingPolicy.CamelCase,
                    allowIntegerValues: false));
            return options;
        }
    }

    private sealed class ContractApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseEnvironment(Environments.Production);
    }
}
