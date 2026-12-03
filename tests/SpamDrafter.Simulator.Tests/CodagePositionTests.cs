using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Tests;

/// <summary>Phase 17, lot A : description d'une position en chiffres (<see cref="PositionEncoder"/>).</summary>
public class CodagePositionTests
{
    private static readonly Lazy<SimKnowledge?> Kb = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.30");
            if (File.Exists(Path.Combine(p, "manifest.json"))) return SimKnowledge.Load(p);
        }
        return null;
    });

    /// <summary>Positions variées : des duels joués par la politique rapide, arrêtés à des moments différents.</summary>
    private static IEnumerable<Duel> Positions(SimKnowledge kb, int games, ulong seed)
    {
        var rng = new Rng(seed);
        for (var g = 0; g < games; g++)
        {
            var duel = new Duel(kb, Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng), rng.NextULong());
            var players = new IDuelPlayer[] { new FastPlayer(rng.NextULong()), new FastPlayer(rng.NextULong()) };
            duel.Deciders[0] = players[0];
            duel.Deciders[1] = players[1];
            duel.Start();
            var steps = rng.Next(0, 60);
            for (var n = 0; n < steps && duel.Phase == DuelPhase.Main; n++)
            {
                var choice = players[duel.CurrentPlayer].Choose(duel, duel.LegalActions());
                if (choice is null) duel.EndTurn(); else duel.Apply(choice);
            }
            if (duel.Phase == DuelPhase.Main) yield return duel;
        }
    }

    [Fact]
    public void Taille_noms_et_empreinte_sont_coherents()
    {
        var kb = Kb.Value;
        if (kb is null) return;
        var enc = new PositionEncoder(kb);
        Assert.Equal(enc.Size, enc.FeatureNames.Count);
        Assert.Equal(enc.FeatureNames.Count, enc.FeatureNames.Distinct().Count());
        Assert.Equal(4 + 2 * enc.SideSize, enc.Size);
        Assert.NotEmpty(enc.Elements);
        // Même base → même empreinte (sinon un réseau appris ne pourrait jamais être relu).
        Assert.Equal(enc.Signature, new PositionEncoder(kb).Signature);
        Assert.Equal(16, enc.Signature.Length);
    }

    [Fact]
    public void Une_position_donne_toujours_les_memes_chiffres_finis()
    {
        var kb = Kb.Value;
        if (kb is null) return;
        var enc = new PositionEncoder(kb);
        var count = 0;
        foreach (var duel in Positions(kb, 60, 17_001))
        {
            for (var me = 0; me < 2; me++)
            {
                var a = enc.Encode(duel, me);
                Assert.All(a, v => Assert.True(float.IsFinite(v)));
                Assert.Equal(a, enc.Encode(duel, me));
                Assert.Equal(a, enc.Encode(duel.Clone(), me));
                // Un tableau déjà rempli est entièrement réécrit.
                var reused = Enumerable.Repeat(9f, enc.Size + 3).ToArray();
                enc.Encode(duel, me, reused);
                Assert.Equal(a, reused[..enc.Size]);
            }
            count++;
        }
        Assert.True(count > 20, $"Trop peu de positions ({count}).");
    }

    [Fact]
    public void Les_deux_camps_sont_decrits_de_la_meme_facon()
    {
        var kb = Kb.Value;
        if (kb is null) return;
        var enc = new PositionEncoder(kb);
        var checkedPositions = 0;
        foreach (var duel in Positions(kb, 60, 17_002))
        {
            // L'information cachée rend les deux points de vue différents : on ne compare que sans carte enfumée.
            if (duel.AllCards.Any(c => c.IsSmokeHidden)) continue;
            var p0 = enc.Encode(duel, 0);
            var p1 = enc.Encode(duel, 1);
            var s = enc.SideSize;
            Assert.Equal(p0.AsSpan(4, s).ToArray(), p1.AsSpan(4 + s, s).ToArray());
            Assert.Equal(p0.AsSpan(4 + s, s).ToArray(), p1.AsSpan(4, s).ToArray());
            Assert.Equal(p0[0], p1[0]);
            Assert.Equal(1, p0[2] + p1[2]);   // c'est le tour de l'un ou de l'autre
            Assert.Equal(1, p0[3] + p1[3]);   // l'un des deux a commencé
            checkedPositions++;
        }
        Assert.True(checkedPositions > 20, $"Trop peu de positions ({checkedPositions}).");
    }

    [Fact]
    public void Les_cartes_adverses_enfumees_ne_trahissent_pas_leur_emplacement()
    {
        var kb = Kb.Value;
        if (kb is null) return;
        var enc = new PositionEncoder(kb);
        var duel = Positions(kb, 20, 17_003).First(d => d.Players[1].Board.Count(c => c.IsAlive) >= 2);
        var hidden = duel.Players[1].Board.Where(c => c.IsAlive).Take(2).ToList();
        foreach (var c in hidden)
        {
            c.Remove(StatusKind.Taunt);
            c.AddStatus(StatusKind.Smoked, 1, 0);
        }
        Assert.All(hidden, c => Assert.True(c.IsSmokeHidden || c.IsCamouflaged));
        if (!hidden.All(c => c.IsSmokeHidden)) return;   // carte camouflée : cas à part, rien à vérifier ici

        var viewerBefore = enc.Encode(duel, 0);
        var ownerBefore = enc.Encode(duel, 1);
        (hidden[0].Slot, hidden[1].Slot) = (hidden[1].Slot, hidden[0].Slot);

        // L'adversaire ne voit aucune différence : il ne sait pas quelle carte enfumée est où.
        Assert.Equal(viewerBefore, enc.Encode(duel, 0));
        // Le propriétaire, lui, sait où sont ses cartes (deux cartes différentes : pas de doublon dans un deck, D-020).
        Assert.NotEqual(ownerBefore, enc.Encode(duel, 1));
    }

    [Fact]
    public void Les_chiffres_suivent_l_etat_des_cartes()
    {
        var kb = Kb.Value;
        if (kb is null) return;
        var enc = new PositionEncoder(kb);
        var duel = Positions(kb, 10, 17_004).First();
        var card = duel.Players[0].Board.First(c => c.IsAlive);
        int Index(string name) => enc.FeatureNames.ToList().IndexOf(name);
        var prefix = $"moi.x{card.Slot}.";

        var before = enc.Encode(duel, 0);
        Assert.Equal(1, before[Index(prefix + "vivante")]);
        Assert.Equal(card.Hp / 1000f, before[Index(prefix + "pv")]);
        Assert.Equal(1, before[Index(prefix + "element." + card.Element)]);

        card.AddStatus(StatusKind.Frozen, 1, 2);
        Assert.Equal(1, enc.Encode(duel, 0)[Index(prefix + "gel")]);

        card.Damage = card.HpMax;   // carte éliminée : son emplacement redevient vide
        var dead = enc.Encode(duel, 0);
        Assert.All(Enumerable.Range(0, enc.CardSize), k => Assert.Equal(0, dead[Index(prefix + "vivante") + k]));
    }
}
