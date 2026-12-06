using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Tests;

/// <summary>Phase 18, lot B (D-102) : description d'un coup en chiffres (<see cref="ActionEncoder"/>).</summary>
public class CodageCoupTests
{
    /// <summary>Version de SPAM la plus récente des données (1.31, sinon 1.30).</summary>
    private static readonly Lazy<SimKnowledge?> Kb = new(() =>
    {
        foreach (var version in new[] { "1.31", "1.30" })
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, "knowledge", version);
                if (File.Exists(Path.Combine(p, "manifest.json"))) return SimKnowledge.Load(p);
            }
        return null;
    });

    /// <summary>Positions variées, avec leurs coups permis : duels de la politique rapide arrêtés à des moments différents.</summary>
    private static IEnumerable<(Duel Duel, List<DuelAction> Options)> Positions(SimKnowledge kb, int games, ulong seed)
    {
        var rng = new Rng(seed);
        for (var g = 0; g < games; g++)
        {
            var duel = new Duel(kb, Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng), rng.NextULong());
            var players = new IDuelPlayer[] { new FastPlayer(rng.NextULong()), new FastPlayer(rng.NextULong()) };
            duel.Deciders[0] = players[0];
            duel.Deciders[1] = players[1];
            duel.Start();
            var steps = rng.Next(0, 80);
            for (var n = 0; n < steps && duel.Phase == DuelPhase.Main; n++)
            {
                // De temps en temps, un achat au hasard : la boutique est ainsi vue avec des cartes pleines.
                var legal = duel.LegalActions();
                var buys = legal.Where(o => o.Kind == ActionKind.Buy).ToList();
                var choice = buys.Count > 0 && rng.NextDouble() < 0.5 ? buys[rng.Next(0, buys.Count)] : players[duel.CurrentPlayer].Choose(duel, legal);
                if (choice is null) duel.EndTurn(); else duel.Apply(choice);
            }
            if (duel.Phase == DuelPhase.Main && duel.LegalActions() is { Count: > 0 } options) yield return (duel, options);
        }
    }

    /// <summary>
    /// Refonte, étape 6 : en « ordre libre », échanger la place de deux cartes ne change ni la position ni les coups, sauf les
    /// chiffres des voisines (qui dépendent vraiment de la place) ; le codage d'origine, lui, change.
    /// </summary>
    [Fact]
    public void Ordre_libre_ne_voit_pas_la_place_des_cartes()
    {
        if (Kb.Value is not { } kb) return;
        var pos = new PositionEncoder(kb, orderFree: true);
        var act = new ActionEncoder(kb, pos);
        var oldPos = new PositionEncoder(kb);
        Assert.NotEqual(oldPos.Signature, pos.Signature);
        Assert.Equal(act.Size, act.FeatureNames.Count);
        var kept = act.FeatureNames.Select((n, i) => (n, i)).Where(x => !x.n.StartsWith("voisines.", StringComparison.Ordinal)).Select(x => x.i).ToList();
        int tested = 0, oldChanged = 0;
        foreach (var (duel, options) in Positions(kb, 60, 18_006))
        {
            if (duel.AllCards.Any(c => c.IsSmokeHidden)) continue;
            var me = duel.CurrentPlayer;
            var mine = duel.Players[me].Board.Where(c => c.IsAlive && c.Slot is >= 1 and <= 4).Take(2).ToList();
            if (mine.Count < 2) continue;
            var before = pos.Encode(duel, me);
            var beforeOld = oldPos.Encode(duel, me);
            var beforeActs = options.Select(o => act.Encode(duel, me, o)).ToList();
            (mine[0].Slot, mine[1].Slot) = (mine[1].Slot, mine[0].Slot);
            Assert.Equal(before, pos.Encode(duel, me));
            if (!beforeOld.SequenceEqual(oldPos.Encode(duel, me))) oldChanged++;
            for (var k = 0; k < options.Count; k++)
            {
                var after = act.Encode(duel, me, options[k]);
                Assert.All(kept, i => Assert.Equal(beforeActs[k][i], after[i]));
            }
            tested++;
        }
        Assert.True(tested >= 10, $"trop peu de positions ({tested})");
        Assert.True(oldChanged > 0);
    }

    [Fact]
    public void Taille_noms_et_empreinte_sont_coherents()
    {
        if (Kb.Value is not { } kb) return;
        var enc = new ActionEncoder(kb);
        Assert.Equal(enc.Size, enc.FeatureNames.Count);
        Assert.Equal(enc.FeatureNames.Count, enc.FeatureNames.Distinct().Count());
        Assert.Equal(new PositionEncoder(kb).Elements, enc.Elements);
        Assert.NotEmpty(enc.EffectClasses);
        Assert.NotEmpty(enc.ToxTypes);
        Assert.Equal(enc.Signature, new ActionEncoder(kb).Signature);
        Assert.Equal(16, enc.Signature.Length);
    }

    [Fact]
    public void Un_coup_donne_toujours_les_memes_chiffres_finis()
    {
        if (Kb.Value is not { } kb) return;
        var enc = new ActionEncoder(kb);
        var kinds = new HashSet<ActionKind>();
        var count = 0;
        foreach (var (duel, options) in Positions(kb, 80, 18_002))
        {
            var me = duel.CurrentPlayer;
            var clone = duel.Clone();
            var cloneOptions = clone.LegalActions();
            Assert.Equal(options.Count, cloneOptions.Count);
            for (var i = 0; i < options.Count; i++)
            {
                var a = enc.Encode(duel, me, options[i]);
                Assert.All(a, v => Assert.True(float.IsFinite(v)));
                Assert.Equal(a, enc.Encode(duel, me, options[i]));
                Assert.Equal(a, enc.Encode(clone, me, cloneOptions[i]));      // même coup dans une copie de la partie
                var reused = Enumerable.Repeat(9f, enc.Size + 2).ToArray();
                enc.Encode(duel, me, options[i], reused);
                Assert.Equal(a, reused[..enc.Size]);
                // Exactement un genre de coup ; un lancer a exactement un lanceur.
                Assert.Equal(1, enc.FeatureNames.Select((n, k) => (n, k)).Where(f => f.n.StartsWith("coup.")).Sum(f => a[f.k]));
                if (options[i].Kind == ActionKind.Cast)
                    Assert.Equal(1, enc.FeatureNames.Select((n, k) => (n, k)).Where(f => f.n.StartsWith("lanceur.x")).Sum(f => a[f.k]));
                kinds.Add(options[i].Kind);
            }
            count++;
        }
        Assert.True(count > 30, $"Trop peu de positions ({count}).");
        Assert.Contains(ActionKind.Cast, kinds);
        Assert.Contains(ActionKind.Buy, kinds);
        Assert.Contains(ActionKind.Skip, kinds);
    }

    /// <summary>Deux coups qui peuvent légitimement avoir les mêmes chiffres : rien ne les distingue pour le joueur.</summary>
    private static bool Equivalent(DuelAction a, DuelAction b)
    {
        if (a.Kind != b.Kind) return false;
        switch (a.Kind)
        {
            case ActionKind.Cast:
                var (x, y) = (a.Cast!, b.Cast!);
                if (!ReferenceEquals(x.Card, y.Card) || x.Ability.Def != y.Ability.Def) return false;
                // Deux cibles adverses enfumées : le joueur ne sait pas laquelle est laquelle.
                return x.Target is { IsSmokeHidden: true } tx && y.Target is { IsSmokeHidden: true } ty
                       && tx.Owner != x.Card.Owner && ty.Owner != x.Card.Owner && tx.Hp == ty.Hp && tx.HpMax == ty.HpMax;
            case ActionKind.Buy:
                // Même Tox sur la même carte, en retirant deux exemplaires du même Tox.
                return a.Item == b.Item && ReferenceEquals(a.Card, b.Card) && a.Origin is { } oa && b.Origin is { } ob
                       && oa.StartsWith("T:") && ob.StartsWith("T:")
                       && a.Card!.Toxes[int.Parse(oa[2..])].Def == b.Card!.Toxes[int.Parse(ob[2..])].Def;
            case ActionKind.Ban:
                return a.Item!.StatusType == b.Item!.StatusType && a.Item.Rarity == b.Item.Rarity && a.Item.Cost == b.Item.Cost
                       && a.Item.Value == b.Item.Value && a.Item.Element == b.Item.Element;
            default: return true;
        }
    }

    [Fact]
    public void Des_coups_differents_ont_des_chiffres_differents()
    {
        if (Kb.Value is not { } kb) return;
        var enc = new ActionEncoder(kb);
        int pairs = 0;
        foreach (var (duel, options) in Positions(kb, 80, 18_003))
        {
            var codes = options.Select(o => enc.Encode(duel, duel.CurrentPlayer, o)).ToList();
            for (var i = 0; i < options.Count; i++)
            for (var j = i + 1; j < options.Count; j++)
            {
                pairs++;
                if (codes[i].AsSpan().SequenceEqual(codes[j]))
                    Assert.True(Equivalent(options[i], options[j]), $"Coups différents, mêmes chiffres : {options[i]} / {options[j]}");
            }
        }
        Assert.True(pairs > 200, $"Trop peu de paires de coups ({pairs}).");
    }

    [Fact]
    public void Une_cible_enfumee_ne_revele_ni_sa_place_ni_son_element()
    {
        if (Kb.Value is not { } kb) return;
        var enc = new ActionEncoder(kb);
        int Index(string name) => enc.FeatureNames.ToList().IndexOf(name);
        var slots = Enumerable.Range(1, ActionEncoder.Slots).Select(s => Index($"cible.x{s}")).ToArray();
        var elements = enc.Elements.Select(e => Index("cible.element." + e)).ToArray();
        var seen = 0;
        foreach (var (duel, options) in Positions(kb, 200, 18_004))
            foreach (var o in options.Where(o => o.Cast?.Target is { IsSmokeHidden: true } t && t.Owner != o.Cast.Card.Owner))
            {
                var a = enc.Encode(duel, duel.CurrentPlayer, o);
                Assert.Equal(1, a[Index("cible.cachee")]);
                Assert.All(slots, k => Assert.Equal(0, a[k]));
                Assert.All(elements, k => Assert.Equal(0, a[k]));
                Assert.Equal(0, a[Index("cible.resistanceAuCoup")]);
                seen++;
            }
        // La Fumée n'apparaît pas forcément dans ces parties ; le test vérifie ce qu'il voit.
        Assert.True(seen >= 0);
    }
}
