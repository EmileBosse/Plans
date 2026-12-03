using Commun.Donnees;
using Microsoft.EntityFrameworkCore;
using Plan.Api.Services;

namespace Plan.Api.Donnees;

/// <summary>Une ligne de <c>plan.dessin</c>. Voir db/migrations/V1__plan.sql.</summary>
public sealed class Dessin
{
    public Guid TenantId { get; set; }
    public string Id { get; set; } = string.Empty;
    public string Nom { get; set; } = string.Empty;
    public DateTimeOffset CreeLe { get; set; }
    public DateTimeOffset EditeLe { get; set; }

    /// <summary>Tableau JSON brut (jsonb). Jamais lu par la liste de synchro.</summary>
    public string Objs { get; set; } = "[]";

    public string? Vignette { get; set; }
    public int Taille { get; set; }
    public string Auteur { get; set; } = string.Empty;
    public Guid? AuteurId { get; set; }
    public string ModifiePar { get; set; } = string.Empty;
    public Guid? ModifieParId { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset ModifieLe { get; set; }
    public DateTimeOffset? SupprimeLe { get; set; }
}

/// <summary>
/// Base « apps », schema « plan ». Le filtre global limite toute requete a la compagnie du
/// jeton : une route ne peut pas lire ni ecrire chez une autre compagnie par oubli.
/// </summary>
public sealed class PlanDbContext(DbContextOptions<PlanDbContext> options, IUtilisateurCourant utilisateur)
    : DbContext(options)
{
    public const string Schema = "plan";

    /// <summary>Sequence des revisions de synchro, qualifiee (voir V1__plan.sql).</summary>
    public const string SequenceRevision = Schema + ".revision_seq";

    public DbSet<Dessin> Dessins => Set<Dessin>();

    /// <summary>
    /// Lu a chaque requete : EF parametre le filtre global par instance de contexte. Une
    /// requete sans compagnie (jeton sans tid) leve une erreur 401 au lieu de tout renvoyer.
    /// </summary>
    internal Guid CompagnieId => utilisateur.CompagnieId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Dessin>(e =>
        {
            e.HasKey(d => new { d.TenantId, d.Id });
            e.Property(d => d.Id).HasMaxLength(64);
            e.Property(d => d.Objs).HasColumnType("jsonb");
            e.HasIndex(d => new { d.TenantId, d.Revision }).IsUnique();
            e.HasQueryFilter(d => d.TenantId == CompagnieId);
        });

        NamingConventions.ApplySnakeCase(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        VerifierCompagnie();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        VerifierCompagnie();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    /// <summary>
    /// Second verrou, a l'ecriture : une ligne ajoutee recoit la compagnie du jeton, et aucune
    /// ligne d'une autre compagnie ne peut etre ecrite depuis ce contexte.
    /// </summary>
    private void VerifierCompagnie()
    {
        foreach (var entree in ChangeTracker.Entries<Dessin>())
        {
            if (entree.State == EntityState.Added && entree.Entity.TenantId == Guid.Empty)
            {
                entree.Entity.TenantId = CompagnieId;
            }

            if (entree.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                && entree.Entity.TenantId != CompagnieId)
            {
                throw new InvalidOperationException("Ecriture refusee : le dessin appartient a une autre compagnie.");
            }
        }
    }
}
