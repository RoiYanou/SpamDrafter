using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Tests;

/// <summary>Phase 18, lot C (D-102) : journal rejouable, politique apprise, joueur « politique ».</summary>
public class PolitiqueTests : IDisposable
{
    private static readonly Lazy<SimKnowledge?> Kb = new(() => Load("1.31") ?? Load("1.30"));
    private static readonly Lazy<SimKnowledge?> Kb130 = new(() => Load("1.30"));
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "politique-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    private static SimKnowledge? Load(string version)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", version);
            if (File.Exists(Path.Combine(p, "manifest.json"))) return SimKnowledge.Load(p);
        }
        return null;
    }

    private static List<PolicyGame> Games(SimKnowledge kb, int count, ulong seed, Func<ulong, IDuelPlayer>? player = null)
    {
        player ??= s => new FastPlayer(s);
        var rng = new Rng(seed);
        return Enumerable.Range(0, count).Select(i => PolicyJournal.Play(kb, i, rng.NextULong(), Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng),
            player(rng.NextULong()), player(rng.NextULong()), "hasard+hasard")).ToList();
    }

    [Fact]
    public void Une_partie_du_journal_se_relit_et_se_rejoue_a_l_identique()
    {
        if (Kb.Value is not { } kb) return;
        foreach (var g in Games(kb, 30, 7, s => new HeuristicPlayer(s)))
        {
            var back = PolicyJournal.TryParse(PolicyJournal.ToLine(g));
            Assert.NotNull(back);
            Assert.Equal(PolicyJournal.ToLine(g), PolicyJournal.ToLine(back!));

            // Rejeu : même nombre de décisions, mêmes choix, même vainqueur (sinon Replay lève une exception).
            var seen = new List<int>();
            PolicyJournal.Replay(kb, back!, (duel, options, chosen) =>
            {
                Assert.Equal(DuelPhase.Main, duel.Phase);
                Assert.True(chosen == PolicyJournal.EndTurn || (chosen >= 0 && chosen < options.Count));
                seen.Add(chosen);
            });
            Assert.Equal(g.Decisions.Where(d => d != PolicyJournal.ForcedEnd), seen);
        }
    }

    [Fact]
    public void Une_ligne_coupee_ou_un_journal_faux_sont_refuses()
    {
        if (Kb.Value is not { } kb) return;
        var g = Games(kb, 1, 8)[0];
        var line = PolicyJournal.ToLine(g);
        Assert.Null(PolicyJournal.TryParse(line[..(line.LastIndexOf(';') - 3)]));            // champs manquants
        Assert.Null(PolicyJournal.TryParse("#SDPJ1;en-tête"));
        // Une décision changée : la partie rejouée n'est plus la même (ou devient impossible).
        var wrong = g with { Decisions = g.Decisions.Select(d => d == 0 ? 1 : d).ToArray() };
        Assert.ThrowsAny<Exception>(() => PolicyJournal.Replay(kb, wrong, null));
    }

    [Fact]
    public void Les_notes_rapides_de_la_politique_sont_celles_du_calcul_complet()
    {
        if (Kb.Value is not { } kb) return;
        var games = Games(kb, 12, 9);
        var policy = PolicyTrainer.Train(kb, games, new PolicyTrainerSettings { Epochs = 1, Hidden = [16, 8], GamesPerStep = 4, MaxThreads = 2 }).Policy;
        var (pos, act) = policy.EncodersFor(kb);
        var checkedDecisions = 0;
        PolicyJournal.Replay(kb, games[0], (duel, options, _) =>
        {
            if (options.Count == 0) return;
            var fast = policy.Scores(duel, options);
            Assert.Equal(options.Count + 1, fast.Length);
            var x = new float[pos.Size + act.Size];
            for (var k = 0; k <= options.Count; k++)
            {
                pos.Encode(duel, duel.CurrentPlayer, x.AsSpan(0, pos.Size));
                if (k < options.Count) act.Encode(duel, duel.CurrentPlayer, options[k], x.AsSpan(pos.Size));
                else act.EncodeEndTurn(duel, duel.CurrentPlayer, x.AsSpan(pos.Size));
                // Écart toléré : 0,001 (calculs en float ; un arrondi à 3 décimales échoue au hasard près d'une frontière .xxx5).
                Assert.InRange(fast[k] - policy.Network.Logit(x), -1e-3, 1e-3);
            }
            checkedDecisions++;
        });
        Assert.True(checkedDecisions > 5);
    }

    [Trait("Categorie", "Lent")]
    [Fact]
    public void La_politique_apprend_se_reproduit_et_se_relit()
    {
        if (Kb.Value is not { } kb) return;
        var games = Games(kb, 120, 10);
        var s = new PolicyTrainerSettings { Epochs = 3, Hidden = [32, 16], GamesPerStep = 8, MaxThreads = 3, Seed = 5 };
        var a = PolicyTrainer.Train(kb, games, s);
        var b = PolicyTrainer.Train(kb, games, s with { MaxThreads = 2 });
        Assert.Equal(a.Policy.Network.Weights[0], b.Policy.Network.Weights[0]);              // même graine → même politique
        Assert.True(a.Epochs[^1].TrainLoss < a.Epochs[0].TrainLoss);
        Assert.True(a.TrainDecisions > 1000 && a.ValidationDecisions > 100);
        // Bien mieux qu'un choix au hasard parmi les coups (≈ 1 sur 15 en moyenne).
        Assert.True(a.Epochs[a.BestEpoch - 1].ValidationTop1 > 0.3, $"Accord {a.Epochs[a.BestEpoch - 1].ValidationTop1:P1}.");

        var path = Path.Combine(_root, "politique.bin");
        a.Policy.Save(path);
        var back = PolicyNetwork.Load(path);
        var (loss, top1, _, n) = PolicyTrainer.Evaluate(kb, back, games.Take(5).ToList());
        Assert.Equal(PolicyTrainer.Evaluate(kb, a.Policy, games.Take(5).ToList()), (loss, top1, PolicyTrainer.Evaluate(kb, a.Policy, games.Take(5).ToList()).Top3, n));

        // Le joueur « politique » joue des parties complètes, et se fabrique par son nom.
        var factory = PlayerCatalog.Factory("politique:" + path);
        Assert.NotNull(factory);
        var r = Bench.Run(kb, factory!, seed => new FastPlayer(seed), 20, 3);
        Assert.Equal((0, 0), (r.Errors, r.Unfinished));

        // Une autre version de SPAM (autres codages) est refusée.
        if (Kb130.Value is { } other && other.GameVersion != kb.GameVersion)
            Assert.Throws<InvalidOperationException>(() => back.EncodersFor(other));
    }

    [Fact]
    public void Un_joueur_est_bien_plus_d_accord_avec_son_journal_qu_un_joueur_au_hasard()
    {
        if (Kb.Value is not { } kb) return;
        // La politique rapide tire au hasard entre des cibles équivalentes : elle ne reprend pas toujours son choix.
        var games = Games(kb, 10, 11);
        var (self, n) = PolicyTrainer.Agreement(kb, games, s => new FastPlayer(s));
        var (random, _) = PolicyTrainer.Agreement(kb, games, s => new RandomPlayer(s));
        Assert.True(n > 50);
        Assert.InRange(self, 0.8, 1.0);
        Assert.True(random < self - 0.3, $"Hasard {random:P1}, rapide {self:P1}.");
    }
}
