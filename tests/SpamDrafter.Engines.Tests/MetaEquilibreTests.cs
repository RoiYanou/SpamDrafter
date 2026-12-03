using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase 20 (confirmation par l'intuition) et phase 21 (méta par équilibre, parts de jeu).</summary>
public class MetaEquilibreTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "meta21-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    [Fact]
    public void Les_parts_de_pierre_feuille_ciseaux_sont_egales_et_un_deck_domine_disparait()
    {
        // 0 bat 1, 1 bat 2, 2 bat 0 ; 3 perd contre tout le monde.
        var m = new double[4, 4];
        for (var i = 0; i < 4; i++) m[i, i] = 0.5;
        void Set(int a, int b, double v) { m[a, b] = v; m[b, a] = 1 - v; }
        Set(0, 1, 0.8); Set(1, 2, 0.8); Set(2, 0, 0.8);
        Set(0, 3, 0.9); Set(1, 3, 0.9); Set(2, 3, 0.9);
        var shares = EquilibriumMeta.Shares(m, 60_000);
        for (var i = 0; i < 3; i++) Assert.InRange(shares[i], 0.30, 0.37);
        Assert.True(shares[3] < 0.001);
        Assert.InRange(EquilibriumMeta.Gap(m, shares), -0.01, 0.01);
        Assert.Equal(1, shares.Sum(), 6);
    }

    [Fact]
    public void La_meta_ponderee_repete_chaque_deck_selon_sa_part()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(3);
        var a = Bench.RandomDeck(kb, rng);
        var b = Bench.RandomDeck(kb, rng);
        var c = Bench.RandomDeck(kb, rng);
        var w = EquilibriumMeta.Weighted([(a, 0.6), (b, 0.3), (c, 0.01)], 10);
        Assert.Equal(10, w.Count);
        Assert.Equal(6, w.Count(d => ReferenceEquals(d, a)));
        Assert.Equal(3, w.Count(d => ReferenceEquals(d, b)));
        Assert.Equal(1, w.Count(d => ReferenceEquals(d, c)));   // au moins une fois

        var meta = new List<MetaDeck> { new(a, 0.6, "x") { Share = 0.75 }, new(b, 0.5, "y") { Share = 0.25 } };
        Assert.Equal(30, SyntheticMeta.CookOpponents(meta).Count);
        Assert.Equal(2, SyntheticMeta.CookOpponents([new MetaDeck(a, 0.6, "x"), new MetaDeck(b, 0.5, "y")]).Count);   // sans parts : tels quels

        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, "m.json");
        SyntheticMeta.Save(file, kb, meta, 1, 2, true, TimeSpan.FromMinutes(3), "equilibre", 0.012);
        var back = SyntheticMeta.Load(file, kb);
        Assert.Equal([0.75, 0.25], back.Select(x => x.Share!.Value));
    }

    [Fact]
    public void Un_petit_calcul_d_equilibre_se_fait_et_se_reprend()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(8);
        var start = Enumerable.Range(0, 4).Select(i => new PoolDeck(Bench.RandomDeck(kb, rng), "départ")).ToList();
        start.Add(start[0]);   // doublon ignoré
        var s = new EquilibriumSettings
        {
            Player = "rapide", Pairs = 1, CandidatePairs = 1, VerifyPairs = 3, RefinePairs = 3, RefineTop = 3, MaxIterations = 1, CardsPerIteration = 2, ShareSteps = 2000, Threads = 2, Seed = 5,
            Cook = new CookSettings
            {
                Population = 6, Elites = 2, MutantsPerElite = 2, Generations = 2, ChampionEvery = 0, ScreenOpponents = 4, ScreenPlayer = "rapide",
                ConfirmPlayer = "rapide", ConfirmCandidates = 3, ConfirmOpponents = 4, Proposals = 1,
            },
        };
        var dir = Path.Combine(_root, "eq");
        var messages = new List<string>();
        var state = EquilibriumMeta.Run(kb, dir, s, start, messages.Add);
        Assert.True(state.Finished);
        Assert.Equal(4 + state.Rounds[0].Added, state.Pool.Count);
        Assert.Equal(state.Pool.Count * (state.Pool.Count - 1) / 2, state.Results.Count);   // tout le tableau du groupe final
        Assert.NotNull(state.Refined);                                          // tableau affiné
        Assert.NotEmpty(state.Refined!);
        Assert.All(state.Refined!.Values, r => Assert.Equal(6, r[1]));         // 3 paires = 6 duels
        Assert.All(state.Rounds, r => Assert.Equal(0, r.Errors));
        // Lot 22 A : seules les réponses rejouées (au-dessus de 50 % au premier tri) peuvent entrer, et elles passent la barre une fois rejouées.
        var first = state.Rounds[0];
        Assert.True(first.Verified <= first.Tried && first.Added <= first.Verified);
        if (first.Verified > 0) Assert.True(first.Added == 0 || first.BestResponse > 0.5 + s.Margin);
        if (first.Tried > 0) Assert.False(double.IsNaN(first.ScreenBest));
        var meta = EquilibriumMeta.FinalMeta(state, s);
        Assert.NotEmpty(meta);
        Assert.Equal(1, meta.Sum(m => m.Share!.Value), 6);
        // Versions regroupées à l'affichage (demande de l'utilisateur du 24/11/2026) : un groupe par combinaison de 4 cartes.
        var groups = SyntheticMeta.Groups(meta);
        Assert.Equal(groups.Count, groups.Select(g => EquilibriumMeta.CardsKey(g.Main.Deck)).Distinct().Count());
        Assert.Equal(meta.Count, groups.Sum(g => g.Versions));
        Assert.Equal(1, groups.Sum(g => g.Share!.Value), 6);
        var (gap, best) = EquilibriumMeta.GapAgainstPool(state, meta);
        Assert.InRange(gap, -0.5, 0.5);
        Assert.Equal(4, best.Count);

        var again = new List<string>();
        var resumed = EquilibriumMeta.Run(kb, dir, s, start, again.Add);
        Assert.Contains(again, m => m.Contains("Reprise"));
        Assert.Equal(state.Pool.Count, resumed.Pool.Count);
        Assert.Throws<InvalidOperationException>(() => EquilibriumMeta.Run(kb, dir, s with { Seed = 6 }, start));

        // Arrêté au nombre maximal de tours sans équilibre : relancé avec plus de tours, il continue.
        if (!state.Converged)
        {
            var more = new List<string>();
            var longer = EquilibriumMeta.Run(kb, dir, s with { MaxIterations = 2 }, start, more.Add);
            Assert.Contains(more, m => m.Contains("continue"));
            Assert.True(longer.Iteration >= 2 || longer.Converged);
            Assert.True(longer.Finished);
        }

        var (score, duels, errors) = EquilibriumMeta.Versus(kb, meta, meta, "rapide", 1, 3, 2);
        Assert.Equal(0, errors);
        Assert.Equal(meta.Count * meta.Count * 2, duels);
        Assert.InRange(score, 0.3, 0.7);
    }

    [Fact]
    public void L_intuition_confirme_le_cuisinier_et_refuse_un_fichier_abime()
    {
        if (Kb is not { } kb) return;
        var (none, noWarning) = Intuition.TryLoad(kb, _root);
        Assert.Null(none);
        Assert.Null(noWarning);
        Directory.CreateDirectory(Path.Combine(_root, "meta"));
        File.WriteAllText(Intuition.DefaultPath(_root), "pas un réseau");
        var (bad, warning) = Intuition.TryLoad(kb, _root);
        Assert.Null(bad);
        Assert.Contains("intuition", warning);

        var i = new Intuition(@"C:\x\politique.bin", "abc");
        Assert.Equal(@"politique:C:\x\politique.bin", i.Player);
        Assert.Equal(i.Player, Coordinator.CookSettingsFor(Effort.Normal, null, i).ConfirmPlayer);
        Assert.Equal("heuristique", Coordinator.CookSettingsFor(Effort.Normal, null).ConfirmPlayer);
    }

    [Fact]
    public void La_meta_livree_ne_garde_que_la_meilleure_version_de_chaque_combinaison_de_cartes()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(21);
        var a = Bench.RandomDeck(kb, rng);
        var b = Bench.RandomDeck(kb, rng);
        var a2 = new List<DuelSlot> { a[1], a[0], a[2], a[3] };   // mêmes cartes, autre ordre
        IReadOnlyList<DuelSlot>[] decks = [a, a2, b];
        // a2 bat tout le monde un peu mieux que a ; a et b à égalité.
        var results = new Dictionary<string, double[]>
        {
            [GrandCuisinier.Key(a) + "#" + GrandCuisinier.Key(a2)] = [40, 100],
            [GrandCuisinier.Key(a) + "#" + GrandCuisinier.Key(b)] = [50, 100],
            [GrandCuisinier.Key(a2) + "#" + GrandCuisinier.Key(b)] = [60, 100],
        };
        var state = new EquilibriumMeta.SavedState(kb.GameVersion, "x", 1,
            decks.Select(d => new EquilibriumMeta.SavedDeck("t", d.Select(x => new EquilibriumMeta.SavedSlot(x.CardId, x.TalentId)).ToList())).ToList(),
            results, [], [], true, true);
        var one = EquilibriumMeta.FinalMeta(state, new EquilibriumSettings { ShareSteps = 5000, MinShare = 0, OneVariantPerCards = true });
        Assert.DoesNotContain(one, m => GrandCuisinier.Key(m.Deck) == GrandCuisinier.Key(a));      // la moins bonne version est retirée
        Assert.Contains(one, m => GrandCuisinier.Key(m.Deck) == GrandCuisinier.Key(a2));
        Assert.Equal(one.Count, one.Select(m => EquilibriumMeta.CardsKey(m.Deck)).Distinct().Count());
        var all = EquilibriumMeta.FinalMeta(state, new EquilibriumSettings { ShareSteps = 5000, MinShare = 0, OneVariantPerCards = false });
        Assert.True(all.Count >= one.Count);

        // Regroupement à l'affichage : a et a2 (mêmes cartes) forment un seul groupe, la version la plus jouée en tête.
        var shown = SyntheticMeta.Groups([new MetaDeck(a, 0.5, "x") { Share = 0.2 }, new MetaDeck(b, 0.5, "y") { Share = 0.35 }, new MetaDeck(a2, 0.5, "z") { Share = 0.45 }]);
        Assert.Equal(2, shown.Count);
        Assert.Equal(GrandCuisinier.Key(a2), GrandCuisinier.Key(shown[0].Main.Deck));
        Assert.Equal(0.65, shown[0].Share!.Value, 6);
        Assert.Equal(2, shown[0].Versions);
        Assert.Equal(2, shown[0].Index);
    }
}
