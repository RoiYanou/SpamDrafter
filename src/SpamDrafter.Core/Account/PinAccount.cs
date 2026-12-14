using System.Text.Json.Serialization;

namespace SpamDrafter.Core.Account;

// Les pin's d'un joueur, tels que le serveur les garde.

public sealed record OwnedPin(
    [property: JsonPropertyName("carte")] string Card,
    [property: JsonPropertyName("slot")] int Slot,
    [property: JsonPropertyName("points")] int Points,
    [property: JsonPropertyName("nouveau")] int News);   // 0 : déjà vu ; 1 : nouveau ; 2 : monté d'un palier

public sealed record PinRef(
    [property: JsonPropertyName("carte")] string Card,
    [property: JsonPropertyName("slot")] int Slot);

public sealed record MyPins(
    [property: JsonPropertyName("poussiere")] long Dust,
    [property: JsonPropertyName("testeur")] bool Tester,
    [property: JsonPropertyName("pins")] IReadOnlyList<OwnedPin> Pins,
    [property: JsonPropertyName("vitrine")] IReadOnlyList<PinRef?> Showcase);

/// <summary>Une étoile d'un tirage : ce qui est tombé, et le total de ce pin's avant et après.</summary>
public sealed record DrawnPin(
    [property: JsonPropertyName("carte")] string Card,
    [property: JsonPropertyName("slot")] int Slot,
    [property: JsonPropertyName("rarete")] string Rarity,
    [property: JsonPropertyName("fakeOut")] bool FakeOut,
    [property: JsonPropertyName("avant")] int Before,
    [property: JsonPropertyName("apres")] int After);

public sealed record PinDraw(
    [property: JsonPropertyName("poussiere")] long Dust,
    [property: JsonPropertyName("tirages")] IReadOnlyList<DrawnPin> Pins);

public sealed record ShownPin(
    [property: JsonPropertyName("carte")] string Card,
    [property: JsonPropertyName("slot")] int Slot,
    [property: JsonPropertyName("points")] int Points);

/// <summary>Ce que les autres voient : le nombre de pin's par rareté (le plus haut palier de chacun) et la vitrine.</summary>
public sealed record PinSummary(
    [property: JsonPropertyName("bronze")] int Bronze,
    [property: JsonPropertyName("argent")] int Silver,
    [property: JsonPropertyName("or")] int Gold,
    [property: JsonPropertyName("cristal")] int Crystal,
    [property: JsonPropertyName("secret")] int Secret,
    [property: JsonPropertyName("vitrine")] IReadOnlyList<ShownPin?>? Showcase);
