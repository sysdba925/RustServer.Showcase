using RustServer.Control.Application.Permissions;
using RustServer.Control.Infrastructure.Permissions;

namespace RustServer.Control.Api.Permissions;

public static class PermissionsServiceCollectionExtensions
{
    public static IServiceCollection AddPermissionsServices(this IServiceCollection services, Uri authUrl)
    {
        services.AddSingleton(new ServerPermissionsOptions { AuthBaseUrl = authUrl.AbsoluteUri });
        services.AddHttpClient<IAuthPermissionsSource, AuthPermissionsHttpClient>(client =>
            client.Timeout = TimeSpan.FromSeconds(5));
        services.AddSingleton<IRustPermissionsStore, RustUsersConfigPermissionsStore>();
        services.AddSingleton<GetPermissionsQueryHandler>();
        services.AddSingleton<ApplyPermissionsCommandHandler>();

        return services;
    }
}
