using System.Text.Json.Serialization;

namespace SpamDrafter.Core.Account;

/// <summary>
/// Niveau de maîtrise d'une carte : 100 d'expérience par niveau, sans niveau maximum ; victoire ou égalité 25, défaite 10.
/// Calculé par le serveur à partir des parties lues ; l'application ne fait que montrer.
/// </summary>
public static class Mastery
{
    public const int XpPerLevel = 100, WinXp = 25, LossXp = 10;
    /// <summary>Niveau qui donne le titre de la carte.</summary>
    public const int TitleLevel = 15;
    /// <summary>Le contour de la carte évolue tous les 5 niveaux, jusqu'au contour Légende.</summary>
    public const int FrameStep = 5, Frames = 6;
    /// <summary>Poussière d'étoile donnée à chaque niveau.</summary>
    public const int DustPerLevel = 20;
    public const int ShowcaseSize = 3;

    public static int Level(long xp) => (int)Math.Max(0, xp / XpPerLevel);
    /// <summary>0 : aucun contour ; 1 bronze, 2 argent, 3 or, 4 cristal, 5 céleste, 6 légende.</summary>
    public static int Frame(int level) => Math.Clamp(level / FrameStep, 0, Frames);
}

public sealed record CardXp(
    [property: JsonPropertyName("carte")] string Card,
    [property: JsonPropertyName("xp")] long Xp,
    [property: JsonPropertyName("aRecolter")] int Pending = 0);

/// <summary>Ce qu'une récolte a rapporté, et le solde de poussière après elle.</summary>
public sealed record Harvest(
    [property: JsonPropertyName("montant")] int Amount,
    [property: JsonPropertyName("solde")] long Balance);

/// <summary>La maîtrise d'un compte et les trois cartes qu'il montre.</summary>
public sealed record MyMastery(
    [property: JsonPropertyName("cartes")] IReadOnlyList<CardXp> Cards,
    [property: JsonPropertyName("vitrine")] IReadOnlyList<string?> Showcase,
    [property: JsonPropertyName("poussiereObtenue")] long? Earned = null);
