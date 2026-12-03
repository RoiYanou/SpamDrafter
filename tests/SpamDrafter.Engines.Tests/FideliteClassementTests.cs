using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 19, lot D (D-104) : test de fidélité du classement des decks.</summary>
public class FideliteClassementTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "fidelite-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    private static List<IReadOnlyList<DuelSlot>> Meta(SimKnowledge kb)
    {
        var rng = new Rng(4);
        return Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
    }

    [Fact]
    public void Les_decks_et_les_adversaires_sont_fixes_par_la_graine()
    {
        if (Kb is not { } kb) return;
        var meta = Meta(kb);
        var extra = new FidelityDeck("Cuisinier 01", "cuisinier", Bench.RandomDeck(kb, new Rng(77)));
        var a = DeckFidelity.BuildDecks(kb, meta, 5, 6, 3, [extra, extra]);
        var b = DeckFidelity.BuildDecks(kb, meta, 5, 6, 3, [extra]);
        Assert.Equal(a.Select(d => DeckFidelity.Key(d.Deck)), b.Select(d => DeckFidelity.Key(d.Deck)));
        Assert.Equal(a.Count, a.Select(d => DeckFidelity.Key(d.Deck)).Distinct().Count());   // pas deux fois le même deck
        Assert.Equal(meta.Select(DeckFidelity.Key), a.Take(3).Select(d => DeckFidelity.Key(d.Deck)));
        Assert.Contains(a, d => d.Origin == "cuisinier");
        Assert.All(a, d => Assert.Equal(d.Deck.Count, d.Deck.Select(s => s.CardId).Distinct().Count()));
        var field = DeckFidelity.BuildField(kb, meta, 4, 3);
        Assert.Equal(7, field.Count);
        Assert.Equal(field.Select(DeckFidelity.Key), DeckFidelity.BuildField(kb, meta, 4, 3).Select(DeckFidelity.Key));
    }

    [Fact]
    public void Un_juge_note_les_decks_se_reprend_et_se_compare_a_la_reference()
    {
        if (Kb is not { } kb) return;
        var meta = Meta(kb);
        var decks = DeckFidelity.BuildDecks(kb, meta, 3, 6, 5);
        var field = DeckFidelity.BuildField(kb, meta, 2, 5);
        var fast = DeckFidelity.Judge(kb, _root, "rapide", decks, field, 1, 9);
        Assert.Equal(decks.Count, fast.Scores.Count);
        Assert.Equal(decks.Count * field.Count * 2, fast.Duels);
        Assert.Equal(0, fast.Errors);
        Assert.All(fast.Scores, x => Assert.InRange(x, 0, 1));
        Assert.True(File.Exists(DeckFidelity.JudgePath(_root, "rapide")));

        var messages = new List<string>();
        var again = DeckFidelity.Judge(kb, _root, "rapide", decks, field, 1, 9, report: messages.Add);
        Assert.Contains(messages, m => m.Contains("repris"));
        Assert.Equal(fast.Scores, again.Scores);
        var other = DeckFidelity.Judge(kb, _root, "rapide", decks, field, 1, 10);        // autre graine : rejoué
        Assert.NotEqual(fast.Key, other.Key);

        var self = DeckFidelity.Compare(fast, fast);
        Assert.Equal(1, self.Spearman, 6);
        Assert.Equal(1, self.TopShare, 6);
        Assert.Equal(1, self.SpearmanGood, 6);
        Assert.Equal(fast.Scores.Count / 2, self.GoodCount);
        var heur = DeckFidelity.Judge(kb, _root, "heuristique", decks, field, 1, 9);
        var row = DeckFidelity.Compare(fast, heur);
        Assert.InRange(row.Spearman, -1, 1);
        Assert.InRange(row.Reliability, 0, 1);
        var gaps = DeckFidelity.Gaps(fast, heur);
        Assert.Equal(decks.Count, gaps.Count);
        Assert.Equal(gaps.Select(g => Math.Abs(g.RankGap)).OrderDescending(), gaps.Select(g => Math.Abs(g.RankGap)));
        Assert.Throws<ArgumentException>(() => DeckFidelity.Judge(kb, _root, DeckFidelity.OracleJudge, decks, field, 1, 9));   // pas d'oracle chargé
    }
}
