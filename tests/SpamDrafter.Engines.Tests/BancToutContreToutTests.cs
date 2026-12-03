using SpamDrafter.Engines.Ranking;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 19, lot A (D-104) : banc « tout contre tout » (decks différents, toutes les cartes, bilan par carte).</summary>
public class BancToutContreToutTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "banc-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    private static List<IReadOnlyList<DuelSlot>> Meta(SimKnowledge kb)
    {
        var rng = new Rng(3);
        return Enumerable.Range(0, 5).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
    }

    [Fact]
    public void Les_face_a_face_couvrent_toutes_les_cartes_sans_doublon()
    {
        if (Kb is not { } kb) return;
        var meta = Meta(kb);
        var n = 3 * kb.Cards.Count;
        var a = PlayerRanking.Matchups(kb, meta, n, 7);
        var b = PlayerRanking.Matchups(kb, meta, n, 7);
        Assert.Equal(n, a.Count);
        for (var i = 0; i < n; i++)                                                    // même graine → mêmes face-à-face
        {
            Assert.Equal(a[i].X, b[i].X);
            Assert.Equal(a[i].Y, b[i].Y);
        }
        foreach (var (x, y) in a)
            foreach (var d in new[] { x, y })
            {
                Assert.Equal(kb.Settings.CardsPerDeck, d.Count);
                Assert.Equal(d.Count, d.Select(s => s.CardId).Distinct().Count());   // pas de doublon (D-020)
                Assert.All(d, s => Assert.True(s.TalentId is null || kb.Card(s.CardId).Talents.Contains(s.TalentId)));
            }
        Assert.True(a.Count(m => m.X.SequenceEqual(m.Y)) < n / 20);                  // presque jamais le même deck des deux côtés
        // 1ᵉʳ deck : chaque carte tirée à parts égales (paquet repioché), à une carte près par passage du paquet.
        var counts = a.SelectMany(m => m.X).GroupBy(s => s.CardId).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(kb.Cards.Count, counts.Count);
        Assert.InRange(counts.Values.Max() - counts.Values.Min(), 0, 4);
    }

    [Fact]
    public void Le_banc_joue_les_deux_decks_de_chaque_cote_et_donne_un_bilan_par_carte()
    {
        if (Kb is not { } kb) return;
        var meta = Meta(kb);
        var first = PlayerRanking.Run(kb, _root, ["hasard", "rapide"], 30, 5, meta, bootstrap: 20, allVsAll: true);
        var p = first.Pairs.Single();
        Assert.Equal(32, p.Counted + p.Errors);                                        // arrondi à un multiple de 4
        Assert.Equal(0, p.Errors);
        Assert.NotNull(p.Cards);
        var expected = PlayerRanking.Matchups(kb, meta, 8, 5).Sum(m => 4 * m.X.Concat(m.Y).Select(x => x.CardId).Distinct().Count());
        Assert.Equal(expected, p.Cards!.Sum(c => c.Games));                            // chaque face-à-face compte ses 4 duels pour chaque carte des deux decks
        Assert.True(p.ScoreA < 0.5);                                                   // le hasard perd contre la rapide
        Assert.All(p.Cards!, c => Assert.InRange(c.Spread, 0, 0.5));                  // écart type d'un face-à-face, gardé par carte
        Assert.Contains("banc2", p.Settings);

        // Reprise sans rejouer ; le banc et le miroir ne se mélangent pas.
        var again = PlayerRanking.Run(kb, _root, ["hasard", "rapide"], 30, 5, meta, bootstrap: 20, allVsAll: true);
        Assert.Equal((0, 1), (again.PairsPlayed, again.PairsReused));
        Assert.Equal(p.ScoreA, again.Pairs.Single().ScoreA);
        Assert.Equal(p.Cards!.Count, again.Pairs.Single().Cards!.Count);
        var mirror = PlayerRanking.Run(kb, _root, ["hasard", "rapide"], 32, 5, meta, bootstrap: 20);
        Assert.Equal(1, mirror.PairsPlayed);
        Assert.Null(mirror.Pairs.Single().Cards);

        var gaps = PlayerRanking.CardGaps(again.Pairs.Single(), minGames: 1);
        Assert.Equal(gaps.OrderBy(g => g.Gap).Select(g => g.Card), gaps.Select(g => g.Card));
    }
}
