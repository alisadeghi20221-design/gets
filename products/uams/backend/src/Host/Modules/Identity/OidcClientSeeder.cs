using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Uams.Host.Modules.Identity;

public static class OidcClientSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration)
    {
        await using var scope = services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var clients = configuration.GetSection("Oidc:Clients").Get<List<OidcClientSeed>>() ?? [];
        foreach (var client in clients)
        {
            if (string.IsNullOrWhiteSpace(client.ClientId)) continue;
            if (await manager.FindByClientIdAsync(client.ClientId) is not null) continue;
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = client.ClientId,
                ClientSecret = string.IsNullOrWhiteSpace(client.ClientSecret) ? null : client.ClientSecret,
                DisplayName = client.DisplayName ?? client.ClientId,
                ConsentType = ConsentTypes.Implicit,
                Permissions =
                {
                    Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.GrantTypes.ClientCredentials,
                    Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + Scopes.OpenId, Permissions.Prefixes.Scope + Scopes.Profile, Permissions.Prefixes.Scope + Scopes.Email,
                    Permissions.Prefixes.Scope + "offline_access", Permissions.Prefixes.Scope + "uams.api"
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            };
            foreach (var redirect in client.RedirectUris ?? []) descriptor.RedirectUris.Add(new Uri(redirect));
            await manager.CreateAsync(descriptor);
        }
    }

    public sealed class OidcClientSeed
    {
        public string ClientId { get; set; } = "";
        public string? ClientSecret { get; set; }
        public string? DisplayName { get; set; }
        public List<string>? RedirectUris { get; set; }
    }
}
