using System.Text.Json;

namespace SpamDrafter.Engines.Meta;

/// <summary>
/// Un deck de vrais joueurs (<c>meta/joueurs.json</c>) comparé à sa force en simulation (étape 1b du plan P-034).
/// </summary>
/// <param name="Index">Place du deck dans <c>joueurs.json</c> (0 = premier).</param>
/// <param name="Real">Taux de victoire réel.</param>
/// <param name="Simulated">Score moyen en simulation contre les autres decks des joueurs.</param>
/// <param name="MatchupsWon">Part des face-à-face gagnés en simulation (≥ 50 %).</param>
/// <param name="BadlyPlayed">Deck que le Grand Joueur joue sans doute mal : bon en vrai, mais il gagne moins de 30 % de ses
/// face-à-face en simulation (même critère que les « decks suspects »).</param>
public sealed record PlayerDeckGap(int Index, double Real, double Simulated, double MatchupsWon, bool BadlyPlayed);

/// <summary>Fichier des écarts simulé / réel : <c>meta/joueurs-simule.json</c> (écrit par la commande <c>--simule-contre-reel … --sortie</c>).</summary>
/// <param name="Player">Joueur qui a tenu les deux camps en simulation.</param>
public sealed record PlayerDeckGapFile(string GameVersion, string Player, int Pairs, DateTime Date, double Spearman, IReadOnlyList<PlayerDeckGap> Decks)
{
    /// <summary>🟡 Moins de 30 % de face-à-face gagnés en simulation : deck suspect.</summary>
    public const double SuspectShare = 0.3;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string DefaultPath(string knowledgeDir) => Path.Combine(knowledgeDir, "meta", "joueurs-simule.json");

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Le fichier, ou null s'il n'existe pas ou est illisible.</summary>
    public static PlayerDeckGapFile? TryLoad(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<PlayerDeckGapFile>(File.ReadAllText(path), Json); }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }
}
