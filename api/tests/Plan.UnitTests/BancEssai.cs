using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Plan.Api.Donnees;
using Plan.Api.Models;
using Plan.Api.Services;

namespace Plan.UnitTests;

/// <summary>Horloge que le test avance a la main (regle des 5 secondes).</summary>
internal sealed class HorlogeManuelle(DateTimeOffset depart) : TimeProvider
{
    public DateTimeOffset Maintenant { get; set; } = depart;
    public override DateTimeOffset GetUtcNow() => Maintenant;
    public void Avancer(TimeSpan duree) => Maintenant += duree;
}

/// <summary>La sequence du schema, remplacee par un compteur partage par toutes les compagnies.</summary>
internal sealed class CompteurRevision : IFournisseurRevision
{
    private long _valeur;
    public Task<long> SuivanteAsync(CancellationToken ct) => Task.FromResult(Interlocked.Increment(ref _valeur));
}

internal sealed class UtilisateurFixe(Guid compagnie, string nom) : IUtilisateurCourant
{
    public Guid CompagnieId { get; } = compagnie;
    public Guid? Id { get; } = Guid.NewGuid();
    public string Nom { get; set; } = nom;
}

/// <summary>
/// Une base EF en memoire partagee, et un service par compagnie : chacun a son propre
/// contexte, donc son propre filtre global, comme deux requetes HTTP distinctes.
/// </summary>
internal sealed class Banc
{
    private readonly string _base = Guid.NewGuid().ToString();
    private readonly CompteurRevision _revisions = new();

    public HorlogeManuelle Horloge { get; } = new(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero));

    public PlanDbContext Contexte(IUtilisateurCourant utilisateur) => new(
        new DbContextOptionsBuilder<PlanDbContext>().UseInMemoryDatabase(_base).Options, utilisateur);

    public DessinService Service(UtilisateurFixe utilisateur) =>
        new(Contexte(utilisateur), _revisions, utilisateur, Horloge);

    /// <summary>Toutes les lignes, toutes compagnies confondues.</summary>
    public List<Dessin> Lignes()
    {
        using var db = Contexte(new UtilisateurFixe(Guid.NewGuid(), "lecture"));
        return db.Dessins.IgnoreQueryFilters().AsNoTracking().ToList();
    }

    public static DessinEcriture Corps(string nom, string objs = """[{"t":"line","x1":0,"y1":0,"x2":10,"y2":10}]""",
        string? vignette = "data:image/jpeg;base64,AAAA") =>
        new(nom, new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
            JsonDocument.Parse(objs).RootElement.Clone(), vignette);
}
