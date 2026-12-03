using SpamDrafter.Engines.Meta;
using SpamDrafter.Engines.Planning;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase R4 (D-114) : recherche guidée avec plan, notions en entrée de l'intuition.</summary>
public class RechercheAvecPlanTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Lazy<(SimKnowledge Kb, List<IReadOnlyList<DuelSlot>> Meta, string Dir)?> Data = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.31");
            if (!File.Exists(Path.Combine(p, "manifest.json")) || !File.Exists(SyntheticMeta.DefaultPath(p))) continue;
            var kb = SimKnowledge.Load(p);
            return (kb, SyntheticMeta.Load(SyntheticMeta.DefaultPath(p), kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList(), p);
        }
        return null;
    });

    [Fact]
    public void Le_conseiller_refuse_les_achats_sans_effet_et_corrige_la_note_des_tox()
    {
        if (Data.Value is not { } w) return;
        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 3);
        duel.Start();
        var advisor = new PlanAdvisor();
        var me = duel.Players[0];
        var holder = me.Board.First(c => c.IsAlive);
        var team = me.Board.Where(c => c.IsAlive).Select(c => CardSheet.Of(w.Kb, c)).ToList();
        var heart = w.Kb.AllTox.FirstOrDefault(t => t is { StatusType: "CoeurElement", ShopPool: not null, Element: { } el }
            && team.All(s => !s.LevelsUsed.Contains(el) && !s.LevelsUsed.Contains("*")));
        if (heart is null) return;
        Assert.True(advisor.Forbidden(duel, new DuelAction(ActionKind.Buy, Item: heart, Card: holder)));
        Assert.False(advisor.Forbidden(duel, new DuelAction(ActionKind.Skip)));
        // Un Cœur inutile porté fait baisser la note de fin de suite de ce camp : il ne vaut rien.
        var before = advisor.LeafBonus(duel, 0);
        holder.Toxes.Add(new ToxState(heart, false));
        Assert.True(advisor.LeafBonus(duel, 0) < before);
    }

    [Fact]
    public void Les_notions_changent_l_empreinte_et_se_lisent_dans_le_codage()
    {
        if (Data.Value is not { } w) return;
        var plain = new ActionEncoder(w.Kb);
        var notions = ActionNotions.Create(PlanNotions.Id, w.Kb);
        var withPlan = new ActionEncoder(w.Kb, null, notions);
        Assert.NotEqual(plain.Signature, withPlan.Signature);
        Assert.Equal(plain.Size + notions.Features.Count, withPlan.Size);
        Assert.Equal(withPlan.Signature, new ActionEncoder(w.Kb, null, notions).Signature);

        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 3);
        duel.Start();
        var options = duel.LegalActions();
        var context = withPlan.Begin(duel, duel.CurrentPlayer);
        var useless = withPlan.FeatureNames.ToList().IndexOf("notion.achat.inutile");
        foreach (var o in options)
        {
            var x = new float[withPlan.Size];
            withPlan.Encode(duel, duel.CurrentPlayer, o, x, context);
            Assert.Equal(plain.Encode(duel, duel.CurrentPlayer, o), x[..plain.Size]);   // les anciennes entrées ne changent pas
            if (o is { Kind: ActionKind.Buy, Item: { } t, Card: { } c })
            {
                var team = duel.Players[duel.CurrentPlayer].Board.Where(z => z.IsAlive).ToList();
                var sheets = team.Select(z => CardSheet.Of(w.Kb, z)).ToList();
                var fit = ToxProfiles.Fit(sheets, sheets[team.IndexOf(c)], t, _ => "");
                Assert.Equal(fit.Useful == false ? 1f : 0f, x[useless]);
            }
        }
    }

    /// <summary>L'intuition élargie aux notions part de l'intuition actuelle : avant tout apprentissage, elle donne les mêmes notes.</summary>
    [Fact]
    public void L_intuition_elargie_donne_d_abord_les_memes_notes()
    {
        if (Data.Value is not { } w) return;
        var file = Path.Combine(w.Dir, "meta", "politique.bin");
        if (!File.Exists(file)) return;
        var champion = PolicyNetwork.Load(file);
        var games = Evaluation.CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new HeuristicPlayer(s), "heuristique", 4, 78, threads: 4);
        var wide = PolicyTrainer.Train(w.Kb, games, new PolicyTrainerSettings
        {
            Epochs = 0, Start = champion, Notions = PlanNotions.Id, UseStudied = false, MaxThreads = 4, IsValidation = g => g.Index % 2 == 0,
        }).Policy;
        Assert.Equal(PlanNotions.Id, wide.EncodersFor(w.Kb).Action.Notions?.Name);
        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 5);
        duel.Start();
        for (var step = 0; step < 30 && duel.Phase == DuelPhase.Main; step++)
        {
            var options = duel.LegalActions();
            var a = champion.Scores(duel, options);
            var b = wide.Scores(duel, options);
            for (var i = 0; i < a.Length; i++) Assert.InRange(Math.Abs(a[i] - b[i]), 0, 1e-4);   // arrondis seulement (ordre des additions)
            if (options.Count == 0) duel.EndTurn(); else duel.Apply(options[champion.Best(duel, options) is var k && k < options.Count ? k : 0]);
        }
    }

    [Fact]
    public void Une_politique_avec_notions_s_apprend_s_enregistre_et_joue()
    {
        if (Data.Value is not { } w) return;
        var games = Evaluation.CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new HeuristicPlayer(s), "heuristique", 6, 77, threads: 4);
        var result = PolicyTrainer.Train(w.Kb, games, new PolicyTrainerSettings { Epochs = 1, Hidden = [16], Notions = PlanNotions.Id, UseStudied = false, MaxThreads = 4 });
        var file = Path.Combine(Path.GetTempPath(), $"r4-{Guid.NewGuid():N}.bin");
        try
        {
            result.Policy.Save(file);
            var back = PolicyNetwork.Load(file);
            var (_, act) = back.EncodersFor(w.Kb);
            Assert.Equal(PlanNotions.Id, act.Notions?.Name);
            var r = DuelRunner.Play(new Duel(w.Kb, w.Meta[0], w.Meta[1], 4), new PolicyPlayer(1, back), new PolicyPlayer(2, back));
            Assert.True(r.Finished);
            output.WriteLine($"{games.Count} parties apprises, duel fini en {r.Rounds} rounds.");
        }
        finally { File.Delete(file); }
    }
}
