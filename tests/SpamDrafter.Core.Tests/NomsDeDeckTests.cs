using SpamDrafter.Core.Decks;

namespace SpamDrafter.Core.Tests;

/// <summary>« Générer un nom » : tiré de ce que les cartes ont en commun, jamais un nom déjà pris.</summary>
public class NomsDeDeckTests
{
    private static IReadOnlyList<IReadOnlyList<NameTrait>> Cards(params string[] elements) =>
        elements.Select(e => (IReadOnlyList<NameTrait>)new[] { new NameTrait("element", e) }).ToList();

    [Fact]
    public void Chaque_clic_donne_un_nom_neuf_en_rapport_avec_le_point_commun()
    {
        var taken = new HashSet<string>();
        var random = new Random(1);
        var first = DeckNameGenerator.Next(Cards("fire", "fire", "fire", "fire"), taken.Contains, random)!;
        taken.Add(first);
        var second = DeckNameGenerator.Next(Cards("fire", "fire", "fire", "fire"), taken.Contains, random)!;
        Assert.NotEqual(first, second);
        var water = DeckNameGenerator.Next(Cards("water", "water", "water", "water"), _ => false, new Random(1))!;
        Assert.NotEqual(first, water);
    }

    [Fact]
    public void Sans_point_commun_un_nom_de_bande_disparate_est_propose() =>
        Assert.NotNull(DeckNameGenerator.Next(Cards("fire", "water", "earth", "light"), _ => false, new Random(1)));
}
