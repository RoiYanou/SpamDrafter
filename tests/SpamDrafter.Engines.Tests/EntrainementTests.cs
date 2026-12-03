using SpamDrafter.Engines.Meta;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Tests;

/// <summary>D-117 : choix des match-ups d'entraînement contre le Grand Joueur.</summary>
public class EntrainementTests
{
    private static MetaDeck Deck(int i, double real) => new([new DuelSlot("c" + i)], real, "d" + i);

    [Fact]
    public void Chaque_deck_mal_joue_donne_une_seance_ou_il_pilote_et_une_ou_vous_pilotez()
    {
        // 5 decks ; le n° 0 est mal joué (bon en vrai, s'effondre en simulation), surtout contre le n° 3.
        var decks = Enumerable.Range(0, 5).Select(i => Deck(i, i == 4 ? 0.4 : 0.55)).ToList();
        var m = new double[5][];
        for (var a = 0; a < 5; a++) { m[a] = new double[5]; for (var b = 0; b < 5; b++) m[a][b] = 0.5; }
        m[0][1] = 0.3; m[1][0] = 0.7; m[0][2] = 0.2; m[2][0] = 0.8; m[0][3] = 0.05; m[3][0] = 0.95; m[0][4] = 0.1; m[4][0] = 0.9;
        var gaps = new[] { new PlayerDeckGap(0, 0.55, 0.16, 0.0, true) }.Concat(Enumerable.Range(1, 4).Select(i => new PlayerDeckGap(i, 0.55, 0.55, 0.5, false))).ToList();
        var plan = TrainingPlanner.Choose(decks, gaps, m, controls: 2);
        var he = Assert.Single(plan, x => x.Kind == TrainingKind.HePilots);
        Assert.Equal(0, he.AiIndex);
        Assert.Equal(3, he.HumanIndex);                                  // le bon deck contre lequel il s'effondre le plus (le n° 4 est faible en vrai)
        var you = Assert.Single(plan, x => x.Kind == TrainingKind.YouPilot);
        Assert.Equal(0, you.HumanIndex);
        Assert.NotEqual(0, you.AiIndex);
        Assert.Equal(2, plan.Count(x => x.Kind == TrainingKind.Control));
        Assert.Equal(Enumerable.Range(1, plan.Count), plan.Select(x => x.Id));   // numérotées dans l'ordre
        Assert.All(plan.Where(x => x.Kind == TrainingKind.Control), c => Assert.DoesNotContain(0, new[] { c.HumanIndex, c.AiIndex }));
    }

    [Fact]
    public void Le_programme_s_enregistre_et_se_relit()
    {
        var path = Path.Combine(Path.GetTempPath(), $"seances-{Guid.NewGuid():N}.json");
        try
        {
            var plan = new TrainingPlanFile("1.31", DateTime.Now, "idee", 16, "idee:guide-plan", 4,
                [new TrainingMatch(1, TrainingKind.YouPilot, 2, 5, [new DuelSlot("a", "t")], [new DuelSlot("b")], 0.2, 0.25, "pourquoi")]);
            plan.Save(path);
            var back = TrainingPlanFile.TryLoad(path)!;
            Assert.Equal(TrainingKind.YouPilot, back.Matches[0].Kind);
            Assert.Equal("t", back.Matches[0].HumanDeck[0].TalentId);
            Assert.Equal(0.25, back.Matches[0].BestHumanWin);
        }
        finally { File.Delete(path); }
    }
}
