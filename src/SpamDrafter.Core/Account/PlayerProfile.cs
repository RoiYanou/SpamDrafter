using System.Text.Json.Serialization;

namespace SpamDrafter.Core.Account;

// Statistiques et historique d'un joueur, tels que le serveur les garde (chiffres donnés par le jeu).

public sealed record PlayedCard(
    [property: JsonPropertyName("carte")] string? Card,
    [property: JsonPropertyName("parties")] long? Games,
    [property: JsonPropertyName("victoires")] long? Wins);

public sealed record TournamentEntry(
    [property: JsonPropertyName("titre")] string? Title,
    [property: JsonPropertyName("date")] string? Date,
    [property: JsonPropertyName("joueurs")] long? Players,
    [property: JsonPropertyName("place")] long? Placement);

public sealed record Tournaments(
    [property: JsonPropertyName("joues")] long? Played,
    [property: JsonPropertyName("gagnes")] long? Won,
    [property: JsonPropertyName("podiums")] long? Podiums,
    [property: JsonPropertyName("meilleurePlace")] long? BestPlacement,
    [property: JsonPropertyName("trophees")] long? Trophies,
    [property: JsonPropertyName("derniers")] IReadOnlyList<TournamentEntry>? Recent);

public sealed record ProfileSummary(
    [property: JsonPropertyName("pseudo")] string? Name,
    [property: JsonPropertyName("etoiles")] long? Stars,
    [property: JsonPropertyName("classement")] long? Rank,
    [property: JsonPropertyName("niveau")] long? Level,
    [property: JsonPropertyName("victoires")] long? Victories,
    [property: JsonPropertyName("defaites")] long? Defeats,
    [property: JsonPropertyName("cartes")] long? CardCount,
    [property: JsonPropertyName("partiesJouees")] long? GamesPlayed,
    [property: JsonPropertyName("partiesSaison")] long? SeasonGames,
    [property: JsonPropertyName("talentsDebloques")] long? Talents,
    [property: JsonPropertyName("cartesJouees")] IReadOnlyList<PlayedCard>? MostPlayed,
    [property: JsonPropertyName("tournois")] Tournaments? Tournaments,
    [property: JsonPropertyName("avatar")] string? Avatar = null);

public sealed record MatchCard(
    [property: JsonPropertyName("carte")] string? Card,
    [property: JsonPropertyName("talent")] string? Talent);

public sealed record MatchRecord(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("date")] DateTimeOffset Date,
    [property: JsonPropertyName("mode")] string? Mode,
    [property: JsonPropertyName("resultat")] string? Result,
    [property: JsonPropertyName("adversaire")] string? Opponent,
    [property: JsonPropertyName("cartes")] IReadOnlyList<MatchCard>? Cards,
    [property: JsonPropertyName("cartesAdverses")] IReadOnlyList<MatchCard>? OpponentCards);

public sealed record MyProfile(
    [property: JsonPropertyName("visible")] bool Visible,
    [property: JsonPropertyName("resume")] ProfileSummary? Summary,
    [property: JsonPropertyName("luLe")] DateTimeOffset? ReadAt,
    [property: JsonPropertyName("parties")] int Matches);

public sealed record PublicProfile(
    [property: JsonPropertyName("resume")] ProfileSummary? Summary,
    [property: JsonPropertyName("luLe")] DateTimeOffset? ReadAt,
    [property: JsonPropertyName("parties")] IReadOnlyList<MatchRecord>? Matches,
    [property: JsonPropertyName("succes")] IReadOnlyList<Achievement>? Achievements = null,
    [property: JsonPropertyName("pins")] PinSummary? Pins = null,
    [property: JsonPropertyName("apparence")] Look? Look = null,
    [property: JsonPropertyName("maitrise")] IReadOnlyList<CardXp>? Mastery = null,
    [property: JsonPropertyName("prive")] bool Private = false,
    [property: JsonPropertyName("cartes")] IReadOnlyList<CardXp>? Cards = null,
    [property: JsonPropertyName("pinsPoints")] long? PinPoints = null,
    [property: JsonPropertyName("poussiere")] long? Earned = null);

/// <summary>Pendant un duel : l'adversaire a-t-il un compte SpamDrafter ?</summary>
public sealed record DuelOpponent([property: JsonPropertyName("inscrit")] bool Registered);

public sealed record AchievementTier(
    [property: JsonPropertyName("palier")] long Tier,
    [property: JsonPropertyName("le")] DateTimeOffset Date);

/// <summary>Un succès, calculé par le serveur : ses paliers, la valeur actuelle, les paliers obtenus et la poussière de chaque palier.</summary>
/// <summary>Succès secrets du catalogue du serveur : ceux pas encore réussis sont montrés masqués.</summary>
public static class SecretAchievements
{
    public const int Count = 5;
}

public sealed record Achievement(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("famille")] string Family,
    [property: JsonPropertyName("titre")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("cible")] string? Target,
    [property: JsonPropertyName("paliers")] IReadOnlyList<long> Tiers,
    [property: JsonPropertyName("valeur")] long? Value,
    [property: JsonPropertyName("obtenus")] IReadOnlyList<AchievementTier>? Obtained,
    [property: JsonPropertyName("recompense")] int Reward = 0,
    [property: JsonPropertyName("bonus")] string? Bonus = null,
    [property: JsonPropertyName("etiquettes")] IReadOnlyList<string>? Labels = null,
    [property: JsonPropertyName("aRecolter")] int Pending = 0);

public sealed record FoundPlayer(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("pseudo")] string Name,
    [property: JsonPropertyName("prive")] bool Private = false);
