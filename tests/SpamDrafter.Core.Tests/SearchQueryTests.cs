using SpamDrafter.Core.Text;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class SearchQueryTests
{
    private static bool M(string haystack, string q) => TextSearch.ContainsAllWords(TextSearch.Normalize(haystack), q);

    [Fact]
    public void Sans_syntaxe_tous_les_mots_sans_accents_ni_majuscules()
    {
        Assert.True(M("Dragon de la Cité Infernale", "dragon cite"));
        Assert.False(M("Dragon de la Cité Infernale", "dragon eau"));
        Assert.True(M("peu importe", ""));
    }

    [Fact]
    public void Guillemets_exclusion_et_ou()
    {
        Assert.True(M("feu rapide", "\"feu rapide\""));
        Assert.False(M("rapide feu", "\"feu rapide\""));
        Assert.False(M("feu rapide", "feu -rapide"));
        Assert.True(M("feu lent", "feu -rapide"));
        Assert.True(M("eau", "feu | eau"));
        Assert.True(M("eau", "feu OU eau"));
        Assert.False(M("terre", "feu | eau"));
    }

    [Fact]
    public void Un_champ_inconnu_est_cherche_comme_du_texte_et_les_nombres_se_comparent()
    {
        var q = SearchQuery.Parse("pv>=600 element:feu");
        Assert.Equal(2, q.Groups.Single().Count);
        Assert.True(q.Matches("", (f, op, v) => f == "pv" ? SearchQuery.Compare(700, op, v) : f == "element" ? true : null));
        Assert.False(q.Matches("", (f, op, v) => f == "pv" ? SearchQuery.Compare(500, op, v) : true));
        Assert.True(M("tag rapide", "tag:rapide"));   // champ inconnu : texte libre
    }
}

public class ToxChangeTests
{
    [Theory]
    [InlineData("Poison~rarity-epic", "Poison~rarity-rare", SpamDrafter.Core.Versions.ChangeTone.Nerf)]
    [InlineData("Poison~rarity-rare", "Poison~rarity-epic", SpamDrafter.Core.Versions.ChangeTone.Buff)]
    [InlineData("", "Brut~rarity-rare", SpamDrafter.Core.Versions.ChangeTone.Buff)]
    [InlineData("Brut~rarity-rare", "", SpamDrafter.Core.Versions.ChangeTone.Nerf)]
    [InlineData("A~rarity-rare|B~rarity-epic", "A~rarity-epic|B~rarity-rare", SpamDrafter.Core.Versions.ChangeTone.Mixed)]
    public void Un_tox_qui_baisse_en_rarete_est_un_nerf(string before, string after, SpamDrafter.Core.Versions.ChangeTone expected) =>
        Assert.Equal(expected, SpamDrafter.Core.Versions.ChangeText.ToneOf(new SpamDrafter.Core.Versions.FieldChange("passives", before, after), null!));
}
