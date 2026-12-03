using SpamDrafter.Engines.Ranking;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 19, lot B (D-104) : détecteur de cartes mal jouées (écart par carte contre le joueur de référence).</summary>
public class CartesMalJoueesTests
{
    private static PairResult Pair(string a, string b, double scoreA, params CardScore[] cards) =>
        new(a, b, (int)Math.Round(1000 * scoreA), 1000 - (int)Math.Round(1000 * scoreA), 0, 0, 0, 1, "banc2") { Cards = cards };

    [Fact]
    public void L_ecart_par_carte_a_sa_marge_et_son_z()
    {
        var p = Pair("rapide", "fort", 0.40, new CardScore("x", 400, 0.30) { Spread = 0.2 }, new CardScore("y", 400, 0.41) { Spread = 0.2 });
        var gaps = PlayerRanking.CardGaps(p);
        var x = gaps[0];
        Assert.Equal("x", x.Card);                                                     // le pire d'abord
        Assert.Equal(-0.10, x.Gap, 6);
        Assert.Equal(1.96 * 0.2 / 10, x.Margin, 6);                                    // 100 face-à-face
        Assert.Equal(-5, x.Z, 6);
        Assert.Empty(PlayerRanking.CardGaps(Pair("a", "b", 0.5, new CardScore("z", 20, 0.1) { Spread = 0.2 })));   // trop peu de duels
    }

    [Fact]
    public void Le_detecteur_se_place_du_cote_du_joueur_teste_et_range_les_cartes()
    {
        var pairs = new[]
        {
            Pair("rapide", "fort", 0.40, new CardScore("x", 400, 0.30) { Spread = 0.2 }, new CardScore("y", 400, 0.40) { Spread = 0.2 }),
            // La référence est en A : son bon score avec « y » est un mauvais score pour le joueur testé.
            Pair("fort", "heuristique", 0.55, new CardScore("x", 400, 0.55) { Spread = 0.2 }, new CardScore("y", 400, 0.60) { Spread = 0.2 }),
            Pair("rapide", "heuristique", 0.45, new CardScore("y", 400, 0.10) { Spread = 0.2 }),   // sans la référence : ignorée
        };
        var review = PlayerRanking.CardReview(pairs, "fort");
        Assert.Equal(["x", "y"], review.Select(r => r.Card));
        var x = review[0];
        Assert.Equal(["heuristique", "rapide"], x.ByPlayer.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(-0.10, x.ByPlayer["rapide"].Gap, 6);
        Assert.Equal("à travailler", x.Verdict);                                       // z = −5
        var y = review[1];
        Assert.Equal(-0.05, y.ByPlayer["heuristique"].Gap, 6);                         // vu du côté de l'heuristique
        Assert.Equal(0.40, y.ByPlayer["heuristique"].Score, 6);
        Assert.Equal(-2.5, y.Worst, 6);
        Assert.Equal("à surveiller", y.Verdict);
    }
}
