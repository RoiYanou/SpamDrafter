using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Face-à-face équilibrés : seuls ceux que l'oracle juge serrés sont gardés (signal plus fort pour comparer deux joueurs).</summary>
public class MatchsEquilibresTests
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;

    [Fact]
    public void Les_matchs_equilibres_ne_gardent_que_les_face_a_face_que_l_oracle_juge_serres()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(6);
        var meta = Enumerable.Range(0, 4).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        // « Oracle » factice et déterministe : la moitié des face-à-face environ sont serrés.
        double Win(IReadOnlyList<DuelSlot> x, IReadOnlyList<DuelSlot> y) =>
            (string.Join("|", x.Select(s => s.CardId)) + "#" + string.Join("|", y.Select(s => s.CardId))).Aggregate(17, (h, c) => unchecked(h * 31 + c)) % 100 is var v && v < 0 ? (-v) / 100.0 : v / 100.0;
        var list = Ranking.PlayerRanking.BalancedMatchups(kb, meta, 40, 3, Win, 0.15);
        Assert.Equal(40, list.Count);
        Assert.All(list, m => Assert.InRange(Win(m.X, m.Y), 0.35, 0.65));
        Assert.Equal(list.Select(m => Win(m.X, m.Y)), Ranking.PlayerRanking.BalancedMatchups(kb, meta, 40, 3, Win, 0.15).Select(m => Win(m.X, m.Y)));
    }
}
