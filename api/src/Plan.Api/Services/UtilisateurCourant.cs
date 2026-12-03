using System.Security.Claims;
using Commun.Authentification;

namespace Plan.Api.Services;

/// <summary>Qui ecrit : la compagnie et le nom viennent du jeton, jamais du corps de la requete.</summary>
public interface IUtilisateurCourant
{
    /// <summary>Claim <c>tid</c>. Leve <see cref="NonAutoriseException"/> s'il manque.</summary>
    Guid CompagnieId { get; }

    /// <summary>Claim <c>sub</c>, s'il est un identifiant.</summary>
    Guid? Id { get; }

    /// <summary>Claim <c>name</c>, a defaut <c>email</c> : conserve comme auteur du dessin.</summary>
    string Nom { get; }
}

/// <summary>Lit le jeton de la requete HTTP en cours.</summary>
public sealed class UtilisateurHttp(IHttpContextAccessor acces) : IUtilisateurCourant
{
    private ClaimsPrincipal Principal =>
        acces.HttpContext?.User ?? throw new NonAutoriseException();

    public Guid CompagnieId =>
        Guid.TryParse(Principal.FindFirstValue(AppClaims.TenantId), out var id) && id != Guid.Empty
            ? id
            : throw new NonAutoriseException();

    public Guid? Id =>
        Guid.TryParse(Principal.FindFirstValue(AppClaims.Subject), out var id) ? id : null;

    public string Nom => NomAffiche(Principal);

    /// <summary>Le nom tel qu'on l'affiche dans « Mes dessins ».</summary>
    public static string NomAffiche(ClaimsPrincipal principal)
    {
        var nom = principal.FindFirstValue(AppClaims.Name);
        if (string.IsNullOrWhiteSpace(nom)) nom = principal.FindFirstValue(AppClaims.Email);
        return string.IsNullOrWhiteSpace(nom) ? "Utilisateur inconnu" : nom.Trim();
    }
}
