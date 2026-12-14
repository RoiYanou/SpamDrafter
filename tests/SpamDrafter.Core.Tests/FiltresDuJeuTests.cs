using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Knowledge;

namespace SpamDrafter.Core.Tests;

/// <summary>Filtres « Effets » et « Passifs » repris de la collection du jeu.</summary>
public class FiltresDuJeuTests
{
    private static (KnowledgeBase Kb, List<CardItem> Items)? Make()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.32");
            if (!File.Exists(Path.Combine(p, "effectfilters.json"))) continue;
            var kb = KnowledgeBase.Load(p);
            return (kb, kb.Cards.Select(c => new CardItem(c, kb)).ToList());
        }
        return null;
    }

    [Fact]
    public void Un_passif_sans_aucune_carte_n_est_pas_affiche()
    {
        if (Make() is not { } w) return;
        var browser = new CardBrowser(w.Items, w.Kb);
        Assert.Equal(11, browser.EffectChoices.Count);
        Assert.Equal(34, browser.PassiveChoices.Count);
        foreach (var f in w.Kb.EffectFilters.Where(f => f.Group == "passive"))
            Assert.Equal(f.Cards.Count > 0, browser.PassiveChoices.Single(o => o.Id == f.Id).IsVisible);
    }

    [Fact]
    public void Deux_filtres_coches_se_cumulent_et_Reinitialiser_les_decoche()
    {
        if (Make() is not { } w) return;
        var browser = new CardBrowser(w.Items, w.Kb);
        var fire = browser.EffectChoices.Single(o => o.Label == "Boost feu");
        var heal = browser.EffectChoices.Single(o => o.Label == "Soin");
        fire.IsChecked = true;
        var onlyFire = browser.Items.Count;
        heal.IsChecked = true;
        Assert.True(onlyFire > browser.Items.Count && browser.AnyFilterActive);

        var saved = browser.CaptureFilters();
        var again = new CardBrowser(w.Items, w.Kb);
        again.ApplyFilters(saved);
        Assert.Equal(browser.Items.Count, again.Items.Count);

        browser.ClearFilters();
        Assert.Equal(w.Items.Count, browser.Items.Count);
        Assert.False(browser.AnyFilterActive);
    }
}
