using System.Text.Json;
using Plan.Api.Models;
using Plan.Api.Services;

namespace Plan.UnitTests;

/// <summary>Isolation par compagnie : meme identifiant, deux lignes, aucun croisement.</summary>
public class IsolationTests
{
    private readonly Banc _banc = new();
    private readonly UtilisateurFixe _alexis = new(Guid.NewGuid(), "Alexis B.");
    private readonly UtilisateurFixe _autre = new(Guid.NewGuid(), "Autre compagnie");

    [Fact]
    public async Task Le_meme_identifiant_dans_deux_compagnies_donne_deux_lignes()
    {
        await _banc.Service(_alexis).EnregistrerAsync("abc123", Banc.Corps("Escalier"), default);
        await _banc.Service(_autre).EnregistrerAsync("abc123", Banc.Corps("Garage"), default);

        var lignes = _banc.Lignes();
        Assert.Equal(2, lignes.Count);
        Assert.Single(lignes, l => l.TenantId == _alexis.CompagnieId && l.Nom == "Escalier");
        Assert.Single(lignes, l => l.TenantId == _autre.CompagnieId && l.Nom == "Garage");
    }

    [Fact]
    public async Task Une_compagnie_ne_lit_ni_ne_tire_les_dessins_d_une_autre()
    {
        await _banc.Service(_alexis).EnregistrerAsync("prive", Banc.Corps("Escalier"), default);

        var page = await _banc.Service(_autre).TirerAsync(0, default);
        Assert.Empty(page.Elements);
        await Assert.ThrowsAsync<IntrouvableException>(() => _banc.Service(_autre).LireAsync("prive", default));
    }

    [Fact]
    public async Task Une_compagnie_ne_peut_ni_ecraser_ni_supprimer_le_dessin_d_une_autre()
    {
        await _banc.Service(_alexis).EnregistrerAsync("commun", Banc.Corps("Escalier"), default);

        await _banc.Service(_autre).SupprimerAsync("commun", default);
        await _banc.Service(_autre).EnregistrerAsync("commun", Banc.Corps("Pirate"), default);

        var dessin = await _banc.Service(_alexis).LireAsync("commun", default);
        Assert.Equal("Escalier", dessin.Nom);
        Assert.False(dessin.Supprime);
        Assert.Equal(2, _banc.Lignes().Count);
    }

    [Fact]
    public void Le_contexte_refuse_d_ecrire_une_ligne_d_une_autre_compagnie()
    {
        using var db = _banc.Contexte(_alexis);
        db.Dessins.Add(new Plan.Api.Donnees.Dessin
        {
            TenantId = _autre.CompagnieId, Id = "force", Nom = "x", Auteur = "x", ModifiePar = "x"
        });

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
}

/// <summary>Synchro : curseur, pages, pierres tombales, resurrection, regle des 5 secondes.</summary>
public class SynchroTests
{
    private readonly Banc _banc = new();
    private readonly UtilisateurFixe _alexis = new(Guid.NewGuid(), "Alexis B.");

    private DessinService Service => _banc.Service(_alexis);

    [Fact]
    public async Task Le_tirage_pagine_par_200_et_le_curseur_reprend_la_suite()
    {
        for (var i = 0; i < 205; i++)
        {
            await Service.EnregistrerAsync($"d{i}", Banc.Corps($"Dessin {i}", "[]", null), default);
        }

        _banc.Horloge.Avancer(TimeSpan.FromMinutes(1));

        var premiere = await Service.TirerAsync(0, default);
        Assert.Equal(DessinService.TaillePage, premiere.Elements.Count);
        Assert.True(premiere.Suite);
        Assert.Equal(premiere.Elements[^1].Revision, premiere.Curseur);
        Assert.Equal(premiere.Elements.OrderBy(e => e.Revision), premiere.Elements);

        var seconde = await Service.TirerAsync(premiere.Curseur, default);
        Assert.Equal(5, seconde.Elements.Count);
        Assert.False(seconde.Suite);
        Assert.All(seconde.Elements, e => Assert.True(e.Revision > premiere.Curseur));

        var vide = await Service.TirerAsync(seconde.Curseur, default);
        Assert.Empty(vide.Elements);
        Assert.Equal(seconde.Curseur, vide.Curseur);
    }

    [Fact]
    public async Task Le_curseur_ne_franchit_pas_une_ecriture_de_moins_de_5_secondes()
    {
        await Service.EnregistrerAsync("vieux", Banc.Corps("Vieux"), default);
        _banc.Horloge.Avancer(TimeSpan.FromSeconds(10));
        var recent = await Service.EnregistrerAsync("recent", Banc.Corps("Récent"), default);
        _banc.Horloge.Avancer(TimeSpan.FromSeconds(2));

        var page = await Service.TirerAsync(0, default);

        // Les deux sont rendus, mais le curseur s'arrete avant le recent.
        Assert.Equal(["vieux", "recent"], page.Elements.Select(e => e.Id));
        Assert.Equal(recent.Revision - 1, page.Curseur);
        Assert.False(page.Suite);

        // Au tirage suivant, plus tard, le recent est rendu de nouveau puis franchi.
        _banc.Horloge.Avancer(TimeSpan.FromSeconds(5));
        var suivante = await Service.TirerAsync(page.Curseur, default);
        Assert.Equal(["recent"], suivante.Elements.Select(e => e.Id));
        Assert.Equal(recent.Revision, suivante.Curseur);
    }

    [Fact]
    public async Task Une_page_pleine_d_ecritures_recentes_ne_demande_pas_de_suite()
    {
        for (var i = 0; i < 201; i++)
        {
            await Service.EnregistrerAsync($"r{i}", Banc.Corps("R", "[]", null), default);
        }

        var page = await Service.TirerAsync(0, default);

        Assert.Equal(DessinService.TaillePage, page.Elements.Count);
        Assert.Equal(0, page.Curseur);
        Assert.False(page.Suite);
    }

    [Fact]
    public async Task La_suppression_laisse_une_pierre_tombale_videe_et_idempotente()
    {
        await Service.EnregistrerAsync("a-jeter", Banc.Corps("À jeter"), default);
        await Service.SupprimerAsync("a-jeter", default);
        var apres = _banc.Lignes().Single();
        await Service.SupprimerAsync("a-jeter", default);
        await Service.SupprimerAsync("jamais-vu", default);

        var ligne = _banc.Lignes().Single();
        Assert.NotNull(ligne.SupprimeLe);
        Assert.Equal("[]", ligne.Objs);
        Assert.Null(ligne.Vignette);
        Assert.Equal(0, ligne.Taille);
        Assert.Equal(apres.Revision, ligne.Revision);

        _banc.Horloge.Avancer(TimeSpan.FromMinutes(1));
        var page = await Service.TirerAsync(0, default);
        var tombe = Assert.Single(page.Elements);
        Assert.True(tombe.Supprime);
        await Assert.ThrowsAsync<IntrouvableException>(() => Service.LireAsync("a-jeter", default));
    }

    [Fact]
    public async Task Un_envoi_ressuscite_une_pierre_tombale_avec_une_nouvelle_revision()
    {
        var cree = await Service.EnregistrerAsync("phenix", Banc.Corps("Phénix"), default);
        await Service.SupprimerAsync("phenix", default);
        var tombe = _banc.Lignes().Single().Revision;

        var revenu = await Service.EnregistrerAsync("phenix", Banc.Corps("Phénix 2"), default);

        Assert.False(revenu.Supprime);
        Assert.True(revenu.Revision > tombe);
        Assert.True(tombe > cree.Revision);
        var lu = await Service.LireAsync("phenix", default);
        Assert.Equal("Phénix 2", lu.Nom);
        Assert.StartsWith("[{", lu.Objs);
    }

    [Fact]
    public async Task Le_dernier_enregistrement_gagne_et_garde_l_auteur()
    {
        var alexis = _alexis;
        var collegue = new UtilisateurFixe(alexis.CompagnieId, "Marie C.");

        var premier = await _banc.Service(alexis).EnregistrerAsync("plan1", Banc.Corps("Version A"), default);
        var second = await _banc.Service(collegue).EnregistrerAsync("plan1", Banc.Corps("Version B", "[]"), default);

        Assert.True(second.Revision > premier.Revision);
        Assert.Equal("Version B", second.Nom);
        Assert.Equal("Alexis B.", second.Auteur);
        Assert.Equal("Marie C.", second.ModifiePar);
        Assert.Equal(2, second.Taille);
        Assert.Single(_banc.Lignes());
    }

    [Fact]
    public async Task Les_dates_de_l_appareil_et_du_serveur_sont_distinctes()
    {
        var corps = Banc.Corps("Dates");
        var resume = await Service.EnregistrerAsync("dates", corps, default);

        Assert.Equal(corps.CreeLe, resume.CreeLe);
        Assert.Equal(corps.ModifieLe, resume.EditeLe);
        Assert.Equal(_banc.Horloge.Maintenant, resume.ModifieLe);
    }
}

/// <summary>Forme des reponses et validation.</summary>
public class ContratTests
{
    private readonly Banc _banc = new();
    private readonly UtilisateurFixe _alexis = new(Guid.NewGuid(), "Alexis B.");

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task La_liste_de_synchro_ne_contient_pas_objs()
    {
        await _banc.Service(_alexis).EnregistrerAsync("lourd", Banc.Corps("Lourd"), default);
        _banc.Horloge.Avancer(TimeSpan.FromMinutes(1));

        var page = await _banc.Service(_alexis).TirerAsync(0, default);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(page, Web));

        var element = json.RootElement.GetProperty("elements")[0];
        Assert.False(element.TryGetProperty("objs", out _));
        foreach (var champ in new[] { "id", "nom", "creeLe", "modifieLe", "auteur", "modifiePar", "vignette", "taille", "revision", "supprime" })
        {
            Assert.True(element.TryGetProperty(champ, out _), champ);
        }

        Assert.True(json.RootElement.TryGetProperty("curseur", out _));
        Assert.True(json.RootElement.TryGetProperty("suite", out _));
        Assert.Null(typeof(DessinResume).GetProperty("Objs"));
    }

    [Fact]
    public async Task Le_dessin_complet_rend_objs_tel_quel()
    {
        await _banc.Service(_alexis).EnregistrerAsync("complet", Banc.Corps("Complet"), default);

        var dessin = await _banc.Service(_alexis).LireAsync("complet", default);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(dessin, Web));

        var objs = json.RootElement.GetProperty("objs");
        Assert.Equal(JsonValueKind.Array, objs.ValueKind);
        Assert.Equal("line", objs[0].GetProperty("t").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("élan")]
    [InlineData("x.y")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789")]
    public async Task Un_identifiant_invalide_donne_400(string id)
    {
        var service = _banc.Service(_alexis);

        var erreur = await Assert.ThrowsAsync<ValidationException>(() => service.EnregistrerAsync(id, Banc.Corps("X"), default));
        Assert.Equal(400, erreur.CodeStatut);
        Assert.True(erreur.Erreurs.ContainsKey("id"));
        await Assert.ThrowsAsync<ValidationException>(() => service.LireAsync(id, default));
        await Assert.ThrowsAsync<ValidationException>(() => service.SupprimerAsync(id, default));
        Assert.Empty(_banc.Lignes());
    }

    [Theory]
    [InlineData("mh3k2x1a9z")]
    [InlineData("A_b-9")]
    public async Task Les_identifiants_de_l_app_sont_acceptes(string id)
    {
        var resume = await _banc.Service(_alexis).EnregistrerAsync(id, Banc.Corps("Ok"), default);
        Assert.Equal(id, resume.Id);
    }

    [Fact]
    public async Task Un_corps_incomplet_est_refuse_champ_par_champ()
    {
        var corps = new DessinEcriture("  ", null, null, JsonDocument.Parse("{}").RootElement.Clone(), "pas une image");

        var erreur = await Assert.ThrowsAsync<ValidationException>(
            () => _banc.Service(_alexis).EnregistrerAsync("incomplet", corps, default));

        Assert.True(erreur.Erreurs.ContainsKey("nom"));
        Assert.True(erreur.Erreurs.ContainsKey("objs"));
        Assert.True(erreur.Erreurs.ContainsKey("vignette"));
    }
}
