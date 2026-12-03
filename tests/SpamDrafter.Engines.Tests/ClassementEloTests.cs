using SpamDrafter.Engines.Ranking;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 18, lot A (D-102) : classement Elo des joueurs, reprise, decks en miroir, deck contre la méta.</summary>
public class ClassementEloTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "classement-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    /// <summary>Bilan « parfait » d'une paire de joueurs d'Elo connu (proportions exactes du modèle).</summary>
    private static PairResult Exact(string a, string b, double eloA, double eloB, int n, double drawShare = 0)
    {
        var p = 1 / (1 + Math.Pow(10, (eloB - eloA) / 400));
        var draws = (int)Math.Round(n * drawShare);
        var winsA = (int)Math.Round((n - draws) * p);
        return new PairResult(a, b, winsA, n - draws - winsA, draws, 0, 0, 0, "x");
    }

    [Fact]
    public void L_Elo_retrouve_des_joueurs_de_force_connue()
    {
        var elo = new Dictionary<string, double> { ["hasard"] = 900, ["heuristique"] = 1500, ["recherche"] = 1700, ["x"] = 1350 };
        var names = elo.Keys.ToList();
        var pairs = new List<PairResult>();
        for (var i = 0; i < names.Count; i++)
        for (var j = i + 1; j < names.Count; j++)
            pairs.Add(Exact(names[i], names[j], elo[names[i]], elo[names[j]], 1_000_000));
        var fit = PlayerRanking.FitElo(names, pairs);
        Assert.Equal(1500, fit["heuristique"], 6);                                   // repère fixe
        foreach (var n in names) Assert.InRange(fit[n], elo[n] - 2, elo[n] + 2);     // l'égalité fictive ne compte presque pas

        // Une égalité vaut une demi-victoire : 300 victoires + 200 égalités sur 800 = 50 % → même Elo.
        var even = PlayerRanking.FitElo(["heuristique", "x"], [new PairResult("heuristique", "x", 300, 300, 200, 0, 0, 0, "x")]);
        Assert.Equal(even["heuristique"], even["x"], 6);
    }

    [Fact]
    public void Un_joueur_qui_gagne_tout_reste_fini_et_est_signale()
    {
        var pairs = new List<PairResult> { new("heuristique", "hasard", 400, 0, 0, 0, 0, 0, "x") };
        var res = PlayerRanking.Rank(["heuristique", "hasard"], pairs, bootstrap: 50);
        Assert.All(res.Rows, r => Assert.True(double.IsFinite(r.Elo) && double.IsFinite(r.Low) && double.IsFinite(r.High)));
        Assert.Equal("heuristique", res.Rows[0].Player);
        Assert.Contains(res.Warnings, w => w.Contains("écart trop grand"));
        Assert.True(res.Rows[1].Low <= res.Rows[1].Elo && res.Rows[1].Elo <= res.Rows[1].High);
    }

    [Fact]
    public void Les_decks_en_miroir_sont_les_memes_pour_une_meme_graine()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(2);
        var meta = Enumerable.Range(0, 5).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var a = PlayerRanking.Decks(kb, meta, 300, 11);
        var b = PlayerRanking.Decks(kb, meta, 300, 11);
        Assert.Equal(a.Select(d => string.Join("|", d)), b.Select(d => string.Join("|", d)));
        Assert.NotEqual(a.Select(d => string.Join("|", d)), PlayerRanking.Decks(kb, meta, 300, 12).Select(d => string.Join("|", d)));
        Assert.All(a, d => Assert.Equal(d.Count, d.Select(s => s.CardId).Distinct().Count()));   // pas de doublon (D-020)
        var fromMeta = a.Count(d => meta.Any(m => m.SequenceEqual(d)));
        Assert.InRange(fromMeta, 90, 150);                                            // ≈ 40 % (+ quelques variantes identiques)
    }

    [Fact]
    public void Le_classement_reprend_sans_rejouer_et_se_reproduit()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(3);
        var meta = Enumerable.Range(0, 4).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var first = PlayerRanking.Run(kb, _root, ["hasard", "rapide"], 20, 5, meta, bootstrap: 20);
        Assert.Equal((1, 0), (first.PairsPlayed, first.PairsReused));
        Assert.Equal(20, first.Pairs[0].Counted + first.Pairs[0].Errors);
        Assert.Equal(0, first.Pairs[0].Errors);
        Assert.True(File.Exists(Path.Combine(_root, "classement.json")));

        // Ajout d'un joueur : seules ses paires sont jouées ; la paire déjà jouée est reprise telle quelle.
        var second = PlayerRanking.Run(kb, _root, ["hasard", "rapide", "rapide-v1"], 20, 5, meta, bootstrap: 20);
        Assert.Equal((2, 1), (second.PairsPlayed, second.PairsReused));
        Assert.Equal(first.Pairs[0], second.Pairs.Single(p => p.A == "hasard" && p.B == "rapide"));

        // Autres réglages (nombre de duels) : la paire est rejouée ; même graine ailleurs : même bilan.
        var other = Path.Combine(_root, "autre");
        var third = PlayerRanking.Run(kb, other, ["hasard", "rapide"], 20, 5, meta, bootstrap: 20);
        Assert.Equal(first.Pairs[0] with { Seconds = 0 }, third.Pairs[0] with { Seconds = 0 });
        var fourth = PlayerRanking.Run(kb, other, ["hasard", "rapide"], 22, 5, meta, bootstrap: 20);
        Assert.Equal(1, fourth.PairsPlayed);
        Assert.Throws<ArgumentException>(() => PlayerRanking.Run(kb, other, ["hasard", "inconnu"], 2, 5, meta));
    }

    [Fact]
    public void Un_deck_contre_la_meta_est_mesure_dans_les_deux_places()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(4);
        var meta = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var (score, margin, counted, errors, _) = PlayerRanking.DeckVersusMeta(kb, meta[0], meta, "rapide", 3, 9);
        Assert.Equal((18, 0), (counted, errors));                                     // 3 adversaires × 2 places × 3
        Assert.InRange(score, 0, 1);
        Assert.True(margin > 0);
        Assert.Equal(score, PlayerRanking.DeckVersusMeta(kb, meta[0], meta, "rapide", 3, 9).Score);   // même graine
    }
}
