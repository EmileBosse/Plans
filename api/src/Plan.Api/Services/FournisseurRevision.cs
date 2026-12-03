using Microsoft.EntityFrameworkCore;
using Plan.Api.Donnees;

namespace Plan.Api.Services;

/// <summary>
/// Donne la revision de la prochaine ecriture. En production : <c>nextval</c> de la sequence
/// du schema ; dans les tests (EF en memoire, sans sequence) : un compteur.
/// </summary>
public interface IFournisseurRevision
{
    Task<long> SuivanteAsync(CancellationToken ct);
}

public sealed class RevisionSequence(PlanDbContext db) : IFournisseurRevision
{
    private const string Requete = "SELECT nextval('" + PlanDbContext.SequenceRevision + "') AS \"Value\"";

    public async Task<long> SuivanteAsync(CancellationToken ct)
    {
        // Sans composition (ToListAsync directement) : EF n'enveloppe pas la requete, la
        // colonne « Value » est celle qu'il attend pour un type scalaire.
        var valeurs = await db.Database.SqlQueryRaw<long>(Requete).ToListAsync(ct);
        return valeurs.Single();
    }
}
