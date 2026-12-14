using SpamDrafter.Core.Pins;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class PinCollectionTests
{
    [Theory]
    [InlineData(0, PinLevel.None, 0)]
    [InlineData(1, PinLevel.Bronze, 0)]
    [InlineData(2, PinLevel.Silver, 0)]
    [InlineData(3, PinLevel.Silver, 0.5)]   // 3 exemplaires bronze : un argent compté, et la moitié du second
    [InlineData(4, PinLevel.Gold, 0)]
    [InlineData(7, PinLevel.Gold, 0.75)]
    [InlineData(8, PinLevel.Crystal, 0)]
    public void Palier_et_progression(int points, PinLevel level, double share)
    {
        Assert.Equal(level, PinCollection.Level(points));
        Assert.Equal(share, PinCollection.SecondShare(points));
    }

    [Fact]
    public void Deux_d_un_palier_font_le_suivant_et_le_cristal_est_le_maximum()
    {
        Assert.Equal(PinLevel.Silver, PinCollection.Level(PinCollection.Add(1, PinRarity.Bronze)));
        Assert.Equal(PinLevel.Gold, PinCollection.Level(PinCollection.Add(2, PinRarity.Silver)));
        Assert.Equal(PinLevel.Crystal, PinCollection.Level(PinCollection.Add(4, PinRarity.Gold)));
        Assert.Equal(8, PinCollection.Add(7, PinRarity.Gold));
    }

    [Fact]
    public void Sous_cinq_pins_restants_la_pluie_en_donne_quand_meme_cinq()
    {
        var rng = new Random(3);
        var pulls = PinRain.Open(new int[2], rng.NextDouble);
        Assert.Equal(5, pulls.Count);
        Assert.NotEqual(pulls[^1].Index, pulls[0].Index);   // on ne revient sur un pin's qu'après avoir donné l'autre
    }
}
