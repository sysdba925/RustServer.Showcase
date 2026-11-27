using RustServer.PluginCatalog.Api.CompositionRoot;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;

public partial class Program
{
    public static Task Main(string[] args) => RunWebHostAsync(args);

    public static async Task RunWebHostAsync(
        string[] args,
        IReadOnlyDictionary<string, string?>? configuration = null)
    {
        string? environmentName = null;
        if (configuration is not null)
            configuration.TryGetValue("ASPNETCORE_ENVIRONMENT", out environmentName);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = configuration is null ? args : [],
            ApplicationName = "RustServer.PluginCatalog.Api",
            EnvironmentName = environmentName
        });
        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
            if (configuration.TryGetValue("ASPNETCORE_URLS", out var urls) &&
                !string.IsNullOrWhiteSpace(urls))
                builder.WebHost.UseUrls(urls);
        }

builder.Services.AddApiFoundation();
builder.Services.AddPluginCatalogInfrastructure(builder.Configuration);
builder.Services.AddPluginCatalogFeature();

var app = builder.Build();

await CatalogDatabaseInitialization.EnsureCreatedAsync(app.Services);

app.UseApiExceptionHandling();
app.MapApiEndpoints();
await app.RunAsync();
    }
}
