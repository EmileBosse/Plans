using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Plan.Api.Services;

/// <summary>
/// Un service ne connait pas HTTP : il leve une de ces exceptions et
/// <see cref="ErreurMetierHandler"/> la traduit en ProblemDetails. Meme motif qu'Auth.
/// </summary>
public abstract class ErreurMetier(string titre, string detail) : Exception(detail)
{
    public string Titre { get; } = titre;
    public string Detail { get; } = detail;
    public abstract int CodeStatut { get; }
}

public sealed class IntrouvableException(string detail = "Ressource introuvable.")
    : ErreurMetier("Introuvable", detail)
{
    public override int CodeStatut => StatusCodes.Status404NotFound;
}

public sealed class ValidationException : ErreurMetier
{
    public ValidationException(IDictionary<string, string[]> erreurs)
        : base("Demande invalide", "Un ou plusieurs champs sont invalides.")
        => Erreurs = erreurs;

    public ValidationException(string champ, string message)
        : this(new Dictionary<string, string[]> { [champ] = [message] }) { }

    public IDictionary<string, string[]> Erreurs { get; }
    public override int CodeStatut => StatusCodes.Status400BadRequest;
}

public sealed class NonAutoriseException(
    string detail = "Session expirée : reconnectez-vous.",
    string titre = "Session expirée")
    : ErreurMetier(titre, detail)
{
    public override int CodeStatut => StatusCodes.Status401Unauthorized;
}

public sealed class ErreurMetierHandler(IProblemDetailsService problemes) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext contexte, Exception exception, CancellationToken ct)
    {
        // Corps trop gros (RequestSizeLimit, 413) ou illisible : Kestrel leve cette exception
        // pendant la lecture du corps ; sans ce cas elle deviendrait une 500.
        if (exception is BadHttpRequestException mauvaise)
        {
            contexte.Response.StatusCode = mauvaise.StatusCode;
            return await problemes.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = contexte,
                ProblemDetails = new ProblemDetails { Status = mauvaise.StatusCode },
                Exception = exception
            });
        }

        if (exception is not ErreurMetier erreur) return false;

        contexte.Response.StatusCode = erreur.CodeStatut;
        var details = new ProblemDetails { Title = erreur.Titre, Detail = erreur.Detail, Status = erreur.CodeStatut };

        if (exception is ValidationException validation)
        {
            details.Extensions["errors"] = validation.Erreurs;
        }

        return await problemes.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = contexte, ProblemDetails = details, Exception = exception
        });
    }
}
