using RustServer.Control.Domain.Wipe;
using RustServer.Control.Api.Releases.ManualUpdate;
using System.Text.Json.Serialization;

namespace RustServer.Control.Api.Infrastructure;

public static class ControlSerializationExtensions
{
    public static IServiceCollection AddControlSerialization(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<WipeAction>(
                    System.Text.Json.JsonNamingPolicy.CamelCase,
                    allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<PrepareRustMode>(
                    System.Text.Json.JsonNamingPolicy.CamelCase,
                    allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
        });

        return services;
    }
}
