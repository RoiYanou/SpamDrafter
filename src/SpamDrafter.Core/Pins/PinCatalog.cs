using System.Text.Encodings.Web;
using System.Text.Json;

namespace SpamDrafter.Core.Pins;

/// <summary>
/// Le détail d'une carte qu'on transforme en pin's : son nom et un rond dans l'illustration.
/// X, Y (centre) et R (rayon) sont des fractions de la LARGEUR de l'image, pour ne dépendre d'aucune résolution.
/// </summary>
public sealed record PinZone(string Name, double X, double Y, double R)
{
    public const double MinRadius = 0.05, MaxRadius = 0.5;

    /// <summary>Ramène le rond dans l'image. <paramref name="aspect"/> = hauteur ÷ largeur de l'illustration.</summary>
    public PinZone Clamped(double aspect)
    {
        var r = Math.Clamp(R, MinRadius, Math.Min(MaxRadius, aspect / 2));
        return this with { R = r, X = Math.Clamp(X, r, 1 - r), Y = Math.Clamp(Y, r, aspect - r) };
    }
}

/// <summary>
/// Les pin's de toutes les cartes : quatre emplacements par carte, les trois pin's ordinaires puis le pin's secret (vide = null). Le numéro de l'emplacement
/// identifie le pin's et ne doit pas changer une fois le pin's distribué aux joueurs.
/// Écrit par SpamDrafter Studio dans <c>knowledge/pins.json</c>, livré avec les données du jeu.
/// </summary>
public sealed class PinCatalog
{
    public const int PinsPerCard = 4;
    /// <summary>Le 4ᵉ emplacement : le pin's secret, débloqué quand les trois autres de la carte sont en cristal (D-134).</summary>
    public const int SecretSlot = 3;
    /// <summary>Le pin's secret n'a pas de nom à saisir : il porte celui de sa carte.</summary>
    public static string SecretName(string cardName)
    {
        foreach (var (article, lien) in new[] { ("Le ", "du "), ("La ", "de la "), ("Les ", "des "), ("L'", "de l'") })
            if (cardName.StartsWith(article, StringComparison.Ordinal)) return "Secret " + lien + cardName[article.Length..];
        var first = cardName.Split(' ', ',')[0];
        var link = SecretDu.Contains(first) ? "du " : SecretDeLa.Contains(first) ? "de la " : SecretDeLElision.Contains(first) ? "de l'"
            : SecretDes.Contains(first) ? "des " : first.Length > 0 && "AEIOUÉÈÎŒ".Contains(first[0]) || first == "Hibernatus" ? "d'" : "de ";
        return "Secret " + link + cardName;
    }
    // Premier mot des noms de cartes qui demandent un article ; les autres sont des noms propres (« de », « d' »).
    private static readonly HashSet<string> SecretDu = new(StringComparer.Ordinal)
    {
        "Cerf", "Chef", "Codex", "Commando", "Cornu", "Coursier", "Crabe", "Crapaud", "Croqueur", "Dragon",
        "Dragonnet", "Dragosaure", "Dévoreur", "Félin", "Gardien", "Gazpoison", "Glouton", "Guerrier", "Haut-bois", "Koala",
        "Lapin-Plume", "Luminaire", "Léviathan", "Manchot", "Maître", "Poulpe", "Protecteur", "Pyrocoq", "Roi", "Rongeur", "Régent",
        "Sage", "Sanglier", "Sbire", "Serpent", "Shinobi", "Souverain", "Spectre", "Veilleur", "Voyageur", "Wyrm", "Zombie",
    };
    private static readonly HashSet<string> SecretDeLa = new(StringComparer.Ordinal)
    {
        "Baleine", "Chenille", "Chimère", "Chouette", "Fleur", "Girafe", "Lame", "Loutre", "Lueur", "Maîtresse",
        "Mélodie", "Naissance", "Panthère", "Princesse", "Prisonnière", "Pyropoule", "Soigneuse", "Sorcière", "Souris", "Tisseuse",
        "Trésorière",
    };
    private static readonly HashSet<string> SecretDeLElision = new(StringComparer.Ordinal)
    {
        "Apprenti", "Apprentie", "Arbre", "Aristocrate", "Artisan", "Esprit", "Hippocampe", "Héraldesse", "Éclat", "Épine",
    };
    private static readonly HashSet<string> SecretDes = new(StringComparer.Ordinal) { "Lames", "Murmures", "Oisillons" };
    /// <summary>Nom du fichier, dans les données du jeu (jamais dans le programme).</summary>
    public const string FileName = "pins.json";

    private sealed record FileModel(int Version, SortedDictionary<string, PinZone?[]> Cards);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // accents lisibles
    };

    private readonly SortedDictionary<string, PinZone?[]> _cards = new(StringComparer.Ordinal);

    /// <summary>Identifiants des cartes qui ont au moins un pin's.</summary>
    public IEnumerable<string> CardIds => _cards.Keys;

    /// <summary>Toujours quatre emplacements (copie).</summary>
    public PinZone?[] Get(string cardId) => _cards.TryGetValue(cardId, out var z) ? (PinZone?[])z.Clone() : new PinZone?[PinsPerCard];

    public int Count(string cardId) => _cards.TryGetValue(cardId, out var z) ? z.Count(p => p is not null) : 0;

    public void Set(string cardId, int slot, PinZone? zone)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, PinsPerCard);
        var zones = Get(cardId);
        zones[slot] = zone;
        if (zones.All(p => p is null)) _cards.Remove(cardId); else _cards[cardId] = zones;
    }

    public static PinCatalog Parse(string json)
    {
        var catalog = new PinCatalog();
        var file = JsonSerializer.Deserialize<FileModel>(json, Json);
        foreach (var (id, zones) in file?.Cards ?? new())
            for (var i = 0; i < Math.Min(zones.Length, PinsPerCard); i++)
                if (zones[i] is { } z) catalog.Set(id, i, z with { Name = z.Name ?? "" });
        return catalog;
    }

    public string ToJson() => JsonSerializer.Serialize(new FileModel(1, _cards), Json) + "\n";

    /// <summary>Lit un fichier ; absent = catalogue vide. Un fichier illisible lève une erreur (pour ne pas l'écraser).</summary>
    public static PinCatalog Load(string path) => File.Exists(path) ? Parse(File.ReadAllText(path)) : new PinCatalog();

    /// <summary>Écrit d'abord à côté puis remplace : une coupure ne laisse pas un fichier à moitié écrit.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true);
    }
}
