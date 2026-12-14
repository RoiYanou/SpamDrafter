namespace SpamDrafter.Core.Account;

/// <summary>Un chiffre clé du tableau de bord (couleur en hexadécimal).</summary>
public sealed record DashboardTile(string Label, string Value, string Hint, string Color)
{
    /// <summary>Émoji de la pastille (trophées).</summary>
    public string Icon { get; init; } = "";
    /// <summary>Image de la base affichée devant la valeur (icône de rang).</summary>
    public string? ImagePath { get; init; }
}

/// <summary>Le rang à montrer : son nom et son icône (chemin dans la base).</summary>
public sealed record RankShown(string Name, string? ImagePath);

/// <summary>Une ligne de graphique en barres : <paramref name="Fraction"/> entre 0 et 1.</summary>
public sealed record DashboardBar(string Label, string Detail, double Fraction, string Color)
{
    /// <summary>Identifiant de la carte, quand la ligne en est une (pour son illustration).</summary>
    public string? Key { get; init; }
}

/// <summary>Une partie récente dans la frise des résultats.</summary>
public sealed record DashboardDot(string Color, string Tip);

/// <summary>Tout ce que montre l'onglet « Statistiques » en graphiques, calculé à partir du profil lu dans le jeu et de l'historique gardé.</summary>
public sealed record StatsDashboard(
    double? WinRate, string WinRateText, string WinRateHint,
    IReadOnlyList<DashboardTile> Tiles,
    IReadOnlyList<DashboardDot> Recent, string RecentText,
    IReadOnlyList<DashboardBar> Modes,
    IReadOnlyList<DashboardBar> Cards,
    IReadOnlyList<DashboardBar> Opponents,
    IReadOnlyList<DashboardTile> Trophies,
    IReadOnlyList<DashboardBar> Tournaments)
{
    public const string Win = "#5BE37D", Loss = "#FF6B7A", Draw = "#B8B0D8", Gold = "#FFD84D", Pink = "#FF9AE0", Cyan = "#7DE3FF";

    /// <summary>Angle de l'anneau du taux de victoire (0 à 360 degrés).</summary>
    public double WinSweep => Math.Clamp((WinRate ?? 0) * 360, 0, 359.9);
    public bool HasRecent => Recent.Count > 0;
    public bool HasModes => Modes.Count > 0;
    public bool HasCards => Cards.Count > 0;
    public bool HasOpponents => Opponents.Count > 0;
    public bool HasTrophies => Trophies.Count > 0;
    public bool HasTournaments => Tournaments.Count > 0;
    /// <summary>Précision sous le palmarès quand des 2ᵉ ou 3ᵉ places manquent.</summary>
    public string TournamentNote { get; init; } = "";
    /// <summary>Chiffres de la catégorie « Cartes ».</summary>
    public IReadOnlyList<DashboardTile> CardTiles { get; init; } = [];
    /// <summary>Niveau du joueur, posé sur son avatar (vide : inconnu).</summary>
    public string Level { get; init; } = "";
    public bool HasLevel => Level.Length > 0;
    /// <summary>Rang, image du rang et classement en ligne, posés sur le bandeau.</summary>
    public string RankText { get; init; } = "";
    public string? RankImage { get; init; }
    public string RankingText { get; init; } = "";

    /// <summary>
    /// Construit le tableau de bord. <paramref name="matches"/> : historique gardé, du plus récent au plus ancien ;
    /// <paramref name="cardName"/> : nom d'une carte à partir de son identifiant.
    /// </summary>
    public static StatsDashboard Build(ProfileSummary s, IReadOnlyList<MatchRecord> matches, Func<string?, string> cardName, Func<long?, RankShown?>? rankOf = null)
    {
        long wins = s.Victories ?? 0, losses = s.Defeats ?? 0, total = wins + losses;
        double? rate = total > 0 ? (double)wins / total : null;
        var rateText = rate is { } r ? $"{Math.Round(r * 100):0} %" : "—";
        var hint = total > 0 ? $"{wins:N0} victoires, {losses:N0} défaites" : "pas encore de parties lues";

        // Chaque chiffre n'est montré qu'à un endroit : les parties, les cartes ; le niveau est posé sur l'avatar.
        var tiles = new List<DashboardTile>
        {
            new("Parties jouées", N(s.GamesPlayed ?? total), s.SeasonGames is { } sg ? $"{sg:N0} cette saison" : "", DashboardColors.Pink),
        };
        var cardTiles = new List<DashboardTile>
        {
            new("Cartes", N(s.CardCount), "dans ta collection", DashboardColors.Gold),
            new("Talents", N(s.Talents), "débloqués", DashboardColors.Pink),
        };

        // Frise des 30 dernières parties, de la plus ancienne (gauche) à la plus récente (droite).
        var recent = matches.Take(30).Reverse().Select(m => new DashboardDot(ColorOf(m.Result), $"{Label(m.Result)} contre {m.Opponent ?? "?"} · {m.Date.ToLocalTime():dd/MM HH:mm}")).ToList();
        var streak = 0;
        var kind = matches.Count > 0 ? matches[0].Result : null;
        foreach (var m in matches) { if (m.Result != kind) break; streak++; }
        var recentText = matches.Count == 0 ? "" : $"{Label(kind)} · série en cours : {streak}";
        var recentWins = matches.Take(30).Count(m => m.Result == "victoire");
        if (matches.Count > 0) recentText += $" · {recentWins} victoire{(recentWins > 1 ? "s" : "")} sur les {Math.Min(30, matches.Count)} dernières";

        var modes = matches.GroupBy(m => m.Mode ?? "?").Select(g =>
        {
            var w = g.Count(m => m.Result == "victoire");
            return new DashboardBar(ModeName(g.Key), $"{w} / {g.Count()} · {Math.Round(100.0 * w / g.Count()):0} %", (double)w / g.Count(), DashboardColors.Gold);
        }).OrderByDescending(b => b.Fraction).ToList();

        var cards = (s.MostPlayed ?? []).Where(c => c.Games is > 0).Take(10).Select(c =>
        {
            var g = c.Games ?? 0; var w = Math.Min(c.Wins ?? 0, g);
            return new DashboardBar(cardName(c.Card), $"{g:N0} parties · {Math.Round(100.0 * w / g):0} % de victoires", (double)w / g, DashboardColors.Pink) { Key = c.Card };
        }).ToList();

        var opponents = matches.Where(m => !string.IsNullOrEmpty(m.Opponent)).GroupBy(m => m.Opponent!).Where(g => g.Count() >= 2)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(5).Select(g =>
            {
                var w = g.Count(m => m.Result == "victoire");
                return new DashboardBar(g.Key, $"{w} victoire{(w > 1 ? "s" : "")} sur {g.Count()}", (double)w / g.Count(), DashboardColors.Cyan);
            }).ToList();

        // Tournois : le palmarès à droite du bandeau du profil, les derniers tournois en dessous.
        var trophies = new List<DashboardTile>();
        var tournaments = new List<DashboardBar>();
        var note = "";
        if (s.Tournaments is { } t && (t.Played ?? 0) > 0)
        {
            var (second, third, complete) = Places(t);
            trophies.Add(new("Joués", N(t.Played), "", Gold) { Icon = "🎮" });
            trophies.Add(new("Meilleure place", t.BestPlacement is > 0 ? t.BestPlacement + "ᵉ" : "—", "", Gold) { Icon = "⭐" });
            trophies.Add(new("3ᵉ place", N(third), "", Gold) { Icon = "🥉" });
            trophies.Add(new("2ᵉ place", N(second), "", Gold) { Icon = "🥈" });
            trophies.Add(new("1ʳᵉ place", N(t.Won), "", Gold) { Icon = "🥇" });
            if (!complete) note = "2ᵉ et 3ᵉ places : comptées sur les seuls tournois lus par SpamDrafter.";
            foreach (var e in (t.Recent ?? []).Take(10))
            {
                var place = e.Placement ?? 0; var players = Math.Max(e.Players ?? 0, 1);
                tournaments.Add(new(TournamentName(e), $"{N(e.Placement)}ᵉ sur {N(e.Players)}", place > 0 ? 1.0 - (double)(place - 1) / players : 0, Gold));
            }
        }

        var myRank = rankOf?.Invoke(s.Stars);
        return new(rate, rateText, hint, tiles, recent, recentText, modes, cards, opponents, trophies, tournaments) { TournamentNote = note, CardTiles = cardTiles, Level = s.Level is > 0 ? s.Level.Value.ToString() : "",
            RankText = myRank is not null ? $"{myRank.Name} ({N(s.Stars)} ★)" : $"{N(s.Stars)} ★",
            RankImage = myRank?.ImagePath,
            RankingText = s.Rank is > 0 ? "Classement #" + s.Rank : "Non classé",
        };
    }

    /// <summary>Le nom d'un tournoi suivi de sa date : « Tournoi · 12/12/2026 ».</summary>
    public static string TournamentName(TournamentEntry e) => (e.Title ?? "Tournoi")
        + (DateTimeOffset.TryParse(e.Date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? $" · {d.ToLocalTime():dd/MM/yyyy}" : "");

    /// <summary>
    /// Le jeu donne les victoires et les podiums, pas le détail des 2ᵉ et 3ᵉ places : on les compte sur les tournois lus.
    /// « complet » : les podiums du jeu sont tous retrouvés.
    /// </summary>
    public static (long Second, long Third, bool Complete) Places(Tournaments t)
    {
        long second = (t.Recent ?? []).Count(e => e.Placement == 2), third = (t.Recent ?? []).Count(e => e.Placement == 3);
        return (second, third, second + third >= (t.Podiums ?? 0) - (t.Won ?? 0));
    }

    private static string N(long? v) => v is { } x ? x.ToString("N0") : "—";
    private static string Label(string? r) => r switch { "victoire" => "Victoire", "nul" => "Nul", _ => "Défaite" };
    private static string ColorOf(string? r) => r switch { "victoire" => Win, "nul" => Draw, _ => Loss };
    private static string ModeName(string m) => m switch { "Ranked" => "Classée", "Tournament" => "Tournoi", "Normal" => "Normale", "Friend" => "Amicale", _ => m };
}

internal static class DashboardColors
{
    public const string Gold = StatsDashboard.Gold, Pink = StatsDashboard.Pink, Cyan = StatsDashboard.Cyan;
}
