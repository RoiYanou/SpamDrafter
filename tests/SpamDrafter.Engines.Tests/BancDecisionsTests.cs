using SpamDrafter.Engines.Meta;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Étape 1a (P-034) : banc des décisions qui comptent (création, fichier, mesure d'un joueur).</summary>
public class BancDecisionsTests
{
    private static readonly Lazy<(SimKnowledge Kb, List<IReadOnlyList<DuelSlot>> Meta)?> Data = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.31");
            if (!File.Exists(Path.Combine(p, "manifest.json")) || !File.Exists(SyntheticMeta.DefaultPath(p))) continue;
            var kb = SimKnowledge.Load(p);
            return (kb, SyntheticMeta.Load(SyntheticMeta.DefaultPath(p), kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList());
        }
        return null;
    });

    [Fact]
    public void Le_banc_se_cree_s_enregistre_se_relit_et_mesure_un_joueur()
    {
        if (Data.Value is not { } w) return;
        var games = Evaluation.CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new HeuristicPlayer(s), "heuristique", 3, 41, threads: 2);
        var bench = DecisionBench.Build(w.Kb, games, s => new FastPlayer(s), "essai", 6, 5, firstRollouts: 2, rollouts: 4, threads: 2);
        Assert.Equal(6, bench.Decisions.Count);
        Assert.All(bench.Decisions, d =>
        {
            Assert.Contains(d.Choices, c => c.Options.Length == 0);                    // « finir le tour » est toujours un choix
            Assert.True(d.Choices.Count(c => c.HalfA is not null) >= 2);               // au moins deux choix au second tri
            Assert.InRange(d.Regret(d.Best), -1e-9, 1e-9);
            Assert.InRange(d.Gap, 0, 1);
        });
        var file = Path.Combine(Path.GetTempPath(), $"banc-{Guid.NewGuid():N}.json");
        try
        {
            DecisionBench.Save(file, bench);
            var back = DecisionBench.Load(file);
            Assert.Equal(bench.Decisions.Count, back.Decisions.Count);
            Assert.Equal(bench.Games.Count, back.Games.Count);
            var score = DecisionBench.Measure(w.Kb, back, "hasard", s => new RandomPlayer(s), minGap: 0, threads: 2);
            Assert.Equal(0, score.Errors);
            Assert.Equal(6, score.Decisions);
            Assert.Equal(score.Decisions, DecisionBench.Measure(w.Kb, back, "hasard", s => new RandomPlayer(s), minGap: 0, threads: 2).Decisions);
        }
        finally { File.Delete(file); }
    }
}
