using System.Text.Json;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Meta;

/// <summary>Sorte de séance : qui pilote le deck que le Grand Joueur joue mal.</summary>
public enum TrainingKind
{
    /// <summary>Le Grand Joueur pilote un deck qu'il joue mal : vous regardez ses erreurs.</summary>
    HePilots,
    /// <summary>Vous pilotez un deck qu'il sous-estime : vous lui montrez comment ce deck gagne.</summary>
    YouPilot,
    /// <summary>Match-up équilibré entre deux decks qu'il joue bien : sert de point de comparaison.</summary>
    Control,
}

/// <summary>Un match-up proposé à l'utilisateur contre le Grand Joueur.</summary>
/// <param name="Id">Numéro de la séance (1 = la plus utile).</param>
/// <param name="HumanIndex">Deck de l'utilisateur : place dans <c>joueurs.json</c>.</param>
/// <param name="AiIndex">Deck du Grand Joueur : place dans <c>joueurs.json</c>.</param>
/// <param name="FastHumanWin">Part des duels gagnés par le deck de l'utilisateur quand le joueur rapide tient les deux camps.</param>
/// <param name="BestHumanWin">Même mesure avec le meilleur Grand Joueur (moins de duels), ou null.</param>
/// <param name="Why">Pourquoi ce match-up, en une phrase.</param>
public sealed record TrainingMatch(int Id, TrainingKind Kind, int HumanIndex, int AiIndex, IReadOnlyList<DuelSlot> HumanDeck,
    IReadOnlyList<DuelSlot> AiDeck, double FastHumanWin, double? BestHumanWin, string Why);

/// <summary>Le programme d'entraînement : <c>studio/entrainement/&lt;version&gt;/seances.json</c>.</summary>
public sealed record TrainingPlanFile(string GameVersion, DateTime Date, string FastPlayer, int FastPairs, string? BestPlayer, int BestPairs,
    IReadOnlyList<TrainingMatch> Matches)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static string PathFor(string root, string gameVersion) => Path.Combine(root, "studio", "entrainement", gameVersion, "seances.json");

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    public static TrainingPlanFile? TryLoad(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<TrainingPlanFile>(File.ReadAllText(path), Json); }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }
}

/// <summary>
/// Choix des match-ups d'entraînement (D-117). Pour chaque deck de vrais joueurs que le Grand Joueur joue mal (bon en vrai,
/// moins de 30 % de face-à-face gagnés en simulation), deux séances :
/// <list type="bullet">
/// <item><b>Il le pilote</b> contre le bon deck face auquel il s'effondre le plus en simulation : ses erreurs s'y voient le mieux.</item>
/// <item><b>Vous le pilotez</b> contre le deck qui l'écrase le plus en simulation : si vous gagnez quand même, c'est sa façon de
/// jouer (des deux côtés) qui est en cause, pas le deck.</item>
/// </list>
/// Plus quelques match-ups équilibrés entre decks bien joués, pour comparer. L'ordre : les plus grands écarts réel / simulé d'abord.
/// Rien n'est écrit pour une carte (D-108) : tout vient des duels simulés et des données des vrais joueurs.
/// </summary>
public static class TrainingPlanner
{
    /// <param name="matrix">matrix[a][b] = part des duels gagnés par le deck a contre le deck b (même joueur des deux côtés).</param>
    public static List<TrainingMatch> Choose(IReadOnlyList<MetaDeck> decks, IReadOnlyList<PlayerDeckGap> gaps, double[][] matrix, int controls = 3)
    {
        var n = decks.Count;
        var good = Enumerable.Range(0, n).Where(i => decks[i].Score >= 0.5).ToHashSet();
        var bad = gaps.Where(g => g.BadlyPlayed).OrderByDescending(g => g.Real - g.Simulated).ToList();
        var list = new List<TrainingMatch>();
        var used = new HashSet<(int, int)>();
        string Name(int i) => $"méta réelle n° {i + 1}";
        foreach (var g in bad)
        {
            var s = g.Index;
            var pool = Enumerable.Range(0, n).Where(o => o != s && (good.Contains(o) || good.Count == 0)).ToList();
            if (pool.Count == 0) continue;
            // Il pilote S : l'adversaire contre lequel S s'effondre le plus en simulation.
            var o1 = pool.OrderBy(o => matrix[s][o]).First();
            if (used.Add((o1, s)))
                list.Add(new TrainingMatch(0, TrainingKind.HePilots, o1, s, decks[o1].Deck, decks[s].Deck, matrix[o1][s], null,
                    $"Le Grand Joueur pilote la {Name(s)} ({100 * g.Real:0} % en vrai, {100 * g.Simulated:0} % en simulation) : regardez où il se trompe."));
            // Vous pilotez S : contre le deck qui l'écrase le plus en simulation.
            var o2 = pool.Where(o => o != o1 || pool.Count == 1).OrderBy(o => matrix[s][o]).First();
            if (used.Add((s, o2)))
                list.Add(new TrainingMatch(0, TrainingKind.YouPilot, s, o2, decks[s].Deck, decks[o2].Deck, matrix[s][o2], null,
                    $"Vous pilotez la {Name(s)}, qu'il sous-estime, contre la {Name(o2)} qui l'écrase en simulation ({100 * matrix[s][o2]:0} %) : montrez-lui comment ce deck gagne."));
        }
        // Points de comparaison : deux decks bien joués, match-up équilibré en simulation.
        var fine = Enumerable.Range(0, n).Where(i => good.Contains(i) && !bad.Any(b => b.Index == i)).ToList();
        foreach (var (a, b) in fine.SelectMany(a => fine.Where(b => b > a).Select(b => (a, b))).OrderBy(p => Math.Abs(matrix[p.a][p.b] - 0.5)).Take(controls))
            list.Add(new TrainingMatch(0, TrainingKind.Control, a, b, decks[a].Deck, decks[b].Deck, matrix[a][b], null,
                $"Point de comparaison : deux decks qu'il joue bien, match-up équilibré en simulation ({100 * matrix[a][b]:0} %)."));
        // Ordre : alterner « il pilote » / « vous pilotez » par écart décroissant, les points de comparaison répartis.
        var ordered = new List<TrainingMatch>();
        var pilots = list.Where(m => m.Kind != TrainingKind.Control).ToList();
        var ctrl = new Queue<TrainingMatch>(list.Where(m => m.Kind == TrainingKind.Control));
        for (var i = 0; i < pilots.Count; i++)
        {
            ordered.Add(pilots[i]);
            if (i % 6 == 5 && ctrl.Count > 0) ordered.Add(ctrl.Dequeue());
        }
        while (ctrl.Count > 0) ordered.Add(ctrl.Dequeue());
        return ordered.Select((m, i) => m with { Id = i + 1 }).ToList();
    }
}
