using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plan.Api.Models;

/// <summary>Reponse de <c>GET /dessins?depuis=</c> (doc/architecture.md, section 8.2).</summary>
public sealed record PageSynchro<T>(IReadOnlyList<T> Elements, long Curseur, bool Suite);

/// <summary>
/// Metadonnees d'un dessin, sans <c>objs</c> : la liste de synchro reste legere meme quand les
/// dessins portent des photos. <c>EditeLe</c> est la date de modification sur l'appareil (le
/// <c>modifieLe</c> envoye au PUT) ; <c>ModifieLe</c> est l'horloge serveur.
/// </summary>
public sealed record DessinResume(
    string Id,
    string Nom,
    DateTimeOffset CreeLe,
    DateTimeOffset ModifieLe,
    DateTimeOffset EditeLe,
    string Auteur,
    string ModifiePar,
    string? Vignette,
    int Taille,
    long Revision,
    bool Supprime);

/// <summary>Reponse de <c>GET /dessins/{id}</c> : les metadonnees et les elements.</summary>
public sealed record DessinComplet(
    string Id,
    string Nom,
    DateTimeOffset CreeLe,
    DateTimeOffset ModifieLe,
    DateTimeOffset EditeLe,
    string Auteur,
    string ModifiePar,
    string? Vignette,
    int Taille,
    long Revision,
    bool Supprime,
    [property: JsonConverter(typeof(JsonBrutConverter))] string Objs);

/// <summary>Corps de <c>PUT /dessins/{id}</c>.</summary>
public sealed record DessinEcriture(
    string? Nom,
    DateTimeOffset? CreeLe,
    DateTimeOffset? ModifieLe,
    JsonElement Objs,
    string? Vignette);

/// <summary>
/// Ecrit une chaine qui contient deja du JSON (la colonne jsonb) telle quelle : un dessin de
/// plusieurs Mo n'est ni analyse ni recopie une seconde fois.
/// </summary>
public sealed class JsonBrutConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return document.RootElement.GetRawText();
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value, skipInputValidation: true);
}
