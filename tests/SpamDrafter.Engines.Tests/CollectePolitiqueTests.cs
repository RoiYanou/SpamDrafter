using SpamDrafter.Engines.Policy;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 18, lot C (D-102) : collecte du journal de la politique (reprise, ligne coupée).</summary>
public class CollectePolitiqueTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "journal-politique-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    [Fact]
    public void La_collecte_reprend_et_rejoue_une_ligne_coupee()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(2);
        var meta = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var path = Path.Combine(_root, "journal.txt");

        var first = PolicyCollection.Collect(kb, path, 10, 4, meta, "rapide", threads: 2);
        Assert.Equal((10, 0, 0), (first.Played, first.AlreadyDone, first.Errors));
        var full = File.ReadAllText(path);
        // Arrêt brutal : la dernière ligne est coupée au milieu de ses choix (elle se lirait encore, mais tronquée).
        File.WriteAllText(path, full[..(full.Length - 3)]);
        var second = PolicyCollection.Collect(kb, path, 14, 4, meta, "rapide", threads: 2);
        Assert.Equal((5, 9), (second.Played, second.AlreadyDone));

        var games = PolicyJournal.Read(path);
        Assert.Equal(Enumerable.Range(0, 14), games.Select(g => g.Index).Order());
        Assert.All(games, g => PolicyJournal.Replay(kb, g, null));                     // chaque partie se rejoue à l'identique
        // Même graine ailleurs : mêmes parties (l'ordre d'écriture ne compte pas).
        var other = Path.Combine(_root, "autre.txt");
        PolicyCollection.Collect(kb, other, 14, 4, meta, "rapide", threads: 3);
        Assert.Equal(games.Select(PolicyJournal.ToLine).Order(StringComparer.Ordinal),
            PolicyJournal.Read(other).Select(PolicyJournal.ToLine).Order(StringComparer.Ordinal));
    }
}
