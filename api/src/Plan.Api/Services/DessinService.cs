using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Plan.Api.Donnees;
using Plan.Api.Models;

namespace Plan.Api.Services;

/// <summary>
/// Dessins de la compagnie et leur synchro (doc/architecture.md, sections 8.2 et 8.4). Le
/// dernier enregistrement gagne ; une suppression laisse une pierre tombale que les autres
/// appareils recoivent au tirage suivant.
/// </summary>
public sealed partial class DessinService(
    PlanDbContext db,
    IFournisseurRevision revisions,
    IUtilisateurCourant utilisateur,
    TimeProvider horloge)
{
    /// <summary>Elements au plus par page de synchro.</summary>
    public const int TaillePage = 200;

    /// <summary>Corps d'un PUT : 40 Mo, photos importees comprises.</summary>
    public const long TailleMaxCorps = 40L * 1024 * 1024;

    /// <summary>Une vignette JPEG 320 x 240 fait quelques dizaines de Ko ; marge large.</summary>
    public const int TailleMaxVignette = 1024 * 1024;

    public const int LongueurMaxNom = 200;

    /// <summary>
    /// Le curseur n'avance que sur les ecritures plus vieilles que ce delai. Une transaction
    /// qui a pris une revision plus basse mais valide en retard serait sinon sautee pour
    /// toujours ; elle est relue au tirage suivant.
    /// </summary>
    public static readonly TimeSpan DelaiStabilite = TimeSpan.FromSeconds(5);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormatId();

    private static readonly Expression<Func<Dessin, DessinResume>> Resume = d => new DessinResume(
        d.Id, d.Nom, d.CreeLe, d.ModifieLe, d.EditeLe, d.Auteur, d.ModifiePar, d.Vignette, d.Taille,
        d.Revision, d.SupprimeLe != null);

    private static readonly Func<Dessin, DessinResume> ResumeDe = Resume.Compile();

    /// <summary>
    /// Lignes de revision &gt; <paramref name="depuis"/>, pierres tombales comprises, par revision
    /// croissante. La projection ne lit pas <c>objs</c>.
    /// </summary>
    public async Task<PageSynchro<DessinResume>> TirerAsync(long depuis, CancellationToken ct)
    {
        if (depuis < 0) depuis = 0;

        var elements = await db.Dessins.AsNoTracking()
            .Where(d => d.Revision > depuis)
            .OrderBy(d => d.Revision)
            .Take(TaillePage + 1)
            .Select(Resume)
            .ToListAsync(ct);

        var plus = elements.Count > TaillePage;
        if (plus) elements.RemoveAt(TaillePage);

        // Le curseur avance tant que les elements ont plus de 5 secondes, et s'arrete au
        // premier plus recent. Les elements recents sont rendus quand meme : le client les
        // recevra une seconde fois, sans effet.
        var limite = horloge.GetUtcNow() - DelaiStabilite;
        var curseur = depuis;
        var bout = true;
        foreach (var element in elements)
        {
            if (element.ModifieLe > limite)
            {
                bout = false;
                break;
            }

            curseur = element.Revision;
        }

        // « suite » seulement si le curseur a franchi toute la page : sinon le client
        // redemanderait la meme page en boucle pendant 5 secondes.
        return new PageSynchro<DessinResume>(elements, curseur, plus && bout);
    }

    /// <summary>Le dessin complet, avec ses elements. 404 pour une pierre tombale.</summary>
    public async Task<DessinComplet> LireAsync(string id, CancellationToken ct)
    {
        VerifierId(id);

        var d = await db.Dessins.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == id && x.SupprimeLe == null, ct)
                ?? throw new IntrouvableException("Ce dessin n'existe pas ou a été supprimé.");

        return new DessinComplet(d.Id, d.Nom, d.CreeLe, d.ModifieLe, d.EditeLe, d.Auteur, d.ModifiePar,
            d.Vignette, d.Taille, d.Revision, false, d.Objs);
    }

    /// <summary>
    /// Cree ou remplace le dessin (le dernier gagne), y compris une pierre tombale, qui
    /// ressuscite. Rend les metadonnees avec la nouvelle revision.
    /// </summary>
    public async Task<DessinResume> EnregistrerAsync(string id, DessinEcriture demande, CancellationToken ct)
    {
        VerifierId(id);
        var (nom, objs, vignette) = Valider(demande);

        try
        {
            return await EcrireAsync(id, demande, nom, objs, vignette, ct);
        }
        catch (DbUpdateException)
        {
            // Deux envois simultanes du meme nouveau dessin : le second a perdu la course a
            // l'insertion. On relit la ligne et on la remplace, comme tout autre envoi.
            db.ChangeTracker.Clear();
            return await EcrireAsync(id, demande, nom, objs, vignette, ct);
        }
    }

    private async Task<DessinResume> EcrireAsync(string id, DessinEcriture demande, string nom, string objs,
        string? vignette, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow().ToUniversalTime();
        var d = await db.Dessins.SingleOrDefaultAsync(x => x.Id == id, ct);

        if (d is null)
        {
            d = new Dessin
            {
                TenantId = utilisateur.CompagnieId,
                Id = id,
                Auteur = utilisateur.Nom,
                AuteurId = utilisateur.Id,
                CreeLe = demande.CreeLe?.ToUniversalTime() ?? maintenant
            };
            db.Dessins.Add(d);
        }
        else if (demande.CreeLe is { } creeLe)
        {
            d.CreeLe = creeLe.ToUniversalTime();
        }

        d.Nom = nom;
        d.Objs = objs;
        d.Vignette = vignette;
        d.Taille = Encoding.UTF8.GetByteCount(objs);
        d.EditeLe = demande.ModifieLe?.ToUniversalTime() ?? maintenant;
        d.ModifiePar = utilisateur.Nom;
        d.ModifieParId = utilisateur.Id;
        d.ModifieLe = maintenant;
        d.SupprimeLe = null;
        // Prise juste avant l'ecriture : plus l'ecart est court, moins un tirage concurrent
        // a de chances de voir une revision plus haute validee avant celle-ci.
        d.Revision = await revisions.SuivanteAsync(ct);

        await db.SaveChangesAsync(ct);
        return ResumeDe(d);
    }

    /// <summary>Pierre tombale, idempotente : les elements et la vignette sont vides pour liberer la place.</summary>
    public async Task SupprimerAsync(string id, CancellationToken ct)
    {
        VerifierId(id);

        var d = await db.Dessins.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (d is null || d.SupprimeLe is not null) return;

        var maintenant = horloge.GetUtcNow().ToUniversalTime();
        d.Objs = "[]";
        d.Vignette = null;
        d.Taille = 0;
        d.ModifiePar = utilisateur.Nom;
        d.ModifieParId = utilisateur.Id;
        d.ModifieLe = maintenant;
        d.SupprimeLe = maintenant;
        d.Revision = await revisions.SuivanteAsync(ct);

        await db.SaveChangesAsync(ct);
    }

    public static void VerifierId(string? id)
    {
        if (id is null || !FormatId().IsMatch(id))
        {
            throw new ValidationException("id",
                "Identifiant de dessin invalide : 1 à 64 caractères parmi lettres, chiffres, « - » et « _ ».");
        }
    }

    private static (string Nom, string Objs, string? Vignette) Valider(DessinEcriture demande)
    {
        var erreurs = new Dictionary<string, string[]>();

        var nom = (demande.Nom ?? string.Empty).Trim();
        if (nom.Length == 0) erreurs["nom"] = ["Le nom du dessin est obligatoire."];
        else if (nom.Length > LongueurMaxNom) erreurs["nom"] = [$"Le nom ne peut pas dépasser {LongueurMaxNom} caractères."];

        if (demande.Objs.ValueKind != JsonValueKind.Array)
        {
            erreurs["objs"] = ["Le dessin doit être une liste d'éléments."];
        }

        var vignette = string.IsNullOrWhiteSpace(demande.Vignette) ? null : demande.Vignette;
        if (vignette is not null
            && (!vignette.StartsWith("data:image/", StringComparison.Ordinal) || vignette.Length > TailleMaxVignette))
        {
            erreurs["vignette"] = ["La vignette doit être une image (data URL) de 1 Mo au plus."];
        }

        if (erreurs.Count > 0) throw new ValidationException(erreurs);

        return (nom, demande.Objs.GetRawText(), vignette);
    }
}
