namespace SpamDrafter.Core.Pins;

public enum PinLevel { None, Bronze, Silver, Gold, Crystal }

/// <summary>
/// Les règles de la collection (D-134). Chaque exemplaire vaut des « points » : bronze 1, argent 2, or 4. Deux pin's d'un
/// palier font un pin's du palier suivant, donc le palier possédé se lit sur le total : 1 bronze, 2 argent, 4 or, 8 cristal
/// violet (le maximum : ce pin's ne tombe plus). Ce fichier est aussi compilé dans le serveur, qui fait les tirages.
/// </summary>
public static class PinCollection
{
    public const int CrystalPoints = 8, DrawCost = 100, ShowcaseSize = 3;
    /// <summary>L'ouverture groupée : dix pluies d'un coup, au prix de dix pluies.</summary>
    public const int BigDraw = 10;

    public static int Points(PinRarity rarity) => rarity switch { PinRarity.Bronze => 1, PinRarity.Silver => 2, _ => 4 };

    public static int Add(int points, PinRarity rarity) => Math.Min(CrystalPoints, points + Points(rarity));

    public static PinLevel Level(int points) => points switch
    {
        >= CrystalPoints => PinLevel.Crystal,
        >= 4 => PinLevel.Gold,
        >= 2 => PinLevel.Silver,
        >= 1 => PinLevel.Bronze,
        _ => PinLevel.None,
    };

    /// <summary>Points d'un exemplaire de ce palier.</summary>
    public static int Base(PinLevel level) => level == PinLevel.None ? 0 : 1 << ((int)level - 1);

    /// <summary>
    /// Il faut deux pin's du palier pour passer au suivant : le premier est acquis, ceci dit quelle part du second est déjà là
    /// (de 0 à moins de 1). Exemple : un argent et un bronze = un argent, plus la moitié du deuxième.
    /// </summary>
    public static double SecondShare(int points)
    {
        var level = Level(points);
        return level is PinLevel.None or PinLevel.Crystal ? 0 : (points - Base(level)) / (double)Base(level);
    }
}
