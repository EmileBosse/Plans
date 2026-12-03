using Commun.Authentification;
using Microsoft.AspNetCore.Authorization;

namespace Plan.Api.Autorisation;

/// <summary>
/// Toute route de Plan.Api exige un jeton de compagnie : authentifie, <c>scope=tenant</c>,
/// <c>tid</c> present. Tout le monde dans la compagnie a acces, sans role. Le jeton plateforme
/// porte aussi l'audience <c>plan</c> mais pas de <c>tid</c> : il est refuse ici. La politique
/// est aussi la politique par defaut et de repli : une route oubliee sans attribut reste fermee.
/// </summary>
public static class PolitiqueCompagnie
{
    public const string Nom = "tenant";

    public static AuthorizationPolicy Construire() => new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireClaim(AppClaims.Scope, TokenScopes.Tenant)
        .RequireClaim(AppClaims.TenantId)
        .Build();

    public static IServiceCollection AjouterAutorisationCompagnie(this IServiceCollection services)
    {
        var politique = Construire();

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(politique)
            .SetFallbackPolicy(politique)
            .AddPolicy(Nom, politique);

        return services;
    }
}
