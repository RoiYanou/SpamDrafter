using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 20 (préparation) : oracle de deck repris d'un oracle existant, et comparaison de deux oracles dans le test de fidélité.</summary>
public class OracleRepriseTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "oracle20-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    private static List<PlayedDuel> Duels(SimKnowledge kb, int seed, int n)
    {
        var rng = new Rng((ulong)seed);
        return Enumerable.Range(0, n).Select(i => new PlayedDuel(Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng), i % 2, i)).ToList();
    }

    [Fact]
    public void Un_oracle_repris_part_des_poids_du_depart_et_refuse_une_autre_forme()
    {
        if (Kb is not { } kb) return;
        var (first, _) = DeckOracle.Train(kb, Duels(kb, 5, 200), new TrainerSettings { Epochs = 1, Hidden = [4], MaxThreads = 2 });
        var deckA = Bench.RandomDeck(kb, new Rng(9));
        var deckB = Bench.RandomDeck(kb, new Rng(10));

        // Zéro pas d'apprentissage (pas d'exemple appris en plus) : impossible avec Epochs = 0, donc un passage à pas nul.
        var (same, _) = DeckOracle.Train(kb, Duels(kb, 6, 100), new TrainerSettings { Epochs = 1, Hidden = [4], MaxThreads = 2, LearningRate = 0, WeightDecay = 0, Start = first.Network });
        Assert.Equal(first.WinProbability(deckA, deckB), same.WinProbability(deckA, deckB), 6);

        var (moved, _) = DeckOracle.Train(kb, Duels(kb, 6, 100), new TrainerSettings { Epochs = 2, Hidden = [4], MaxThreads = 2, LearningRate = 1e-2f, Start = first.Network, Origin = "repris" });
        Assert.NotEqual(first.WinProbability(deckA, deckB), moved.WinProbability(deckA, deckB), 6);
        Assert.Equal("repris", moved.Network.Origin);
        Assert.Equal(first.Network.Layers, moved.Network.Layers);
        Assert.NotEqual("repris", first.Network.Origin);   // le départ n'est pas modifié

        Assert.Throws<ArgumentException>(() => DeckOracle.Train(kb, Duels(kb, 6, 100), new TrainerSettings { Epochs = 1, Hidden = [8], MaxThreads = 2, Start = first.Network }));
    }

    [Fact]
    public void Le_juge_oracle_fichier_donne_les_notes_de_ce_fichier()
    {
        if (Kb is not { } kb) return;
        var (oracle, _) = DeckOracle.Train(kb, Duels(kb, 5, 200), new TrainerSettings { Epochs = 1, Hidden = [4], MaxThreads = 2 });
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, "autre.bin");
        oracle.Save(file);
        var loaded = DeckOracle.Load(kb, file);

        var rng = new Rng(4);
        var meta = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var decks = DeckFidelity.BuildDecks(kb, meta, 3, 4, 5);
        var field = DeckFidelity.BuildField(kb, meta, 2, 5);
        var judge = DeckFidelity.OracleFilePrefix + file;
        Assert.True(DeckFidelity.IsOracle(judge));
        Assert.False(DeckFidelity.IsOracle("rapide"));

        var byFile = DeckFidelity.Judge(kb, _root, judge, decks, field, 1, 9);
        var byData = DeckFidelity.Judge(kb, _root, DeckFidelity.OracleJudge, decks, field, 1, 9, loaded);
        Assert.Equal(byData.Scores, byFile.Scores);
        Assert.Equal(0, byFile.Duels);
        Assert.Equal(1, DeckFidelity.Reliability(byFile));
        Assert.True(File.Exists(DeckFidelity.JudgePath(_root, judge)));
        Assert.NotEqual(DeckFidelity.JudgePath(_root, judge), DeckFidelity.JudgePath(_root, DeckFidelity.OracleJudge));
    }
}
