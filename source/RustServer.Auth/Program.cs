using RustServer.Auth.Configuration;
using RustServer.Auth.Infrastructure.Bootstrap;
using RustServer.Auth.Infrastructure.Configuration;

public partial class Program
{
    public static Task Main(string[] args)
    {
        return RunWebHostAsync(args);
    }

    public static async Task RunWebHostAsync(
        string[]? args = null,
        IReadOnlyDictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = configuration is null ? args ?? [] : [],
            ContentRootPath = AppContext.BaseDirectory,
            ApplicationName = "RustServer.Auth"
        });

        if (configuration is not null)
        {
            builder.Configuration.AddInMemoryCollection(configuration);
        }

        if (builder.Environment.IsDevelopment() && configuration is null)
        {
            IReadOnlyDictionary<string, string?>? localValues = EnvReader.Load();

            if (localValues is not null)
            {
                // Preserve NoClobber semantics: the hosting environment wins
                // over values from a developer's local .env file.
                var overrides = localValues
                    .Where(entry => Environment.GetEnvironmentVariable(
                        entry.Key.Replace(":", "__", StringComparison.Ordinal)) is null)
                    .ToDictionary(
                        entry => entry.Key,
                        entry => entry.Value,
                        StringComparer.OrdinalIgnoreCase);

                builder.Configuration.AddInMemoryCollection(overrides);
            }
        }

        Uri authUrl = AuthTopology.RequireUrl(
            builder.Configuration["RUSTSERVER_AUTH_URL"]);

        if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
        {
            throw new InvalidOperationException(
                "Remove Kestrel:Endpoints; Auth listens on RUSTSERVER_AUTH_URL.");
        }

        builder.WebHost.UseUrls(authUrl.AbsoluteUri);

        builder.Services.AddAuthServices(builder.Configuration);
        builder.Services.AddControllersWithViews();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthOpenApi();

        var app = builder.Build();

        // A trusted reverse proxy terminates TLS before requests reach Auth.
        app.UseForwardedHeaders();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        if (!app.Environment.IsProduction())
        {
            app.UseHttpsRedirection();
        }

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseStaticFiles();
        app.MapControllers();

        await app.InitializeAsync();
        await app.RunAsync();
    }
}
