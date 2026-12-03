using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Plan.Api.Models;
using Plan.Api.Services;

namespace Plan.Api.Controllers;

/// <summary>
/// Dessins partages dans la compagnie du jeton (doc/architecture.md, section 8.4). La logique
/// et l'isolation sont dans <see cref="DessinService"/> et le filtre global du contexte.
/// </summary>
[ApiController]
[Route("api/v1/dessins")]
public sealed class DessinsController(DessinService dessins) : ControllerBase
{
    /// <summary>Synchro : metadonnees (sans objs) de revision &gt; depuis, pierres tombales comprises.</summary>
    [HttpGet]
    public Task<PageSynchro<DessinResume>> Tirer([FromQuery] long depuis, CancellationToken ct) =>
        dessins.TirerAsync(depuis, ct);

    [HttpGet("{id}")]
    public Task<DessinComplet> Lire(string id, CancellationToken ct) => dessins.LireAsync(id, ct);

    /// <summary>Creation ou remplacement ; le dernier gagne et ressuscite une pierre tombale.</summary>
    [HttpPut("{id}")]
    [RequestSizeLimit(DessinService.TailleMaxCorps)]
    public Task<DessinResume> Enregistrer(string id, [FromBody] DessinEcriture demande, CancellationToken ct) =>
        dessins.EnregistrerAsync(id, demande, ct);

    [HttpDelete("{id}")]
    public async Task<IActionResult> Supprimer(string id, CancellationToken ct)
    {
        await dessins.SupprimerAsync(id, ct);
        return NoContent();
    }
}

/// <summary>
/// Sonde de l'hebergeur et de Compose. Hors du prefixe /api/v1 : ce n'est pas une route du
/// produit, et le HEALTHCHECK du conteneur l'appelle telle quelle.
/// </summary>
[ApiController]
[AllowAnonymous]
public sealed class HealthController : ControllerBase
{
    [HttpGet("/health")]
    public IActionResult Vivant() => Ok(new { status = "ok" });
}
