using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Engines.Planning;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase R3 (D-113) : plan de jeu (condition de victoire, menaces, valeur d'un achat) et planificateur raisonné.</summary>
public class PlanDePartieTests(Xunit.Abstractions.ITestOutputHelper output)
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
    public void Le_plan_donne_une_condition_de_victoire_et_un_ordre_d_elimination()
    {
        if (Data.Value is not { } w) return;
        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 3);
        duel.Start();
        var plan = GamePlan.Of(duel, 0);
        output.WriteLine(plan.WinText());
        output.WriteLine(plan.ThreatText());
        Assert.Contains(plan.Allies, a => a.Carrier);
        Assert.True(plan.Allies.Where(a => a.Carrier).Sum(a => a.KillPower) >= GamePlan.CarrierShare * plan.TeamKillPower - 1e-9);
        Assert.StartsWith("Gagner avec", plan.WinText());
        // Toutes les cartes adverses visibles sont rangées, de la plus prioritaire à la moins prioritaire.
        var ranked = plan.Enemies.Where(e => e.Rank > 0).ToList();
        Assert.Equal(Enumerable.Range(1, ranked.Count), ranked.Select(e => e.Rank));
        for (var i = 1; i < ranked.Count; i++) Assert.True(ranked[i - 1].Priority >= ranked[i].Priority);
        Assert.Equal(1, plan.PriorityShare(ranked[0].Card));
    }

    [Fact]
    public void Les_niveaux_d_element_augmentent_les_degats_du_plan_seulement_s_ils_servent()
    {
        if (Data.Value is not { } w) return;
        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 3);
        duel.Start();
        var me = duel.Players[0];
        var before = GamePlan.Of(duel, 0).TeamKillPower;
        var used = GamePlan.Of(duel, 0).Team.SelectMany(s => s.LevelsUsed).FirstOrDefault(e => e != "*");
        var unused = w.Kb.AllTox.Select(t => t.Element).OfType<string>().Distinct()
            .FirstOrDefault(e => GamePlan.Of(duel, 0).Team.All(s => !s.LevelsUsed.Contains(e) && !s.LevelsUsed.Contains("*")));
        if (unused is not null)
        {
            me.ElementLevels[unused] = 30;
            Assert.Equal(before, GamePlan.Of(duel, 0).TeamKillPower, 6);
            me.ElementLevels.Remove(unused);
        }
        if (used is not null)
        {
            me.ElementLevels[used] = me.Level(used) + 10;
            Assert.True(GamePlan.Of(duel, 0).TeamKillPower > before);
        }
    }

    [Fact]
    public void Le_planificateur_raisonne_n_achete_pas_de_tox_inutile_et_donne_ses_raisons()
    {
        if (Data.Value is not { } w) return;
        var games = CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new ReasonedPlayer(s), "raisonne", 30, 1000, threads: 4);
        var t = CommonSenseAudit.Audit(w.Kb, games, (_, _) => "raisonne", threads: 4)["raisonne"];
        output.WriteLine($"{t.Games} parties, {t.Buys} achats, {t.Hearts} Cœurs, fautes sûres {t.SureTotal}, toutes {t.Total}.");
        Assert.True(t.Buys > 50);
        Assert.Equal(0, t.Faults[FaultKind.UselessHeart]);
        Assert.Equal(0, t.Faults[FaultKind.UselessAttackTox]);
        Assert.Equal(0, t.Faults[FaultKind.WrongCarrier]);

        // Chaque décision garde une raison lisible.
        var p0 = new ReasonedPlayer(5);
        var p1 = new ReasonedPlayer(6);
        var duel = new Duel(w.Kb, w.Meta[2], w.Meta[3], 8);
        var reasons = new List<string>();
        var recorder = new Recorder(p0, reasons);
        DuelRunner.Play(duel, recorder, p1);
        Assert.True(reasons.Count > 10);
        Assert.All(reasons, r => Assert.False(string.IsNullOrWhiteSpace(r)));
        Assert.DoesNotContain(reasons, r => r.Contains("D-1") || r.Contains("KI-"));
        foreach (var r in reasons.Distinct().Take(12)) output.WriteLine(r);
    }

    private sealed class Recorder(ReasonedPlayer inner, List<string> reasons) : IDuelPlayer
    {
        public DuelAction? Choose(Duel duel, IReadOnlyList<DuelAction> options)
        {
            var c = inner.Choose(duel, options);
            reasons.Add(inner.LastReason ?? "");
            return c;
        }
        public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets) => inner.ChooseTarget(duel, caster, ability, targets);
        public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) => inner.ChooseOption(duel, caster, ability, options);
        public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) => inner.ChooseAmong(duel, card, kind, options);
    }

    [Fact]
    public void Retirer_un_tox_inutile_ne_coute_rien_au_plan()
    {
        if (Data.Value is not { } w) return;
        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 3);
        duel.Start();
        var plan = GamePlan.Of(duel, 0);
        var holder = plan.Allies[0].Card;
        // Un Cœur d'un élément que personne n'utilise : sans effet possible, donc à refuser.
        var heart = w.Kb.AllTox.FirstOrDefault(t => t is { StatusType: "CoeurElement", ShopPool: not null, Element: { } el }
            && plan.Team.All(s => !s.LevelsUsed.Contains(el) && !s.LevelsUsed.Contains("*")));
        if (heart is null) return;
        var pv = plan.Purchase(holder, heart, null);
        Assert.True(pv.Pointless);
        Assert.False(string.IsNullOrWhiteSpace(pv.Fit.Reason));
        // Le même Cœur déjà porté et remplacé : rien de perdu.
        holder.Toxes.Add(new ToxState(heart, false));
        var any = w.Kb.AllTox.First(t => t.ShopPool is not null && t.StatusType == "Shield");
        var swap = GamePlan.Of(duel, 0).Purchase(holder, any, "T:" + (holder.Toxes.Count - 1));
        Assert.Equal(0, swap.Removed);
        Assert.True(swap.Gain > 0);
    }
}
