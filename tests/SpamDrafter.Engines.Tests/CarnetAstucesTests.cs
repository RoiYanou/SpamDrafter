using SpamDrafter.Engines.Meta;
using SpamDrafter.Engines.Planning;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Tests;

/// <summary>Étape 6 B (D-118) : carnet d'astuces de l'utilisateur, réécrites en schémas généraux lus dans les données.</summary>
public class CarnetAstucesTests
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
    public void J1_le_porteur_du_Vengeur_attaque_puis_l_alliee_qui_sert_le_moins_est_sacrifiee()
    {
        if (Data.Value is not { } w) return;
        var kb = w.Kb;
        // Une carte dont une capacité détruit la carte visée (lue dans les données), avec trois cartes d'un deck de la méta.
        var eater = kb.Cards.FirstOrDefault(c => c.Abilities.Where(kb.HasAbility).Any(a => TipSchemas.DestroysTarget(kb, kb.Ability(a))));
        var vengeur = kb.AllTox.FirstOrDefault(t => t.StatusType == "Vengeur");
        if (eater is null || vengeur is null) return;
        var deck = new List<DuelSlot> { new(eater.Id) };
        deck.AddRange(w.Meta[0].Where(s => s.CardId != eater.Id).Take(3));
        var duel = new Duel(kb, deck, w.Meta[1], 5);
        duel.Start();
        if (duel.CurrentPlayer != 0) duel.EndTurn();
        var me = duel.Players[0];
        var avenger = me.Board.Where(c => c.IsAlive && c.Def.Id != eater.Id)
            .OrderByDescending(c => c.Abilities.Count(a => TipSchemas.Damages(kb, a.Def))).First();
        avenger.Toxes.Add(new ToxState(vengeur, false));
        foreach (var c in me.Board) foreach (var a in c.Abilities) a.CurrentCooldown = 0;

        // Ses attaques sont prêtes : le carnet propose d'attaquer d'abord avec elle.
        var first = TipSchemas.Detect(duel, duel.LegalActions()).FirstOrDefault(h => h.Id == "J1");
        Assert.NotNull(first);
        Assert.Same(avenger, first!.Action!.Cast!.Card);

        // Ses attaques sont en recharge : le carnet propose de sacrifier une alliée, jamais le porteur du Vengeur.
        foreach (var a in avenger.Abilities.Where(a => TipSchemas.Damages(kb, a.Def))) a.CurrentCooldown = 3;
        var then = TipSchemas.Detect(duel, duel.LegalActions()).FirstOrDefault(h => h.Id == "J1");
        Assert.NotNull(then);
        Assert.True(TipSchemas.DestroysTarget(kb, then!.Action!.Cast!.Ability.Def));
        Assert.Equal(0, then.Action.Cast.Target!.Owner);
        Assert.NotSame(avenger, then.Action.Cast.Target);
    }

    [Fact]
    public void J4_un_bonus_pur_n_est_jamais_donne_a_une_carte_adverse()
    {
        if (Data.Value is not { } w) return;
        var kb = w.Kb;
        var giver = kb.Cards.FirstOrDefault(c => c.Abilities.Where(kb.HasAbility).Any(a => TipSchemas.PureTargetBonus(kb, kb.Ability(a))));
        if (giver is null) return;
        var deck = new List<DuelSlot> { new(giver.Id) };
        deck.AddRange(w.Meta[0].Where(s => s.CardId != giver.Id).Take(3));
        var duel = new Duel(kb, deck, w.Meta[1], 7);
        duel.Start();
        var card = duel.Players[0].Board.First(c => c.Def.Id == giver.Id);
        var ability = card.Abilities.First(a => TipSchemas.PureTargetBonus(kb, a.Def));
        var ally = duel.Players[0].Board.First(c => c.IsAlive && !ReferenceEquals(c, card));
        var enemy = duel.Players[1].Board.First(c => c.IsAlive);
        Assert.True(TipSchemas.Forbidden(duel, DuelAction.Of(new CastOption(card, ability, enemy))));
        Assert.False(TipSchemas.Forbidden(duel, DuelAction.Of(new CastOption(card, ability, ally))));
    }
}
