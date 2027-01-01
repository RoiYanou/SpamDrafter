using SpamDrafter.App.ViewModels;
using SpamDrafter.App.Views;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class IconSetTests
{
    [Fact]
    public void Toutes_les_icones_sont_du_xml_valide_avec_des_formes()
    {
        var field = typeof(IconSet).GetField("Sources", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var sources = (Dictionary<string, string>)field.GetValue(null)!;
        Assert.True(sources.Count >= 75);
        foreach (var (key, src) in sources)
        {
            var root = System.Xml.Linq.XElement.Parse("<g>" + src.Replace("'", "\"") + "</g>");
            Assert.True(root.Elements().Any(), $"icône vide : {key}");
            foreach (var e in root.Elements().Where(e => e.Name.LocalName == "path"))
                Assert.Matches(@"^[MmLlHhVvCcSsQqTtAaZz0-9\s,.\-]+$", e.Attribute("d")?.Value ?? "");
        }
    }

    [Fact]
    public void Chaque_emoji_de_decor_de_deck_a_son_illustration()
    {
        foreach (var e in DeckDecor.Emojis)
            Assert.True(IconSet.Resolve(e) is { } key && IconSet.Keys.Contains(key), $"pas d'illustration pour {e}");
    }

    [Theory]
    [InlineData("📁 Mes decks", "dossier", "Mes decks")]
    [InlineData("⚠️ Attention", "avertissement", "Attention")]
    [InlineData("🔒 Thème", "cadenas", "Thème")]
    public void Un_texte_qui_commence_par_un_emoji_est_coupe_en_icone_et_texte(string texte, string cle, string reste)
    {
        var s = IconSet.SplitLeading(texte);
        Assert.NotNull(s);
        Assert.Equal(cle, s!.Value.Key);
        Assert.Equal(reste, s.Value.Tail);
    }

    [Fact]
    public void Un_texte_sans_emoji_reste_un_texte()
    {
        Assert.Null(IconSet.SplitLeading("Mes decks"));
        Assert.Null(IconSet.Resolve("Mes decks"));
    }
}
