using System.Security.Claims;
using System.Security.Cryptography;
using Commun.Authentification;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Plan.Api.Autorisation;

namespace Plan.UnitTests;

/// <summary>
/// Deux verrous : JwtBearer tel que Program.cs le configure (audience <c>plan</c>) refuse un
/// jeton emis pour une autre application ; la politique refuse un jeton plateforme (qui porte
/// aussi l'audience <c>plan</c>) et un jeton sans compagnie.
/// </summary>
public class AudienceTests
{
    private static readonly RSA Cle = RSA.Create(2048);

    private static TokenValidationParameters Parametres()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Issuer"] = "auth",
                ["Auth:PublicKeyPem"] = Cle.ExportSubjectPublicKeyInfoPem()
            })
            .Build();

        var services = new ServiceCollection().AddLogging();
        services.AddAuthentificationCommune(configuration, ApplicationKeys.Plan);

        return services.BuildServiceProvider()
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme)
            .TokenValidationParameters;
    }

    private static string Signer(params Claim[] claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "auth",
        Subject = new ClaimsIdentity(claims),
        Expires = DateTime.UtcNow.AddMinutes(15),
        SigningCredentials = new SigningCredentials(
            new RsaSecurityKey(Cle) { KeyId = CleRsa.Identifiant(Cle) }, SecurityAlgorithms.RsaSha256)
    });

    private static Claim[] JetonCompagnie(string application) =>
    [
        new(AppClaims.Subject, Guid.NewGuid().ToString()),
        new(AppClaims.TenantId, Guid.NewGuid().ToString()),
        new(AppClaims.Scope, TokenScopes.Tenant),
        new(AppClaims.Audience, application),
        new(AppClaims.Name, "Alexis B.")
    ];

    [Theory]
    [InlineData(ApplicationKeys.Facturation)]
    [InlineData(ApplicationKeys.Chantier)]
    [InlineData(ApplicationKeys.Vendeur)]
    public async Task Un_jeton_d_une_autre_application_ne_passe_pas(string application)
    {
        var resultat = await new JsonWebTokenHandler().ValidateTokenAsync(Signer(JetonCompagnie(application)), Parametres());

        Assert.False(resultat.IsValid);
        Assert.IsType<SecurityTokenInvalidAudienceException>(resultat.Exception);
    }

    [Fact]
    public async Task Un_jeton_de_compagnie_pour_plan_passe_et_garde_ses_noms_courts()
    {
        var resultat = await new JsonWebTokenHandler().ValidateTokenAsync(Signer(JetonCompagnie(ApplicationKeys.Plan)), Parametres());

        Assert.True(resultat.IsValid, resultat.Exception?.Message);
        Assert.NotNull(resultat.ClaimsIdentity.FindFirst(AppClaims.TenantId));
        Assert.Equal("Alexis B.", resultat.ClaimsIdentity.FindFirst(AppClaims.Name)?.Value);
        Assert.True(await Autorise(resultat.ClaimsIdentity));
    }

    [Fact]
    public async Task Un_jeton_plateforme_passe_l_audience_mais_pas_la_politique()
    {
        var jeton = Signer(
            [
                new Claim(AppClaims.Subject, Guid.NewGuid().ToString()),
                new Claim(AppClaims.Scope, TokenScopes.Platform),
                .. ApplicationKeys.Plateforme.Select(a => new Claim(AppClaims.Audience, a))
            ]);

        var resultat = await new JsonWebTokenHandler().ValidateTokenAsync(jeton, Parametres());

        Assert.True(resultat.IsValid, resultat.Exception?.Message);
        Assert.False(await Autorise(resultat.ClaimsIdentity));
    }

    [Fact]
    public async Task Un_jeton_de_compagnie_sans_tid_est_refuse()
    {
        var identite = new ClaimsIdentity(
            [new Claim(AppClaims.Subject, Guid.NewGuid().ToString()), new Claim(AppClaims.Scope, TokenScopes.Tenant)],
            "Bearer");

        Assert.False(await Autorise(identite));
    }

    [Fact]
    public async Task Un_anonyme_est_refuse()
    {
        Assert.False(await Autorise(new ClaimsIdentity()));
    }

    private static async Task<bool> Autorise(ClaimsIdentity identite)
    {
        var services = new ServiceCollection().AddLogging();
        services.AjouterAutorisationCompagnie();
        var autorisation = services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();

        var resultat = await autorisation.AuthorizeAsync(new ClaimsPrincipal(identite), null, PolitiqueCompagnie.Nom);
        return resultat.Succeeded;
    }
}
