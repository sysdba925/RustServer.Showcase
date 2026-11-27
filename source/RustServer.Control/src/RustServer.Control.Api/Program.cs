using RustServer.Control.Api.Composition;
using RustServer.Control.Api.Endpoints;
using RustServer.Control.Api.Infrastructure;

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
            ApplicationName = "RustServer.Control.Api"
        });
        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
        }

        builder.AddControlBindings();
        builder.Services.AddControlOpenApi();

        var app = builder.Build();
        app.MapControlEndpoints();
        app.UseControlOpenApi();

        await app.RunAsync();
    }
}
