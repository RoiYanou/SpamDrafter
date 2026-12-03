using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Essai de la partie B (D-117) sur les pièges validés par l'utilisateur. Pour chaque piège :
/// (1) le coup joué et le meilleur coup sont remesurés avec d'autres graines (bruit de la mesure) ;
/// (2) « voir plus loin » sur deux coups : la valeur d'un choix est celle de son meilleur coup suivant dans le même tour ;
/// (3) le joueur testé décide plusieurs fois dans la situation (avec d'autres graines) : évite-t-il le piège ?
/// </summary>
public static class TrapTrial
{
    private sealed record TrapChoice(int[] Options, double Win, bool Precise);
    private sealed record Trap(int Id, string Game, int GameIndex, int Number, int Player, List<TrapChoice> Choices, int Played, int Best, double Loss);
    private sealed record TrapSet(List<Trap> Traps);
    private sealed record Answer(string Key, string Verdict, string Reason);

    public static int Run(SimKnowledge kb, string trapsPath, Func<ulong, IDuelPlayer> rollout, Func<ulong, IDuelPlayer> tested,
        int rollouts, int secondRollouts, int tries, int threads, string output)
    {
        var set = JsonSerializer.Deserialize<TrapSet>(File.ReadAllText(trapsPath))!;
        var answersPath = Path.Combine(Path.GetDirectoryName(trapsPath)!, "pieges-avis.json");
        var answers = File.Exists(answersPath)
            ? JsonSerializer.Deserialize<List<Answer>>(File.ReadAllText(answersPath))!.ToDictionary(a => a.Key, a => a.Verdict)
            : [];
        var rows = new ConcurrentBag<(double Loss, string Line)>();
        var done = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(set.Traps, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2) }, trap =>
        {
            var game = PolicyJournal.TryParse(trap.Game)!;
            PolicyJournal.ReplayNumbered(kb, game, (duel, options, _, number) =>
            {
                if (number != trap.Number) return;
                var me = duel.CurrentPlayer;
                var groups = PolicyMoves.Groups(options, me).Select(x => x.Options.ToArray()).Append([]).ToList();
                if (groups.Count != trap.Choices.Count) throw new InvalidOperationException($"piège {trap.Id} : {groups.Count} choix au lieu de {trap.Choices.Count}");
                var baseSeed = 0xC0FFEEUL ^ (ulong)(trap.GameIndex * 1_000_003 + number) * 0x9E3779B97F4A7C15UL;

                // (1) Remesure du coup joué et du meilleur (mêmes graines pour les deux, autres que le rejugement).
                double played = 0, best = 0;
                for (var r = 0; r < rollouts; r++)
                {
                    var rs = baseSeed ^ (ulong)(r + 7_000_001) * 0xA0761D6478BD642FUL;
                    played += Rollout(duel, options, groups[trap.Played], [], me, rollout, rs);
                    best += Rollout(duel, options, groups[trap.Best], [], me, rollout, rs);
                }
                played /= rollouts; best /= rollouts;

                // (2) Deux coups : valeur = meilleur coup suivant (dans le même tour) après le choix.
                var (seqPlayed, nextPlayed) = TwoSteps(duel, options, groups[trap.Played], me, rollout, secondRollouts, baseSeed ^ 0x1111);
                var (seqBest, nextBest) = TwoSteps(duel, options, groups[trap.Best], me, rollout, secondRollouts, baseSeed ^ 0x1111);

                // (3) Le joueur testé décide dans la situation.
                var avoided = 0;
                var picks = new List<int>();
                for (var t = 0; t < tries; t++)
                {
                    var rs = baseSeed ^ (ulong)(t + 9_000_001) * 0xD1B54A32D192ED03UL;
                    var copy = duel.Clone(reseed: rs);
                    var player = tested(rs ^ 0x5DEECE66DUL);
                    copy.Deciders[0] = player; copy.Deciders[1] = player;
                    var copyOptions = copy.LegalActions();
                    var choice = player.Choose(copy, copyOptions);
                    var index = choice is null ? -1 : FindIndex(copyOptions, choice);
                    var g = index < 0 ? groups.Count - 1 : groups.FindIndex(x => x.Contains(index));
                    picks.Add(g);
                    if (g >= 0 && trap.Choices[g].Win >= trap.Choices[trap.Best].Win - 0.10 && g != trap.Played) avoided++;
                }

                var key = $"{trap.GameIndex}:{trap.Number}";
                var verdict = answers.GetValueOrDefault(key, "");
                var line = string.Join(';', key, verdict, F(trap.Loss), F(best - played), F(seqBest - seqPlayed), $"{avoided}/{tries}",
                    string.Join(' ', picks), trap.Played, trap.Best,
                    Desc(options, groups[trap.Played]), Desc(options, groups[trap.Best]), nextPlayed, nextBest);
                rows.Add((trap.Loss, line));
            });
            var k = Interlocked.Increment(ref done);
            if (k % 5 == 0) Console.WriteLine($"   {k}/{set.Traps.Count} pièges · {watch.Elapsed.TotalMinutes:0.0} min");
        });
        var sb = new StringBuilder("cle;avis;perte_rejugement;perte_remesuree;perte_deux_coups;evite;choix_du_joueur;joue;meilleur;coup_joue;meilleur_coup;suite_apres_joue;suite_apres_meilleur\n");
        foreach (var r in rows.OrderByDescending(r => r.Loss)) sb.AppendLine(r.Line);
        File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
        Console.WriteLine($"Essai enregistré : {output} ({watch.Elapsed.TotalMinutes:0.0} min). FIN");
        return 0;
    }

    private static string F(double x) => x.ToString("0.000", CultureInfo.InvariantCulture);

    private static int FindIndex(IReadOnlyList<DuelAction> options, DuelAction a)
    {
        for (var i = 0; i < options.Count; i++)
            if (Desc(options[i]) == Desc(a)) return i;
        return -1;
    }

    private static string Desc(IReadOnlyList<DuelAction> options, int[] group) => group.Length == 0 ? "Finir le tour" : Desc(options[group[0]]);

    private static string Desc(DuelAction a) => a.Kind switch
    {
        ActionKind.Cast => $"{a.Cast!.Card} {a.Cast.Ability.Def.Id}" + (a.Cast.Target is null ? "" : $" -> {a.Cast.Target}"),
        ActionKind.Buy => $"Achat {a.Item!.AssetName} sur {a.Card}" + (a.Origin is null ? "" : $" ({a.Origin})"),
        ActionKind.Ban => $"Bannir {a.Item!.AssetName}",
        _ => a.Kind.ToString(),
    };

    /// <summary>Meilleur coup suivant (même tour) après le choix ; sans coup suivant possible, la valeur du choix seul.</summary>
    private static (double Value, string Next) TwoSteps(Duel duel, IReadOnlyList<DuelAction> options, int[] choice, int me,
        Func<ulong, IDuelPlayer> factory, int rollouts, ulong seed)
    {
        if (choice.Length == 0) return (Mean(r => Rollout(duel, options, choice, [], me, factory, Seed(seed, r)), rollouts), "-");
        var probe = duel.Clone(reseed: seed);
        probe.Apply(probe.Resolve(duel.RefOf(options[choice[0]])));
        if (probe.Phase != DuelPhase.Main || probe.CurrentPlayer != me)
            return (Mean(r => Rollout(duel, options, choice, [], me, factory, Seed(seed, r)), rollouts), "-");
        var next = probe.LegalActions();
        var refs = next.Select(probe.RefOf).Append(null).ToList();   // null : finir le tour
        // Coup suivant choisi sur une moitié des parties, valeur mesurée sur l'autre (pas de « malédiction du gagnant »).
        double bestA = -1, bestB = 0; var bestText = "";
        foreach (var nr in refs)
        {
            var a = Mean(r => Rollout(duel, options, choice, nr is null ? [null] : [nr], me, factory, Seed(seed, r)), rollouts);
            if (a <= bestA) continue;
            bestA = a;
            bestB = Mean(r => Rollout(duel, options, choice, nr is null ? [null] : [nr], me, factory, Seed(seed, r + rollouts)), rollouts);
            bestText = nr is null ? "Finir le tour" : Desc(probe.Resolve(nr));
        }
        return (bestB, bestText);
    }

    private static ulong Seed(ulong seed, int r) => seed ^ (ulong)(r + 3_000_001) * 0xA0761D6478BD642FUL;

    private static double Mean(Func<int, double> f, int n)
    {
        double s = 0;
        for (var i = 0; i < n; i++) s += f(i);
        return s / n;
    }

    /// <summary>Partie jouée jusqu'au bout après le choix (et les coups suivants imposés ; null = finir le tour).</summary>
    private static double Rollout(Duel duel, IReadOnlyList<DuelAction> options, int[] choice, ActionRef?[] then, int me,
        Func<ulong, IDuelPlayer> factory, ulong seed)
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
        foreach (var t in then)
        {
            if (copy.Phase != DuelPhase.Main || copy.CurrentPlayer != me) break;
            if (t is null) { copy.EndTurn(); break; }
            DuelAction a;
            try { a = copy.Resolve(t); } catch (InvalidOperationException) { break; }
            if (!copy.LegalActions().Any(o => Desc(o) == Desc(a))) break;   // plus possible après un tirage différent
            copy.Apply(a);
        }
        var r = DuelRunner.Play(copy, p0, p1);
        return r.Winner is null ? 0.5 : r.Winner == me ? 1 : 0;
    }
}
