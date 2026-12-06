using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Tests;

/// <summary>
/// Lecture complète des Tox des cartes pour le Cuisinier (04/12/2026, remarques de l'utilisateur) : Tox de départ et Tox posés
/// par un talent, talents « sur soi » distingués des talents « d'équipe », besoin de protection d'une carte qui détruit.
/// </summary>
public class ToxDesCartesTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Lazy<SimKnowledge?> Data = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "knowledge", "1.32");
            if (File.Exists(Path.Combine(p, "manifest.json"))) return SimKnowledge.Load(p);
        }
        return null;
    });

    private static CardDef ByName(SimKnowledge kb, string sanitized) => kb.Cards.First(c => c.SanitizedName.StartsWith(sanitized, StringComparison.Ordinal));
    private static DuelSlot Slot(SimKnowledge kb, string sanitized, string? talent = null) => new(ByName(kb, sanitized).Id, talent);

    [Fact]
    public void Un_talent_sur_soi_ne_protege_pas_l_equipe()
    {
        if (Data.Value is not { } kb) return;
        var codex = CardSheet.Of(kb, ByName(kb, "codex_des_sorts").Id, "Blindage F/E");
        Assert.True(codex.SelfResistanceGiven > 0);                    // Blindage vise « Self »
        Assert.Equal(0, codex.TeamResistanceGiven);
        Assert.Equal(0, CookPriorities.TeamCare(codex));
        var neilla = CardSheet.Of(kb, ByName(kb, "neilla").Id, null);
        Assert.True(neilla.TeamResistanceGiven > 0);                   // résistance sur toutes les alliées
        Assert.True(neilla.AllyHealPerTurn > 0);
    }

    [Fact]
    public void Les_Tox_de_depart_comptent()
    {
        if (Data.Value is not { } kb) return;
        var neilla = CardSheet.Of(kb, ByName(kb, "neilla").Id, null);
        Assert.True(neilla.HealsAccelerate);                           // Temporalité : ses soins accélèrent l'alliée soignée
        Assert.True(neilla.AllyTempo > 0);
        var sbire = CardSheet.Of(kb, ByName(kb, "sbire_des_flammes").Id, null);
        Assert.Equal(12, sbire.TeamPowerBoost);                        // Berserk 12 : dégâts et soins de l'équipe
        var amber = CardSheet.Of(kb, ByName(kb, "amber").Id, "TInversement");
        Assert.True(amber.OwnTox.ContainsKey("Inversement"));          // posé par le talent au début de la partie
        Assert.True(amber.AllyHealPerTurn > 0);                        // ses dégâts peuvent soigner une alliée
        Assert.True(amber.Hits);                                       // et elle frappe encore si le Tox est retiré
    }

    [Fact]
    public void Tisseuse_a_besoin_de_protection_et_d_acceleration()
    {
        if (Data.Value is not { } kb) return;
        var needs = CookNeeds.Of(kb, ByName(kb, "tisseuse").Id, "SursautVital", null);
        Assert.Contains(needs, n => n.Kind == NeedKind.Protection);
        Assert.Contains(needs, n => n.Kind == NeedKind.Acceleration);
        // Neilla (soins + résistance + Temporalité) et Dragonnet des Lumières (recharge −1) lui donnent quelque chose.
        var deck = new List<DuelSlot> { Slot(kb, "tisseuse", "SursautVital"), Slot(kb, "neilla"), Slot(kb, "dragonnet_des_lumieres"), Slot(kb, "verdelune") };
        var parts = CookNeeds.LinkParts(kb, deck, [deck[1].CardId]);
        foreach (var p in parts) output.WriteLine($"{p.From} -> {p.To} {p.Kind} {p.Value:0.00}");
        Assert.Contains(parts, p => p.From == 1 && p.To == 0 && p.Kind == NeedKind.Protection);
        var tisseuseSel = CookNeeds.LinkParts(kb, deck, [deck[0].CardId]);
        Assert.Contains(tisseuseSel, p => p.To == 0 && p.Kind == NeedKind.Acceleration);
    }

    [Fact]
    public void Berserk_aide_les_cartes_qui_frappent()
    {
        if (Data.Value is not { } kb) return;
        var deck = new List<DuelSlot> { Slot(kb, "sbire_des_flammes"), Slot(kb, "verdelune"), Slot(kb, "neilla"), Slot(kb, "amber") };
        var parts = CookNeeds.LinkParts(kb, deck, [deck[0].CardId]);
        foreach (var p in parts) output.WriteLine($"{p.From} -> {p.To} {p.Kind} {p.Value:0.00}");
        Assert.Contains(parts, p => p.From == 0 && p.Kind == NeedKind.NiveauxDegats);
    }
}
