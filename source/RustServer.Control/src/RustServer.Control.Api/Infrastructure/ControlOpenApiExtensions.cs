using Microsoft.OpenApi;
using RustServer.Control.Api.Releases.ManualUpdate;
using RustServer.Control.Domain.Wipe;
using RustServer.Control.Domain.ManualUpdate;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RustServer.Control.Api.Infrastructure;

public static class ControlOpenApiExtensions
{
    public static IServiceCollection AddControlOpenApi(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("openapi", new OpenApiInfo
            {
                Title = "RustServer Control API",
                Version = "v1",
                Description = "Controls Rust Dedicated Server lifecycle and manages Rust and Oxide update operations."
            });
            options.MapType<StartupMilestoneStateResponse>(() => new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum =
                [
                    System.Text.Json.Nodes.JsonValue.Create("pending"),
                    System.Text.Json.Nodes.JsonValue.Create("reached"),
                    System.Text.Json.Nodes.JsonValue.Create("skipped")
                ]
            });
            options.MapType<PrepareRustMode>(() => new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum =
                [
                    System.Text.Json.Nodes.JsonValue.Create("steamCMD"),
                    System.Text.Json.Nodes.JsonValue.Create("keepCurrent")
                ]
            });
            options.MapType<ManualUpdatePreparationMode>(() => new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum =
                [
                    System.Text.Json.Nodes.JsonValue.Create("steamCMD"),
                    System.Text.Json.Nodes.JsonValue.Create("keepCurrent")
                ]
            });
            options.SchemaFilter<WipeActionSchemaFilter>();
            options.SupportNonNullableReferenceTypes();
            options.NonNullableReferenceTypesAsRequired();
            options.UseAllOfToExtendReferenceSchemas();
            options.IncludeXmlComments(Path.Combine(
                AppContext.BaseDirectory,
                "RustServer.Control.Api.xml"));
        });

        return services;
    }

    public static WebApplication UseControlOpenApi(this WebApplication app)
    {
        app.UseSwagger(options => options.RouteTemplate = "{documentName}.json");

        if (app.Environment.IsDevelopment())
        {
            app.UseSwaggerUI(options =>
                options.SwaggerEndpoint("/openapi.json", "RustServer Control API v1"));
        }

        return app;
    }
}

internal sealed class WipeActionSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type != typeof(WipeAction))
        {
            return;
        }

        if (schema is not OpenApiSchema mutableSchema)
        {
            return;
        }

        mutableSchema.Type = JsonSchemaType.String;
        mutableSchema.Format = null;
        mutableSchema.Description = "Requested handling for a known wipe target. Allowed values: `keep`, `delete`, and `transform`.";
        mutableSchema.Enum =
        [
            System.Text.Json.Nodes.JsonValue.Create("keep"),
            System.Text.Json.Nodes.JsonValue.Create("delete"),
            System.Text.Json.Nodes.JsonValue.Create("transform")
        ];
    }
}
