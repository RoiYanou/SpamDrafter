using System.Collections.Concurrent;
using System.Text.Json;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>Un choix d'une décision du banc : les actions indiscernables qu'il regroupe (vide = finir le tour) et sa valeur.</summary>
/// <param name="Options">Numéros dans les actions possibles ; vide = finir le tour ; plusieurs = cible adverse cachée (tirée au hasard).</param>
/// <param name="First">Chance de gagner estimée au premier tri (peu de parties).</param>
/// <param name="HalfA">Chance de gagner sur la 1ʳᵉ moitié des parties du second tri (null si le choix a été écarté au premier tri).</param>
/// <param name="HalfB">Même chose sur l'autre moitié, indépendante.</param>
public sealed record BenchChoice(int[] Options, double First, double? HalfA, double? HalfB);

/// <summary>Une décision du banc : la partie (dans <see cref="DecisionBenchFile.Games"/>), le numéro de la décision et ses choix notés.</summary>
public sealed record BenchDecision(int Game, int Number, int Player, List<BenchChoice> Choices)
{
    private IEnumerable<int> Kept => Enumerable.Range(0, Choices.Count).Where(i => Choices[i].HalfA is not null);
    /// <summary>Meilleur choix d'après la 1ʳᵉ moitié (il désigne, l'autre moitié mesure : pas de « malédiction du gagnant »).</summary>
    public int Best => Kept.MaxBy(i => Choices[i].HalfA!.Value);
    /// <summary>Écart (1ʳᵉ moitié) entre le meilleur choix et le deuxième des choix gardés.</summary>
    public double Gap => Kept.Count() < 2 ? 1 : Choices[Best].HalfA!.Value - Kept.Where(i => i != Best).Max(i => Choices[i].HalfA!.Value);
    /// <summary>Perte d'un choix (points de chance de gagner) : mesurée sur l'autre moitié si le choix a été gardé, sinon au premier tri.</summary>
    public double Regret(int choice) => Choices[choice].HalfB is { } b ? Choices[Best].HalfB!.Value - b : Choices[Best].First - Choices[choice].First;
}

/// <summary>Fichier d'un banc de décisions : parties rejouables (lignes du journal de la politique) et décisions notées.</summary>
public sealed record DecisionBenchFile(string GameVersion, string Origin, int FirstRollouts, int Rollouts, List<string> Games, List<BenchDecision> Decisions);

/// <summary>Résultat d'un joueur sur le banc.</summary>
public sealed record BenchScore(string Player, int Decisions, double MeanRegret, double Margin95, double BestShare, int Errors);

/// <summary>
/// Étape 1a du plan P-034 : <b>banc des décisions qui comptent</b>. Des moments de parties tirés des journaux ; pour <b>chaque</b> choix
/// possible, des parties jouées jusqu'au bout (mêmes tirages pour tous les choix d'une décision ; cartes adverses cachées mélangées,
/// comme le voit le joueur). Premier tri avec peu de parties, puis second tri, en deux moitiés indépendantes, pour les meilleurs
/// choix. Juger un joueur = lui demander son coup sur les décisions où un choix est nettement meilleur : quelques minutes, sans duel.
/// </summary>
public static class DecisionBench
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static DecisionBenchFile Build(SimKnowledge kb, IReadOnlyList<PolicyGame> games, Func<ulong, IDuelPlayer> rollout, string origin,
        int decisions, ulong seed, int firstRollouts = 16, int rollouts = 200, int maxKept = 4, double keepWithin = 0.15, int threads = 0,
        Action<string>? report = null, CancellationToken cancel = default, bool keepPlayed = false)
    {
        // Décisions candidates : au moins deux actions possibles (avec « finir le tour », trois choix au moins).
        var rng = new Rng(seed);
        var candidates = new List<(int G, int N)>();
        for (var g = 0; g < games.Count; g++)
            for (var n = 0; n < games[g].Decisions.Length; n++)
                if (games[g].Decisions[n] != PolicyJournal.ForcedEnd) candidates.Add((g, n));
        var picked = candidates.OrderBy(_ => rng.NextULong()).Take(decisions * 2).GroupBy(c => c.G).ToList();
        report?.Invoke($"{candidates.Count} décisions dans {games.Count} parties ; jusqu'à {decisions} mesurées (premier tri {firstRollouts} parties, second {rollouts}).");

        var results = new ConcurrentBag<(int G, BenchDecision D)>();
        var done = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(picked, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = cancel }, group =>
        {
            var game = games[group.Key];
            var wanted = group.Select(p => p.N).ToHashSet();
            PolicyJournal.ReplayNumbered(kb, game, (duel, options, _, number) =>
            {
                if (!wanted.Contains(number) || Volatile.Read(ref done) >= decisions || options.Count < 2) return;
                var me = duel.CurrentPlayer;
                var groups = PolicyMoves.Groups(options, me).Select(x => x.Options.ToArray()).Append([]).ToList();
                var baseSeed = seed ^ ((ulong)group.Key * 1_000_003UL + (ulong)number) * 0x9E3779B97F4A7C15UL;
                // Premier tri : tous les choix, peu de parties (mêmes graines pour tous).
                var first = new double[groups.Count];
                for (var r = 0; r < firstRollouts; r++)
                {
                    var rs = baseSeed ^ (ulong)(r + 1) * 0xD1B54A32D192ED03UL;
                    for (var c = 0; c < groups.Count; c++) first[c] += Rollout(duel, options, groups[c], me, rollout, rs);
                }
                for (var c = 0; c < groups.Count; c++) first[c] /= firstRollouts;
                var top = first.Max();
                var kept = Enumerable.Range(0, groups.Count).Where(c => first[c] >= top - keepWithin).OrderByDescending(c => first[c]).Take(maxKept).ToHashSet();
                if (kept.Count < 2) kept = Enumerable.Range(0, groups.Count).OrderByDescending(c => first[c]).Take(2).ToHashSet();
                // Rejugement d'une partie (D-117) : le coup réellement joué est toujours mesuré au second tri (perte précise).
                if (keepPlayed)
                {
                    var played = game.Decisions[number];
                    var pc = groups.FindIndex(gr => played == PolicyJournal.EndTurn ? gr.Length == 0 : gr.Contains(played));
                    if (pc >= 0) kept.Add(pc);
                }
                // Second tri : les choix gardés, deux moitiés indépendantes (autres graines que le premier tri).
                var a = new double[groups.Count];
                var b = new double[groups.Count];
                var half = Math.Max(1, rollouts / 2);
                for (var r = 0; r < 2 * half; r++)
                {
                    var rs = baseSeed ^ (ulong)(r + 1_000_001) * 0xA0761D6478BD642FUL;
                    foreach (var c in kept) (r < half ? a : b)[c] += Rollout(duel, options, groups[c], me, rollout, rs);
                }
                var choices = Enumerable.Range(0, groups.Count).Select(c => new BenchChoice(groups[c], first[c],
                    kept.Contains(c) ? a[c] / half : null, kept.Contains(c) ? b[c] / half : null)).ToList();
                results.Add((group.Key, new BenchDecision(group.Key, number, me, choices)));
                var k = Interlocked.Increment(ref done);
                if (k % 25 == 0) report?.Invoke($"   {k}/{decisions} décisions · {watch.Elapsed.TotalMinutes:0.0} min");
            });
        });
        // Fichier compact : seules les parties utilisées, renumérotées.
        var chosen = results.OrderBy(r => r.G).ThenBy(r => r.D.Number).Take(decisions).ToList();
        var used = chosen.Select(r => r.G).Distinct().Order().ToList();
        var map = used.Select((g, i) => (g, i)).ToDictionary(x => x.g, x => x.i);
        var list = chosen.Select(r => r.D with { Game = map[r.G] }).ToList();
        return new DecisionBenchFile(kb.GameVersion, origin, firstRollouts, rollouts, used.Select(g => PolicyJournal.ToLine(games[g])).ToList(), list);
    }

    /// <summary>Une partie jouée jusqu'au bout après le choix par le joueur des suites (les deux camps) ; 1 si celui qui décide gagne.</summary>
    private static double Rollout(Duel duel, IReadOnlyList<DuelAction> options, int[] choice, int me, Func<ulong, IDuelPlayer> factory, ulong seed)
    {
        var copy = duel.Clone(reseed: seed);
        var rng = new Rng(seed ^ 0x9E3779B97F4A7C15UL);
        copy.ShuffleHidden(me, rng);
        var p0 = factory(seed ^ 0x5DEECE66DUL);
        var p1 = factory(seed ^ 0x2545F4914F6CDD1DUL);
        copy.Deciders[0] = p0;
        copy.Deciders[1] = p1;
        if (choice.Length == 0) copy.EndTurn();
        else copy.Apply(copy.Resolve(duel.RefOf(options[choice[choice.Length == 1 ? 0 : rng.Next(0, choice.Length)]])));
        var r = DuelRunner.Play(copy, p0, p1);
        return r.Winner is null ? 0.5 : r.Winner == me ? 1 : 0;
    }

    /// <summary>Fait choisir le joueur sur chaque décision où le meilleur choix dépasse le deuxième d'au moins <paramref name="minGap"/>.</summary>
    public static BenchScore Measure(SimKnowledge kb, DecisionBenchFile bench, string name, Func<ulong, IDuelPlayer> factory, double minGap = 0.10,
        ulong seed = 1, int threads = 0)
    {
        var games = bench.Games.Select(l => PolicyJournal.TryParse(l) ?? throw new InvalidDataException("Ligne de partie illisible dans le banc.")).ToList();
        var selected = bench.Decisions.Where(d => d.Gap >= minGap).ToList();
        var regrets = new ConcurrentBag<(double Regret, bool Best)>();
        var errors = 0;
        Parallel.ForEach(selected.GroupBy(d => d.Game), new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2) }, group =>
        {
            var byNumber = group.ToDictionary(d => d.Number);
            PolicyJournal.ReplayNumbered(kb, games[group.Key], (duel, options, _, number) =>
            {
                if (!byNumber.TryGetValue(number, out var d)) return;
                try
                {
                    var copy = duel.Clone(reseed: seed ^ (ulong)(group.Key * 7919 + number));
                    var legal = copy.LegalActions();
                    var player = factory(seed ^ (ulong)(group.Key * 104729 + number));
                    copy.Deciders[0] = copy.Deciders[1] = player;
                    var pick = player.Choose(copy, legal);
                    var index = pick is null ? -1 : legal.ToList().IndexOf(pick);
                    var choice = index < 0 ? d.Choices.FindIndex(c => c.Options.Length == 0) : d.Choices.FindIndex(c => c.Options.Contains(index));
                    if (choice < 0) { Interlocked.Increment(ref errors); return; }
                    regrets.Add((d.Regret(choice), choice == d.Best));
                }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException) { Interlocked.Increment(ref errors); }
            });
        });
        var r = regrets.ToList();
        var mean = r.Count == 0 ? 0 : r.Average(x => x.Regret);
        var sd = r.Count < 2 ? 0 : Math.Sqrt(r.Sum(x => (x.Regret - mean) * (x.Regret - mean)) / (r.Count - 1));
        return new BenchScore(name, r.Count, mean, r.Count < 2 ? 0 : 1.96 * sd / Math.Sqrt(r.Count), r.Count == 0 ? 0 : r.Count(x => x.Best) / (double)r.Count, errors);
    }

    /// <summary>
    /// Contre-vérification : rejoue les choix gardés des décisions qui comptent avec un <b>autre</b> joueur pour les suites, et dit
    /// si ce joueur désigne le même meilleur choix. Rend, par décision, l'écart du banc et l'accord (vrai si même meilleur choix).
    /// </summary>
    public static List<(double Gap, bool Agree, double OtherGap)> Recheck(SimKnowledge kb, DecisionBenchFile bench, Func<ulong, IDuelPlayer> rollout,
        double minGap = 0.05, int rollouts = 200, ulong seed = 7, int threads = 0, Action<string>? report = null)
    {
        var games = bench.Games.Select(l => PolicyJournal.TryParse(l) ?? throw new InvalidDataException("Ligne de partie illisible dans le banc.")).ToList();
        var selected = bench.Decisions.Where(d => d.Gap >= minGap).ToList();
        var results = new ConcurrentBag<(double, bool, double)>();
        var done = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(selected.GroupBy(d => d.Game), new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2) }, group =>
        {
            var byNumber = group.ToDictionary(d => d.Number);
            PolicyJournal.ReplayNumbered(kb, games[group.Key], (duel, options, _, number) =>
            {
                if (!byNumber.TryGetValue(number, out var d)) return;
                var kept = Enumerable.Range(0, d.Choices.Count).Where(i => d.Choices[i].HalfA is not null).ToList();
                var me = duel.CurrentPlayer;
                var baseSeed = seed ^ ((ulong)group.Key * 1_000_003UL + (ulong)number) * 0x9E3779B97F4A7C15UL;
                var v = new double[d.Choices.Count];
                for (var r = 0; r < rollouts; r++)
                {
                    var rs = baseSeed ^ (ulong)(r + 2_000_003) * 0xA0761D6478BD642FUL;
                    foreach (var c in kept) v[c] += Rollout(duel, options, d.Choices[c].Options, me, rollout, rs);
                }
                var best = kept.MaxBy(c => v[c]);
                var otherGap = (v[d.Best] - kept.Where(c => c != d.Best).Max(c => v[c])) / rollouts;
                results.Add((d.Gap, best == d.Best, otherGap));
                var k = Interlocked.Increment(ref done);
                if (k % 25 == 0) report?.Invoke($"   {k}/{selected.Count} décisions · {watch.Elapsed.TotalMinutes:0.0} min");
            });
        });
        return results.ToList();
    }

    public static void Save(string path, DecisionBenchFile bench)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(bench, Json));
    }

    public static DecisionBenchFile Load(string path) =>
        JsonSerializer.Deserialize<DecisionBenchFile>(File.ReadAllText(path)) ?? throw new InvalidDataException("Banc de décisions illisible : " + path);

    /// <summary>Description du banc : nombre de décisions, part de celles qui comptent, écarts.</summary>
    public static string Describe(DecisionBenchFile b)
    {
        var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        int Count(double g) => b.Decisions.Count(d => d.Gap >= g);
        return $"Banc de décisions SPAM {b.GameVersion} ({b.Origin}) : {b.Decisions.Count} décisions, {b.Games.Count} parties ; " +
               $"écart ≥ 5 points : {Count(0.05)}, ≥ 10 : {Count(0.10)}, ≥ 20 : {Count(0.20)} ; " +
               $"choix par décision : {b.Decisions.Average(d => d.Choices.Count).ToString("0.0", fr)} ; premier tri {b.FirstRollouts} parties, second {b.Rollouts}.";
    }
}
