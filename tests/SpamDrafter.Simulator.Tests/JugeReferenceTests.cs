using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Simulator.Tests;

/// <summary>Lot G1 : mesure des pertes sans « malédiction du gagnant » (une moitié choisit, l'autre mesure).</summary>
public class JugeReferenceTests
{
    [Fact]
    public void Le_meilleur_choix_vient_d_une_moitie_et_la_perte_de_l_autre()
    {
        var d = new ReferenceDecision(0, 0, [0, 1, 2], [0.5, 0.5, 0.5], [0.5, 0.5, 0.5], Search: 1, Policy: 2,
            HalfA: [0.70, 0.55, 0.40], HalfB: [0.60, 0.62, 0.30]);
        Assert.Equal(0, d.Best);                                  // désigné par la 1re moitié
        Assert.Equal(0.15, d.Clearness, 6);
        Assert.Equal(-0.02, d.Regret(1), 6);                      // mesurée sur l'autre moitié : peut être négative
        Assert.Equal(0.30, d.Regret(2), 6);
        var text = JudgeReference.Summary([d]);
        Assert.Contains("1 décisions mesurées", text);
        Assert.Contains("1 à écart net", text);
    }
}
