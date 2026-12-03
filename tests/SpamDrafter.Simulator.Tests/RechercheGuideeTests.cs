using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Tests;

/// <summary>Phase 18, lot D (D-102) : recherche guidée par la politique, information cachée, calage de la note.</summary>
public class RechercheGuideeTests
{
    private static readonly Lazy<SimKnowledge?> Kb = new(() => Load("1.31") ?? Load("1.30"));
    private static readonly Lazy<PolicyNetwork> Policy = new(() => PolicyTrainer.Train(Kb.Value!, Games(Kb.Value!, 40, 21),
        new PolicyTrainerSettings { Epochs = 1, Hidden = [16, 8], GamesPerStep = 4, MaxThreads = 2 }).Policy);

    private static SimKnowledge? Load(string version)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", version);
            if (File.Exists(Path.Combine(p, "manifest.json"))) return SimKnowledge.Load(p);
        }
        return null;
    }

    private static List<PolicyGame> Games(SimKnowledge kb, int count, ulong seed)
    {
        var rng = new Rng(seed);
        return Enumerable.Range(0, count).Select(i => PolicyJournal.Play(kb, i, rng.NextULong(), Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng),
            new FastPlayer(rng.NextULong()), new FastPlayer(rng.NextULong()), "hasard+hasard")).ToList();
    }

    /// <summary>Une position en cours de partie, l'adversaire ayant au moins deux cartes en vie.</summary>
    private static Duel MidGame(SimKnowledge kb, ulong seed, bool smoke)
    {
        var rng = new Rng(seed);
        for (; ; )
        {
            var duel = new Duel(kb, Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng), rng.NextULong()) { Log = { Enabled = false } };
            var fast = new FastPlayer(rng.NextULong());
            duel.Deciders[0] = duel.Deciders[1] = fast;
            duel.Start();
            for (var t = 0; t < 4 && duel.Phase == DuelPhase.Main; t++)
            {
                for (var n = 0; n < 60 && duel.Phase == DuelPhase.Main; n++)
                {
                    var c = fast.Choose(duel, duel.LegalActions());
                    if (c is null) break;
                    duel.Apply(c);
                }
                if (duel.Phase == DuelPhase.Main) duel.EndTurn();
            }
            if (duel.Phase != DuelPhase.Main) continue;
            var foes = duel.Players[1 - duel.CurrentPlayer].Board;
            if (foes.Count(c => c.IsAlive) < 3) continue;
            if (smoke) foreach (var c in foes.Where(c => c.IsAlive).Take(2)) c.AddStatus(StatusKind.Smoked, 0, 0);
            if (smoke && !PolicyMoves.Groups(duel.LegalActions(), duel.CurrentPlayer).Any(g => g.Hidden && g.Options.Count == 2)) continue;
            return duel;
        }
    }

    [Fact]
    public void Les_cibles_cachees_forment_un_seul_choix()
    {
        if (Kb.Value is not { } kb) return;
        var duel = MidGame(kb, 31, smoke: true);
        var options = duel.LegalActions();
        var moves = PolicyMoves.Rank(Policy.Value, duel, options);
        // Chaque action est dans un et un seul choix ; les probabilités font 1.
        Assert.Equal(Enumerable.Range(0, options.Count), moves.SelectMany(m => m.Options).Order());
        Assert.Single(moves, m => m.IsEndTurn);
        Assert.Equal(1, moves.Sum(m => Math.Exp(m.LogProb)), 4);
        foreach (var m in moves.Where(m => m.Hidden))
            Assert.All(m.Options, k => Assert.True(options[k].Cast!.Target!.IsSmokeHidden));
        Assert.Contains(moves, m => m.Hidden && m.Options.Length == 2);
    }

    [Fact]
    public void Les_cartes_cachees_sont_rangees_au_hasard_et_les_autres_ne_bougent_pas()
    {
        if (Kb.Value is not { } kb) return;
        var duel = MidGame(kb, 32, smoke: true);
        var me = duel.CurrentPlayer;
        Dictionary<string, int> Slots(Duel d) => d.Players[1 - me].Board.ToDictionary(c => c.Uid, c => c.Slot);
        var before = Slots(duel);
        var hidden = duel.Players[1 - me].Board.Where(c => c.IsAlive && c.IsSmokeHidden).Select(c => c.Uid).ToHashSet();
        var swapped = 0;
        for (ulong s = 0; s < 60; s++)
        {
            var copy = duel.Clone(reseed: s);
            copy.ShuffleHidden(me, new Rng(s));
            var after = Slots(copy);
            Assert.Equal(before.Values.Order(), after.Values.Order());
            foreach (var (uid, slot) in before) if (!hidden.Contains(uid)) Assert.Equal(slot, after[uid]);
            if (hidden.Any(u => before[u] != after[u])) swapped++;
        }
        Assert.InRange(swapped, 15, 45);
        Assert.Equal(before, Slots(duel));                   // la vraie partie n'est pas touchée
    }

    [Fact]
    public void Le_classement_des_choix_ne_depend_pas_de_la_vraie_place_des_cartes_cachees()
    {
        if (Kb.Value is not { } kb) return;
        for (ulong s = 40; s < 46; s++)
        {
            var a = MidGame(kb, s, smoke: true);
            var b = a.Clone();
            var hidden = b.Players[1 - b.CurrentPlayer].Board.Where(c => c.IsAlive && c.IsSmokeHidden).ToList();
            (hidden[0].Slot, hidden[1].Slot) = (hidden[1].Slot, hidden[0].Slot);
            var settings = new GuidedSettings { Simulations = 24, TopK = 4 };
            var ra = new GuidedPlayer(7, Policy.Value, settings).Search(a, a.LegalActions());
            var rb = new GuidedPlayer(7, Policy.Value, settings).Search(b, b.LegalActions());
            // Les tirages diffèrent (même graine, places différentes), mais le classement de la politique est le même.
            var pa = PolicyMoves.Rank(Policy.Value, a, a.LegalActions()).Select(m => Math.Round(m.LogProb, 4));
            var pb = PolicyMoves.Rank(Policy.Value, b, b.LegalActions()).Select(m => Math.Round(m.LogProb, 4));
            Assert.Equal(pa, pb);
            Assert.True(ra.Visits > 0 && rb.Visits > 0);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(3, false)]
    public void Le_joueur_guide_joue_des_parties_completes_et_reproductibles(int depth, bool fast)
    {
        if (Kb.Value is not { } kb) return;
        var settings = new GuidedSettings { Simulations = 16, TopK = 4, Depth = depth, FastRollouts = fast };
        BenchResult Play() => Bench.Run(kb, s => new GuidedPlayer(s, Policy.Value, settings), s => new FastPlayer(s), 6, 5);
        var a = Play();
        Assert.Equal((0, 0), (a.Errors, a.Unfinished));
        var b = Play();
        Assert.Equal((a.WinsA, a.WinsB, a.Draws), (b.WinsA, b.WinsB, b.Draws));
    }

    [Fact]
    public void Reflechir_ne_change_pas_la_partie_en_cours()
    {
        if (Kb.Value is not { } kb) return;
        var duel = MidGame(kb, 50, smoke: false);
        var before = duel.StateKey();
        var steps = duel.Steps.Count;
        new GuidedPlayer(3, Policy.Value, new GuidedSettings { Simulations = 24, Depth = 2 }).Choose(duel, duel.LegalActions());
        Assert.Equal(before, duel.StateKey());
        Assert.Equal(steps, duel.Steps.Count);
    }

    [Fact]
    public void Les_reglages_se_lisent_et_les_fautes_sont_refusees()
    {
        var s = GuidedSettings.Parse(["sims=96", "topk=8", "prof=2", "tours=2", "conf=0.02", "echelle=900", "suite=rapide"]);
        Assert.Equal((96, 8, 2, 2, 0.02, 900.0, true), (s.Simulations, s.TopK, s.Depth, s.Horizon, s.PriorWeight, s.Scale, s.FastRollouts));
        Assert.Throws<ArgumentException>(() => GuidedSettings.Parse(["inconnu=1"]));
        Assert.Throws<ArgumentException>(() => GuidedSettings.Parse(["sims"]));
        Assert.Throws<ArgumentException>(() => GuidedSettings.Parse(["suite=autre"]));
    }

    [Fact]
    public void Le_calage_de_la_note_retrouve_une_echelle_connue()
    {
        var rng = new Rng(4);
        var data = Enumerable.Range(0, 20_000).Select(_ =>
        {
            var score = (rng.NextDouble() - 0.5) * 8000;
            var p = 1 / (1 + Math.Exp(-(0.2 + score / 1200)));
            return (score, rng.NextDouble() < p ? 1.0 : 0.0);
        }).ToList();
        var fit = LeafCalibration.Fit(data);
        Assert.InRange(fit.Scale, 1100, 1300);
        Assert.InRange(fit.Bias, 0.1, 0.3);
    }

    /// <summary>Lot E : sans exploration, un choix écarté par la politique n'est jamais joué ; avec, il peut l'être.</summary>
    [Fact]
    public void L_exploration_etudie_aussi_un_choix_ecarte()
    {
        if (Kb.Value is not { } kb) return;
        var duel = MidGame(kb, 51, smoke: false);
        var options = duel.LegalActions();
        var top = PolicyMoves.Rank(Policy.Value, duel, options)[0].Options;
        bool IsTop(ulong seed, double explore) => new GuidedPlayer(seed, Policy.Value,
            GuidedSettings.Parse([FormattableString.Invariant($"explo={explore}"), "sims=8", "topk=1"])).Search(duel, options).Move.Options.SequenceEqual(top);
        var seeds = Enumerable.Range(0, 30).Select(i => (ulong)i).ToList();
        Assert.All(seeds, s => Assert.True(IsTop(s, 0)));
        Assert.Contains(seeds, s => !IsTop(s, 1));
    }

    /// <summary>Lot E : le journal garde l'avis de la recherche, se relit, se rejoue, et refuse une ligne coupée.</summary>
    [Fact]
    public void Le_journal_garde_l_avis_de_la_recherche()
    {
        if (Kb.Value is not { } kb) return;
        var rng = new Rng(61);
        var settings = new GuidedSettings { Simulations = 6, TopK = 3, Explore = 0.5 };
        var game = PolicyJournal.Play(kb, 1, 62, Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng),
            new GuidedPlayer(1, Policy.Value, settings), new GuidedPlayer(2, Policy.Value, settings), "x");
        Assert.Equal(game.Decisions.Length, game.Studied!.Length);
        Assert.Contains(game.Studied, s => s.Count >= 2);
        var line = PolicyJournal.ToLine(game);
        var back = PolicyJournal.TryParse(line)!;
        Assert.Equal(line, PolicyJournal.ToLine(back));
        Assert.Null(PolicyJournal.TryParse(line[..line.LastIndexOf(',')]));                                  // dernière décision perdue
        var train = new PolicyTrainerSettings();
        var seen = 0;
        PolicyJournal.ReplayNumbered(kb, back, (duel, options, chosen, number) =>
        {
            var studied = back.Studied![number];
            if (studied.Count < 2) return;
            Assert.Contains(studied, c => c.Option == chosen || (c.Option >= 0 && chosen >= 0 && options[c.Option].Cast?.Ability == options[chosen].Cast?.Ability));
            var t = train.TargetFor(back, number, duel, options, chosen)!;
            Assert.Equal(1, t.Mass.Sum(), 6);
            Assert.Equal(options.Count + 1, t.Group.Length);
            seen++;
        });
        Assert.True(seen > 3);
        // Sans l'avis de la recherche (autre joueur) : ancien format, relu comme avant.
        Assert.Equal(9, PolicyJournal.ToLine(Games(kb, 1, 63)[0]).Split(';').Length);
    }

    /// <summary>Lot E : la cible suit la recherche, reste l'avis de départ quand la recherche n'en a pas, et se méfie des choix peu étudiés.</summary>
    [Fact]
    public void La_cible_amelioree_suit_la_recherche_avec_prudence()
    {
        if (Kb.Value is not { } kb) return;
        var duel = MidGame(kb, 64, smoke: false);
        var options = duel.LegalActions();
        double[] Mass(params (int Option, int Visits, double Mean, double P)[] s) =>
            PolicyTarget.Improved(duel, options, s.Select(x => new StudiedChoice(x.Option, x.Visits, x.Mean, Math.Log(x.P))).ToList(), 30, 8, 0.003).Mass;

        var same = Mass((0, 16, 0.6, 0.5), (1, 16, 0.6, 0.3));
        Assert.Equal([0.5, 0.3, 0.2], same.Select(m => Math.Round(m, 6)));                                   // pas d'avis : rien ne bouge
        var better = Mass((0, 16, 0.6, 0.5), (1, 16, 0.7, 0.3));
        Assert.True(better[1] > better[0]);
        Assert.Equal(0.2, better[2], 6);                                                                     // les autres gardent leur part
        var few = Mass((0, 16, 0.6, 0.5), (1, 2, 0.7, 0.3));
        Assert.True(few[1] > 0.3 && few[1] < better[1]);                                                     // peu de suites : moins de confiance
        // Erreur la plus petite quand la politique vaut la cible ; gradient nul à cet endroit.
        var target = new PolicyTarget([0, 1, 1], [0.3, 0.7]);
        double Loss(double a, double b, double c) => target.Loss([a, b, c], new double[3], new double[2]);
        var atTarget = Loss(Math.Log(0.3), Math.Log(0.2), Math.Log(0.5));
        Assert.Equal(atTarget, Loss(Math.Log(0.3), Math.Log(0.6), Math.Log(0.1)), 9);                         // répartition dans le groupe : libre
        Assert.True(Loss(Math.Log(0.4), Math.Log(0.2), Math.Log(0.4)) > atTarget);
    }
}
