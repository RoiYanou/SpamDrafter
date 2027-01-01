namespace SpamDrafter.Core.Knowledge;

/// <summary>Carte jouable (extrait de cards.json).</summary>
public sealed record Card(
    string Id,
    int Order,
    string SanitizedName,
    string NameKey,
    string Element,
    string Rarity,
    int Hp,
    int GoldIncome,
    IReadOnlyDictionary<string, int> Resistances,
    IReadOnlyList<string> Abilities,
    IReadOnlyList<string> Talents,
    string? Image,
    string? Thumbnail,
    IReadOnlyList<string>? InnatePassives = null,
    string? Artist = null,
    IReadOnlyList<CardSkin>? Skins = null);

/// <summary>
/// Skin alternatif d'une carte (illustration alternative du jeu) : son identifiant (« cardstyle-alternativeart_… »), ses images
/// (chemins relatifs dans la base), son artiste et s'il est animé. Absent des bases plus anciennes : la carte n'a alors que son illustration de base.
/// </summary>
public sealed record CardSkin(string Id, string? Image, string? Thumbnail, string? Artist = null, bool Animated = false);

/// <summary>Talent (extrait de talents.json). L'identifiant est le nom interne du jeu.</summary>
/// <summary><c>GameId</c> : identifiant du talent dans l'historique des parties du jeu (absent des bases plus anciennes).</summary>
public sealed record Talent(string Id, bool Reachable, string Element, string? GameId = null);

/// <summary>
/// Élément ou rareté. <c>Icon</c> : icône du jeu (chemin relatif dans la base) ; <c>Color</c> / <c>TextColor</c> (raretés) : les couleurs
/// du jeu en « #RRGGBB ». Absents des bases plus anciennes : l'application fonctionne sans.
/// </summary>
public sealed record Ordered(string Id, int Order, string NameKey, string? Icon = null, string? Color = null, string? TextColor = null);

/// <summary>Un Tox (passif) : ceux qu'une carte possède de base (<c>Card.InnatePassives</c>) et ceux de la boutique.</summary>
public sealed record ToxEntry(string Uuid, string AssetName, string Title, string StatusType, double Value, string? Element, string? Rarity, string? Image,
    int Cost = 0, string? ShopPool = null, int InnateOnCards = 0)
{
    /// <summary>Vendu en boutique : le jeu le range dans une liste de la boutique (🃏 <c>shopPool</c>) ; sinon le prix n'a pas de sens.</summary>
    public bool InShop => ShopPool is not null && Cost > 0;
}

/// <summary>
/// Un filtre de la collection du jeu (effectfilters.json). <c>Group</c> : « effect » ou « passive ». <c>Cards</c> : cartes retenues
/// d'office ; <c>Talents</c> : pour les effets, carte → talents qui la font retenir quand le joueur les a.
/// </summary>
public sealed record EffectFilter(string Id, string Group, string NameKey, string? Icon,
    IReadOnlyList<string> Cards, IReadOnlyDictionary<string, IReadOnlyList<string>> Talents);

/// <summary>Un artiste du jeu (artists.json) : nom et lien public (réseau social, site).</summary>
public sealed record ArtistEntry(string Id, string Name, string? Link);

/// <summary>Précision, critiques et recharge d'une capacité de carte (🃏 données du jeu).</summary>
public sealed record AbilityStats(double ChanceOfMiss, bool CanCrit, double CritChance, double CritRatio, int Cooldown, string? Element = null)
{
    /// <summary>Précision en % : 100 − chance de rater.</summary>
    public double Precision => 100 - ChanceOfMiss;
}

/// <summary>Illustration d'une capacité sur une carte : ses éléments (1 à 6), ou le logo de critique et/ou de précision.</summary>
public sealed record AbilityVisual(IReadOnlyList<string> Elements, bool Crit, bool Precision);

/// <summary>
/// <c>PatchNoteUrl</c> : adresse de la note de mise à jour officielle de cette version de SPAM (absente des anciennes données).
/// </summary>
public sealed record Manifest(string GameVersion, string FormatVersion, string? PatchNoteUrl = null)
{
    /// <summary>L'adresse de la note de mise à jour, seulement si c'est une adresse https ; sinon null.</summary>
    public string? SafePatchNoteUrl =>
        Uri.TryCreate(PatchNoteUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host) ? u.AbsoluteUri : null;
}
