using Commun.Authentification;
using Commun.Donnees;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Plan.Api.Autorisation;
using Plan.Api.Donnees;
using Plan.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ------------------------------------------------------------------ base apps, schema plan

var chaine = builder.Configuration.GetConnectionString("Apps");
if (string.IsNullOrWhiteSpace(chaine))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Apps est obligatoire (base « apps », schema plan). Voir api/.env.example.");
}

chaine = ChaineDeConnexion.Normaliser(chaine);

builder.Services.AddDbContext<PlanDbContext>(options =>
    options.UseNpgsql(chaine, npgsql => npgsql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(5), null)));

var migrations = builder.Configuration.GetSection(MigrationOptions.SectionName).Get<MigrationOptions>()
                 ?? new MigrationOptions();
if (string.IsNullOrWhiteSpace(migrations.Schema)) migrations.Schema = PlanDbContext.Schema;
if (migrations.Schema != PlanDbContext.Schema)
{
    // Les scripts et le modele EF nomment le schema « plan » en dur : un autre schema
    // placerait la table changelog d'un cote et les tables de l'autre.
    throw new InvalidOperationException(
        $"Database:Schema vaut « {migrations.Schema} » ; Plan.Api n'utilise que « {PlanDbContext.Schema} ».");
}

builder.Services.AddSingleton(provider => new DatabaseMigrator(
    chaine, migrations, provider.GetRequiredService<ILogger<DatabaseMigrator>>()));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IUtilisateurCourant, UtilisateurHttp>();
builder.Services.AddScoped<IFournisseurRevision, RevisionSequence>();
builder.Services.AddScoped<DessinService>();

// ------------------------------------------------------------------ jetons

// Jetons RS256 emis par Auth, verifies avec sa cle publique (JWKS). Audience « plan » : un
// jeton Facturation ou Chantier est refuse avant meme la politique.
builder.Services.AddAuthentificationCommune(builder.Configuration, ApplicationKeys.Plan);
builder.Services.AjouterAutorisationCompagnie();

// ------------------------------------------------------------------ garde-fous

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var origines = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(politique =>
{
    if (origines.Length == 0) politique.SetIsOriginAllowed(_ => false);
    else politique.WithOrigins(origines).AllowAnyHeader().AllowAnyMethod();
}));

builder.Services.AddControllers();

// Les erreurs se lisent en francais. Une ErreurMetier porte deja son titre ; les reponses
// produites par ASP.NET lui-meme (401, 403, corps illisible, trop gros, panne) recoivent le leur.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = contexte =>
{
    if (contexte.Exception is ErreurMetier) return;

    var statut = contexte.ProblemDetails.Status ?? contexte.HttpContext.Response.StatusCode;
    contexte.ProblemDetails.Title = statut switch
    {
        400 => "Demande invalide",
        401 => "Non authentifié",
        403 => "Accès refusé",
        404 => "Introuvable",
        405 => "Méthode non permise",
        413 => "Dessin trop volumineux",
        415 => "Type de contenu non pris en charge",
        >= 500 => "Erreur du serveur",
        _ => contexte.ProblemDetails.Title
    };

    if (statut == 413)
    {
        contexte.ProblemDetails.Detail = "Un dessin ne peut pas dépasser 40 Mo (photos comprises).";
    }

    if (statut >= 500)
    {
        contexte.ProblemDetails.Detail ??=
            "L'opération n'a pas été enregistrée. L'incident est tracé : transmettez "
            + "l'identifiant ci-dessous si le problème persiste.";
    }
});

builder.Services.AddExceptionHandler<ErreurMetierHandler>();

var app = builder.Build();

// ------------------------------------------------------------------ pipeline

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// ------------------------------------------------------------------ demarrage

var migrerSeulement = args.Contains("--migrate-only");
if (migrerSeulement || app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    app.Services.GetRequiredService<DatabaseMigrator>().Migrate();
}

if (migrerSeulement) return;

app.Run();

public partial class Program;
