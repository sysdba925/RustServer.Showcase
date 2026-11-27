using RustServer.Rcon.Grpc;
using RustServer.Rcon.Grpc.Infrastructure;
using RustServer.Rcon.Grpc.Infrastructure.OpenApi;

public partial class Program
{
    public static Task Main(string[] args) => RunWebHostAsync(args);

    public static async Task RunWebHostAsync(
        string[] args,
        IReadOnlyDictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = configuration is null ? args : [],
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });

        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
        }

        var rconOptions = RconGrpcConfiguration.CreateRconOptions(builder.Configuration);
        var listenerOptions = RconGrpcConfiguration.CreateListenerOptions(builder.Configuration);

        builder.WebHost.ConfigureRconGrpcHost(listenerOptions);
        builder.Services.AddRconGrpcInfrastructure(rconOptions);
        builder.Services.AddRconGrpcOpenApi();

        var app = builder.Build();

        app.UseRconGrpcOpenApi();
        app.MapGet("/health", () => Results.Ok())
            .WithTags("Service")
            .WithSummary("Reports service availability")
            .WithDescription("Returns OK when the RCON service is running and can respond to HTTP requests.");
        app.MapGrpcService<RconGrpcService>();

        await app.RunAsync();
    }
}
