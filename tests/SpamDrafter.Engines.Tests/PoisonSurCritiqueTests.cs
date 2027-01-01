using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;

namespace SpamDrafter.Engines.Tests;

/// <summary>SPAM 1.34 : un poison posé seulement sur critique est compté selon la chance de critique, pas à chaque attaque.</summary>
public class PoisonSurCritiqueTests
{
    [Fact]
    public void Le_poison_sur_critique_compte_selon_la_chance_de_critique()
    {
        string? dir = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && dir is null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "knowledge", "1.34", "manifest.json"))) dir = Path.Combine(d.FullName, "knowledge", "1.34");
        if (dir is null) return;
        var kb = SimKnowledge.Load(dir);
        var onCrit = kb.Cards.Where(c => c.Abilities.Any(a => kb.Ability(a).PoisonOnlyOnCrit)).ToList();
        Assert.NotEmpty(onCrit);
        foreach (var c in onCrit)
        {
            var ability = c.Abilities.Select(kb.Ability).First(a => a.PoisonOnlyOnCrit);
            var sheet = CardSheet.Of(kb, c.Id, null);
            var always = ability.Passives.Select(kb.Tox).Sum(t => t!.Value) / 100 * CardSheet.TypicalHp;
            Assert.True(sheet.EffectOnCrit);                                  // le Cuisinier lui cherche du critique
            Assert.InRange(sheet.PoisonPerTurn, always * 0.1, always * 0.5);  // ni ignoré, ni compté à chaque attaque
        }
    }
}
