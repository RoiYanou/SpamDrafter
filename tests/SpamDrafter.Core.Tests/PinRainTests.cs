using SpamDrafter.Core.Pins;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class PinRainTests
{
    private static Func<double> Sequence(params double[] values)
    {
        var q = new Queue<double>(values);
        return () => q.Dequeue();
    }

    [Theory]
    [InlineData(0.05, 0.5, PinRarity.Gold, false)]      // or d'emblée
    [InlineData(0.50, 0.5, PinRarity.Silver, false)]    // argent
    [InlineData(0.50, 0.005, PinRarity.Gold, true)]     // argent qui vire à l'or
    public void Le_dernier_est_le_rare(double goldRoll, double fakeRoll, PinRarity rarity, bool fakeOut)
    {
        // ordre des nombres au hasard : le rare, « or ? », « fake-out ? » (seulement si pas or), puis les 4 bronze
        double[] rolls = goldRoll < PinRain.GoldChance ? [0, goldRoll, 0, 0, 0, 0] : [0, goldRoll, fakeRoll, 0, 0, 0, 0];
        var pulls = PinRain.Open(new int[453], Sequence(rolls));
        Assert.Equal(5, pulls.Count);
        Assert.All(pulls.Take(4), p => Assert.Equal(PinRarity.Bronze, p.Rarity));
        Assert.Equal((rarity, fakeOut), (pulls[4].Rarity, pulls[4].FakeOut));
        Assert.Equal([1, 2, 3, 4, 0], pulls.Select(p => p.Index));   // le rare est tiré en premier, montré en dernier
    }

    [Fact]
    public void Jamais_deux_fois_le_meme_pin_et_les_chances_sont_respectees()
    {
        var rng = new Random(7);
        int gold = 0, fake = 0; const int n = 200_000;
        for (var i = 0; i < n; i++)
        {
            var pulls = PinRain.Open(new int[6], rng.NextDouble);
            Assert.Equal(5, pulls.Select(p => p.Index).Distinct().Count());
            Assert.All(pulls, p => Assert.InRange(p.Index, 0, 5));
            if (pulls[4].FakeOut) fake++; else if (pulls[4].Rarity == PinRarity.Gold) gold++;
        }
        Assert.InRange(gold / (double)n, 0.095, 0.105);
        Assert.InRange(fake / (double)(n - gold), 0.008, 0.012);
    }

    [Fact]
    public void Un_pin_arrive_au_cristal_ne_ressort_plus_meme_dans_la_meme_pluie()
    {
        var rng = new Random(11);
        for (var n = 0; n < 50_000; n++)
        {
            var points = Enumerable.Range(0, rng.Next(1, 7)).Select(_ => rng.Next(0, PinCollection.CrystalPoints)).ToArray();
            var pulls = PinRain.Open(points, rng.NextDouble);
            Assert.InRange(pulls.Count, 1, PinRain.Size);
            Assert.NotEqual(PinRarity.Bronze, pulls[^1].Rarity);
            var held = points.ToArray();
            foreach (var pull in pulls)
            {
                Assert.True(held[pull.Index] < PinCollection.CrystalPoints);
                held[pull.Index] = PinCollection.Add(held[pull.Index], pull.Rarity);
            }
            // moins de 5 étoiles seulement quand tout est devenu cristal
            if (pulls.Count < PinRain.Size) Assert.All(held, p => Assert.Equal(PinCollection.CrystalPoints, p));
        }
    }

    [Fact]
    public void Au_dernier_pin_presque_en_cristal_la_pluie_ne_donne_qu_une_etoile()
    {
        var pull = Assert.Single(PinRain.Open([7], new Random(1).NextDouble));
        Assert.Equal(0, pull.Index);
    }
}
