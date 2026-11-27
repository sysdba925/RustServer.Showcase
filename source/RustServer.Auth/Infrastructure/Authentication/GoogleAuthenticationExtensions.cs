using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;

namespace RustServer.Auth.Infrastructure.Authentication;

public static class GoogleAuthenticationExtensions
{
    public static AuthenticationBuilder AddGoogleProvider(
        this AuthenticationBuilder builder,
        IConfiguration configuration)
    {
        string? clientId = configuration["GOOGLE_CLIENT_ID"];

        string? clientSecret = configuration["GOOGLE_CLIENT_SECRET"];

        if (string.IsNullOrWhiteSpace(clientId) ||
            string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new InvalidOperationException(
                "Google credentials are not configured.");
        }

        return builder.AddGoogle(options =>
        {
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;

            options.CallbackPath = "/signin-google";
        });
    }
}