namespace SpamDrafter.Core.Pins;

public enum PinRarity { Bronze, Silver, Gold }

/// <summary>Une étoile de la pluie : le pin's tiré (son rang dans la réserve), sa rareté, et s'il se fait d'abord passer pour de l'argent.</summary>
public sealed record PinPull(int Index, PinRarity Rarity, bool FakeOut);

/// <summary>
/// Le tirage de la « pluie d'étoiles » (D-134) : 5 pin's différents, 4 bronze puis 1 rare. Le rare est or dans 10 % des cas,
/// sinon argent ; un argent a encore 1 % de chances de virer à l'or sous les yeux du joueur (fake-out).
/// Un pin's arrivé au cristal violet ne ressort plus, même dans la même pluie : tout à la fin de la collection, un pin's peut
/// revenir tant qu'il n'est pas en cristal, et la pluie compte moins de 5 étoiles quand il n'y a plus rien à donner.
/// </summary>
public static class PinRain
{
    public const int Size = 5;
    public const double GoldChance = 0.10, FakeOutChance = 0.01;

    /// <param name="points">Points déjà acquis de chaque pin's de la réserve, tous sous le cristal (au moins un pin's).</param>
    /// <param name="random">Nombre au hasard entre 0 (compris) et 1 (exclu).</param>
    /// <returns>Cinq tirages au plus ; le rare est toujours le dernier.</returns>
    public static IReadOnlyList<PinPull> Open(IReadOnlyList<int> points, Func<double> random)
    {
        ArgumentOutOfRangeException.ThrowIfZero(points.Count);
        var held = points.ToArray();
        var round = new HashSet<int>();   // déjà tirés : pas de doublon tant qu'il reste d'autres pin's
        int? Pick()
        {
            var left = Enumerable.Range(0, held.Length).Where(i => held[i] < PinCollection.CrystalPoints).ToList();
            if (left.Count == 0) return null;
            var fresh = left.Where(i => !round.Contains(i)).ToList();
            if (fresh.Count == 0) { round.Clear(); fresh = left; }
            var pick = fresh[Math.Min((int)(random() * fresh.Count), fresh.Count - 1)];
            round.Add(pick);
            return pick;
        }

        // Le rare se tire en premier (il est montré en dernier) : il est ainsi toujours donné.
        var rare = Pick() ?? throw new ArgumentException("Tous les pin's sont déjà en cristal.", nameof(points));
        var gold = random() < GoldChance;
        var fakeOut = !gold && random() < FakeOutChance;
        var rarity = gold || fakeOut ? PinRarity.Gold : PinRarity.Silver;
        held[rare] = PinCollection.Add(held[rare], rarity);

        var pulls = new List<PinPull>(Size);
        while (pulls.Count < Size - 1 && Pick() is { } i)
        {
            pulls.Add(new PinPull(i, PinRarity.Bronze, false));
            held[i] = PinCollection.Add(held[i], PinRarity.Bronze);
        }
        pulls.Add(new PinPull(rare, rarity, fakeOut));
        return pulls;
    }
}
