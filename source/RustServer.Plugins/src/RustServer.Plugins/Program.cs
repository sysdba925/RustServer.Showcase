using RustServer.Plugins.Features.PluginManagement;
using RustServer.Plugins.Infrastructure.Hosting;
using RustServer.Plugins.Infrastructure.Http;
using RustServer.Plugins.Infrastructure.OpenApi;

public partial class Program
{
    public static Task Main(string[] args)
    {
        return RunWebHostAsync(args);
    }

    public static async Task RunWebHostAsync(
        string[] args,
        IReadOnlyDictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = configuration is null ? args : Array.Empty<string>(),
            ApplicationName = "RustServer.Plugins"
        });

        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
        }

        builder.ConfigureRustServerHosting();
        builder.Services.AddControllers();
        builder.Services.AddApiDocumentation(builder.Configuration);
        builder.Services.AddPluginManagement(builder.Configuration);
        builder.Services.AddOperationHistoryExceptionHandling();

        var app = builder.Build();

        app.UseExceptionHandler();
        app.UseApiDocumentation();
        app.MapControllers();

        await app.RunAsync();
    }
}
