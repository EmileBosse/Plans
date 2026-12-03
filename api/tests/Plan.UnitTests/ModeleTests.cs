using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Plan.Api.Donnees;

namespace Plan.UnitTests;

/// <summary>
/// Le modele EF et le script SQL sont ecrits a la main chacun de leur cote : ce test verifie,
/// sans base, que chaque colonne que EF lira ou ecrira existe dans V1__plan.sql, au bon schema.
/// </summary>
public class ModeleTests
{
    [Fact]
    public void Le_modele_EF_correspond_au_script_de_migration()
    {
        using var db = new PlanDbContext(
            new DbContextOptionsBuilder<PlanDbContext>().UseNpgsql("Host=localhost;Database=apps").Options,
            new UtilisateurFixe(Guid.NewGuid(), "x"));

        var entite = db.Model.FindEntityType(typeof(Dessin))!;
        Assert.Equal("plan", entite.GetSchema());
        Assert.Equal("dessin", entite.GetTableName());

        var script = File.ReadAllText(TrouverScript());
        Assert.Contains("CREATE TABLE plan.dessin", script);
        Assert.Contains("CREATE SEQUENCE " + PlanDbContext.SequenceRevision, script);

        foreach (var propriete in entite.GetProperties())
        {
            var colonne = propriete.GetColumnName();
            Assert.Matches(new Regex($@"^\s+{colonne}\s", RegexOptions.Multiline), script);
        }

        Assert.Equal(["tenant_id", "id"], entite.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()));
        Assert.Equal("jsonb", entite.FindProperty(nameof(Dessin.Objs))!.GetColumnType());
    }

    private static string TrouverScript()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null)
        {
            var candidat = Path.Combine(dossier.FullName, "db", "migrations", "V1__plan.sql");
            if (File.Exists(candidat)) return candidat;
            dossier = dossier.Parent;
        }

        throw new FileNotFoundException("api/db/migrations/V1__plan.sql introuvable.");
    }
}
