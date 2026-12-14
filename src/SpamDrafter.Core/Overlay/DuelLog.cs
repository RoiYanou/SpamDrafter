using System.Text.Json;
using System.Text.RegularExpressions;

namespace SpamDrafter.Core.Overlay;

/// <summary>Un duel vu dans le journal du jeu. En entraînement ou sans la ligne de l'adversaire, <see cref="Opponent"/> est vide.</summary>
public sealed record DuelInfo(string Mode, string? MatchId, string? Opponent, long? Stars, long? Rank);

public enum DuelChange { None, Started, GameOver, Ended }

/// <summary>Où en est le duel : écran de chargement, plateau, ou résumé de la partie (jusqu'au retour au menu).</summary>
public enum DuelPhase { None, Loading, Board, Summary }

/// <summary>
/// Lit, ligne après ligne, le journal du jeu (<c>Player.log</c>) pour savoir si un duel est en cours. Début : « ConnectToGame » ;
/// fin : « OnGameEnd » ou « OnGameEndTraining » (secours : « [Network] Disconnect »). Le pseudo, les étoiles et le rang de l'adversaire
/// viennent de « OnMatchStarted » (« OnMatchFriendStarted » en amical), qui précède le début. Le ticket de connexion de cette ligne n'est jamais gardé.
/// </summary>
public sealed partial class DuelLog
{
    [GeneratedRegex(@"ConnectToGame\((?<id>[^)]*)\)\s+mode=(?<mode>\w+)")]
    private static partial Regex Connect();

    [GeneratedRegex(@"\[GameClient\]</color>\s+OnGameEnd(Training)?\b|\[GameClient\]\s+OnGameEnd(Training)?\b")]
    private static partial Regex End();

    [GeneratedRegex(@"\[GameClient\](</color>)?\s+OnGameStart\b")]
    private static partial Regex Start();

    // « OnMatchStarted » (duel trouvé), « OnMatchFriendStarted » (duel amical)…
    [GeneratedRegex(@"\bOnMatch[A-Za-z]*Started\b")]
    private static partial Regex Found();

    private DuelInfo? _pending;

    /// <summary>Chargement dès « ConnectToGame », plateau dès « OnGameStart », résumé dès « OnGameEnd », fin à « [Network] Disconnect ».</summary>
    public DuelPhase Phase { get; private set; }

    /// <summary>Le duel en cours ; null hors duel.</summary>
    public DuelInfo? Current { get; private set; }

    public DuelChange Feed(string line)
    {
        if (Found().IsMatch(line)) { _pending = Opponent(line); return DuelChange.None; }
        if (Connect().Match(line) is { Success: true } m)
        {
            var id = m.Groups["id"].Value;
            var pending = _pending is { } p && p.MatchId == id ? p : null;
            _pending = null;
            Phase = DuelPhase.Loading;
            Current = new DuelInfo(m.Groups["mode"].Value, id, pending?.Opponent, pending?.Stars, pending?.Rank);
            return DuelChange.Started;
        }
        if (Phase == DuelPhase.Loading && Start().IsMatch(line)) { Phase = DuelPhase.Board; return DuelChange.None; }
        if (Phase is DuelPhase.Loading or DuelPhase.Board && End().IsMatch(line)) { Phase = DuelPhase.Summary; return DuelChange.GameOver; }
        if (Current is not null && line.Contains("[Network]", StringComparison.Ordinal) && line.Contains("Disconnect", StringComparison.Ordinal))
        {
            Current = null;
            Phase = DuelPhase.None;
            return DuelChange.Ended;
        }
        return DuelChange.None;
    }

    private static DuelInfo? Opponent(string line)
    {
        var from = line.IndexOf(" : [", StringComparison.Ordinal);
        if (from < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(line[(from + 3)..]);
            var e = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 ? doc.RootElement[0] : doc.RootElement;
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("matchId", out var id) || id.GetString() is not { } matchId) return null;
            string? name = null; long? stars = null, rank = null;
            if (e.TryGetProperty("opponent", out var o) && o.ValueKind == JsonValueKind.Object)
            {
                name = o.TryGetProperty("username", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                stars = o.TryGetProperty("stars", out var s) && s.TryGetInt64(out var sv) ? sv : null;
                rank = o.TryGetProperty("rank", out var r) && r.TryGetInt64(out var rv) ? rv : null;
            }
            return new DuelInfo("", matchId, name, stars, rank);
        }
        catch (JsonException) { return null; }
    }
}
