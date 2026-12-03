using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Phase R1 (D-111) : fautes de bon sens (contrôles généraux, parties rejouées).</summary>
public class BonSensTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Données 1.31 (version de référence, D-100) et decks de sa méta ; null si absentes.</summary>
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
    public void Une_carte_qui_ne_fait_que_soigner_ne_frappe_pas()
    {
        if (Data.Value is not { } w) return;
        var duel = new Duel(w.Kb, w.Meta[0], w.Meta[1], 1);
        duel.Start();
        var cards = duel.Players.SelectMany(p => p.Board).ToList();
        foreach (var c in cards)
        {
            // Frapper = au moins une capacité ou un talent (enchaînements compris) qui inflige des dégâts.
            var direct = c.Abilities.Any(a => CommonSense.Damages(w.Kb, a.Def));
            if (direct) Assert.True(CommonSense.Hits(w.Kb, c));
        }
        Assert.Contains(cards, c => CommonSense.Hits(w.Kb, c));
        // Les dégâts calculés avec un élément font dépendre la carte du niveau de cet élément (ou de tous : « * »).
        Assert.Contains(cards, c => CommonSense.ElementsUsed(w.Kb, c).Count > 0);
    }

    /// <summary>
    /// 🔒 Preuve par le simulateur : à chaque Cœur d'élément jugé inutile, donner au joueur 30 niveaux de cet élément ne change
    /// rien à la suite de la partie (mêmes joueurs au hasard, même graine).
    /// </summary>
    [Fact]
    public void Un_niveau_d_element_juge_inutile_ne_change_rien_a_la_partie()
    {
        if (Data.Value is not { } w) return;
        var games = CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new HeuristicPlayer(s), "heuristique", 24, 500, threads: 4);
        int checkedHearts = 0, changedAbilities = 0;
        foreach (var g in games)
            PolicyJournal.Replay(w.Kb, g, (duel, options, chosen) =>
            {
                if (checkedHearts >= 25) return;
                var faults = CommonSense.Check(duel, options, chosen);
                if (faults.FirstOrDefault(f => f.Kind == FaultKind.UselessHeart) is null) return;
                var a = options[chosen];
                var element = a.Item!.Element ?? a.Card!.Element;
                var me = duel.CurrentPlayer;
                var plain = duel.Clone();
                var boosted = duel.Clone();
                boosted.Players[me].ElementLevels[element] = boosted.Players[me].Level(element) + 30;
                var abilitiesBefore = Abilities(plain);
                var r1 = DuelRunner.Play(plain, new RandomPlayer(9), new RandomPlayer(10));
                var r2 = DuelRunner.Play(boosted, new RandomPlayer(9), new RandomPlayer(10));
                checkedHearts++;
                // Une carte qui gagne une capacité en cours de partie (Tox de découverte…) peut se mettre à utiliser l'élément.
                if (NewAbilities(plain, abilitiesBefore) || NewAbilities(boosted, abilitiesBefore)) { changedAbilities++; return; }
                Assert.Equal(r1.Winner, r2.Winner);
                Assert.Equal(r1.Rounds, r2.Rounds);
                Assert.Equal(Hps(plain), Hps(boosted));
            });
        output.WriteLine($"{checkedHearts} Cœurs inutiles vérifiés, dont {changedAbilities} écartés (capacités changées en cours de partie).");
        Assert.True(checkedHearts >= 5);
        Assert.True(checkedHearts - changedAbilities >= 3);
    }

    private static Dictionary<string, HashSet<string>> Abilities(Duel d) =>
        d.Players.SelectMany(p => p.Board).ToDictionary(c => c.Uid, c => c.Abilities.Select(a => a.Def.Id).Concat(c.Talents.Select(t => t.Def.Id)).ToHashSet());

    /// <summary>Une carte encore en jeu a-t-elle une capacité qu'elle n'avait pas (ou est-elle nouvelle) ?</summary>
    private static bool NewAbilities(Duel d, Dictionary<string, HashSet<string>> before) =>
        Abilities(d).Any(kv => !before.TryGetValue(kv.Key, out var old) || !kv.Value.IsSubsetOf(old));
    private static string Hps(Duel d) => string.Join("|", d.Players.SelectMany(p => p.Board).Select(c => $"{c.Hp}/{c.HpMax}"));

    [Fact]
    public void L_audit_compte_chaque_decision_une_fois()
    {
        if (Data.Value is not { } w) return;
        var games = CommonSenseAudit.SelfPlay(w.Kb, w.Meta, s => new HeuristicPlayer(s), "heuristique", 8, 77, threads: 4);
        var tally = CommonSenseAudit.Audit(w.Kb, games, (_, _) => "H", threads: 2)["H"];
        Assert.Equal(8, tally.Games);                                       // contre lui-même : une fois par partie
        Assert.Equal(games.Sum(g => g.Decisions.Count(d => d != PolicyJournal.ForcedEnd)), tally.Decisions);
        Assert.True(tally.Casts + tally.EndTurns + tally.Buys <= tally.Decisions);   // le reste : relances, bannissements, « passer »
        Assert.True(tally.Buys > 0);
        Assert.True(tally.Hearts <= tally.Buys);
        Assert.True(tally.Faults[FaultKind.UselessHeart] <= tally.Hearts);
        // Une seule place comptée : les décisions de l'autre place sont ignorées.
        var half = CommonSenseAudit.Audit(w.Kb, games, (_, seat) => seat == 0 ? "J1" : null, threads: 2)["J1"];
        Assert.True(half.Decisions < tally.Decisions && half.Decisions > 0);
        var table = CommonSenseAudit.Table([tally]);
        output.WriteLine(table);
        Assert.Contains("| H | 8 |", table);
    }
}
