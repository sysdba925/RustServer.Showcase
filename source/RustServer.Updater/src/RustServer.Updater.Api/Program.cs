using RustServer.Updater.Api;
using RustServer.Updater.Api.Cli;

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
            Args = configuration is null ? args : [],
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });

        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
            var network = UpdaterApplicationConfiguration.Read(builder.Configuration);
            builder.WebHost.UseUrls($"http://{network.BindAddress}:{network.Port}");
        }

        builder.Services.AddUpdaterServices(builder.Configuration);

        var app = builder.Build();

        app.MapControllers();
        app.MapUpdaterEndpoints();

        await app.RunAsync();
    }
}
