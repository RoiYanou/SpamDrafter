namespace SpamDrafter.Core.Account;

/// <summary>Un cosmétique du profil : sa catégorie, son identifiant et son nom.</summary>
public sealed record Cosmetic(string Category, string Id, string Name, string Description, string Unlock)
{
    public string Code => Category + ":" + Id;
}

/// <summary>Ce que le joueur a choisi de montrer (null : le cosmétique par défaut).</summary>
public sealed record Look(string? Titre = null, string? Contour = null, string? Banniere = null, string? Vitrine = null);

/// <summary>Les cosmétiques possédés et choisis d'un compte.</summary>
public sealed record MyCosmetics(IReadOnlyList<string> Owned, Look Chosen);

/// <summary>
/// La liste des cosmétiques, partagée avec le serveur (ce fichier y est aussi compilé) : c'est lui qui vérifie qu'on ne
/// choisit que ce qu'on possède.
/// </summary>
public static class Cosmetics
{
    public const string Title = "titre", Frame = "contour", Banner = "banniere", Showcase = "vitrine";

    public const string DiscordId = "discord";

    private static readonly IReadOnlyList<Cosmetic> Fixed =
    [
        new(Title, "precurseur", "Le Précurseur", "Le titre des pionniers.", "offert aux premiers joueurs de SpamDrafter 2.0."),
        new(Frame, "classique", "Contour classique", "Liseré doré sur fond violet, assorti à la pastille de ton niveau.", "offert à tous les comptes."),
        new(Title, "challenger", "L'impossible à challenger", "Aucun challenge ne t'a résisté.", "réussir les succès de tous les challenges."),
        new(Frame, DiscordId, "Contour multicolore", "Un liseré arc-en-ciel autour de ton image de profil (et le contour de carte « Multicolore » dans Paramètres).", "rejoindre le Discord de SpamDrafter (onglet « Contact »)."),
        new(Banner, "elementaire", "Bannière élémentaire", "Les six éléments réunis derrière tes informations.", "obtenir les succès des 6 thèmes élémentaires."),
        new(Banner, "classique", "Bannière classique", "Un ciel de nuit bordé d'or derrière tes informations.", "offert à tous les comptes."),
        new(Showcase, "sobre", "Vitrine sobre", "Une niche de verre sombre où chaque pin's repose sur un halo.", "offert à tous les comptes."),
    ];

    /// <summary>Tous les cosmétiques, titres des cartes compris (après <see cref="UseCardTitles"/>).</summary>
    public static IReadOnlyList<Cosmetic> All { get; private set; } = Fixed;

    /// <summary>Ajoute les titres des cartes, lus dans les données du jeu (<c>titres.json</c>) ; rien si le fichier manque.</summary>
    public static void UseCardTitles(string? json) => All = [.. Fixed, .. CardTitles(json)];

    private const string CardPrefix = "carte-";
    /// <summary>Identifiant du titre donné par la maîtrise 15 d'une carte.</summary>
    public static string CardTitleId(string cardId) => CardPrefix + cardId;
    public static bool IsCardTitle(Cosmetic c) => c.Category == Title && c.Id.StartsWith(CardPrefix, StringComparison.Ordinal);

    private sealed record CardTitle(string Id, string Carte, string Titre);

    private static IEnumerable<Cosmetic> CardTitles(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var titles = System.Text.Json.JsonSerializer.Deserialize<List<CardTitle>>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        return titles.Select(t => new Cosmetic(Title, CardTitleId(t.Id), t.Titre, $"Le titre des maîtres de {t.Carte}.",
            $"atteindre le niveau de maîtrise {Mastery.TitleLevel} avec {t.Carte}.")).ToList();
    }

    /// <summary>Offerts à tout compte aujourd'hui ; le titre ne le sera plus une fois la période des premiers joueurs passée.</summary>
    public static readonly IReadOnlyList<string> Granted = [Title + ":precurseur", Frame + ":classique", Banner + ":classique", Showcase + ":sobre"];

    public static string Default(string category) => category == Title ? "precurseur" : category == Showcase ? "sobre" : "classique";

    public static string Chosen(Look? look, string category) => (category switch
    {
        Title => look?.Titre, Frame => look?.Contour, Banner => look?.Banniere, _ => look?.Vitrine,
    }) ?? Default(category);

    public static Cosmetic? Find(string category, string id) => All.FirstOrDefault(c => c.Category == category && c.Id == id);

    public static string TitleName(Look? look) => Find(Title, Chosen(look, Title))?.Name ?? "";
}
