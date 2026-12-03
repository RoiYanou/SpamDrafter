using System.Collections.Concurrent;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Une décision mesurée (lot G1) : les choix étudiés par la recherche, leur valeur de référence (chance de gagner sur
/// <c>K</c> parties jouées jusqu'au bout par la politique), et ce qu'ont choisi la recherche et la politique seule.
/// </summary>
/// <param name="Options">Choix étudiés (numéro dans les actions possibles, ou <see cref="PolicyJournal.EndTurn"/>).</param>
/// <param name="Reference">Chance de gagner du joueur qui décide, pour chaque choix (référence).</param>
/// <param name="SearchMean">Ce que la recherche pensait de chaque choix (journal).</param>
/// <param name="Search">Indice (dans <paramref name="Options"/>) du choix de la recherche ; <paramref name="Policy"/> : celui de la politique seule.</param>
/// <param name="HalfA">Référence sur la 1ʳᵉ moitié des parties : elle désigne le meilleur choix.</param>
/// <param name="HalfB">Référence sur l'autre moitié, indépendante : elle mesure les pertes sans la « malédiction du gagnant ».</param>
public sealed record ReferenceDecision(int Game, int Number, IReadOnlyList<int> Options, IReadOnlyList<double> Reference,
    IReadOnlyList<double> SearchMean, int Search, int Policy, IReadOnlyList<double> HalfA, IReadOnlyList<double> HalfB)
{
    /// <summary>Meilleur choix d'après la 1ʳᵉ moitié.</summary>
    public int Best => Enumerable.Range(0, HalfA.Count).MaxBy(i => HalfA[i]);
    /// <summary>Écart (1ʳᵉ moitié) entre le meilleur choix et le deuxième.</summary>
    public double Clearness => HalfA.Count < 2 ? 0 : HalfA.Max() - HalfA.OrderDescending().Skip(1).First();
    /// <summary>Perte d'un choix, mesurée sur l'autre moitié : valeur du meilleur (désigné par la 1ʳᵉ moitié) moins la sienne.</summary>
    public double Regret(int pick) => HalfB[Best] - HalfB[pick];
}

/// <summary>
/// Lot G1 (porte de la piste « juge appris », KI-077) : combien la recherche actuelle perd-elle, décision par décision, face à
/// une référence plus juste ? Pour des décisions tirées des journaux de la boucle, chaque choix étudié est joué <c>K</c> fois
/// <b>jusqu'à la fin de la partie</b> par la politique (mêmes graines pour tous les choix d'une décision ; information cachée
/// mélangée comme dans la recherche). La recherche, elle, juge ses suites avec la note à la main après un tour.
/// Si elle choisit presque toujours le meilleur choix de référence, un juge appris n'a presque rien à gagner.
/// </summary>
public static class JudgeReference
{
    public static List<ReferenceDecision> Measure(SimKnowledge kb, IReadOnlyList<PolicyGame> games, PolicyNetwork policy, int decisions,
        int rollouts, ulong seed, int maxOptions = 4, int threads = 0, Action<string>? report = null, CancellationToken cancel = default)
    {
        // Décisions candidates : au moins deux choix vraiment étudiés.
        var candidates = new List<(int G, int N)>();
        for (var g = 0; g < games.Count; g++)
            if (games[g].Studied is { } st)
                for (var n = 0; n < st.Length; n++)
                    if (st[n].Count(c => c.Visits > 0) >= 2) candidates.Add((g, n));
        var rng = new Rng(seed);
        var picked = candidates.OrderBy(_ => rng.NextULong()).Take(decisions).OrderBy(c => c.G).ThenBy(c => c.N).ToList();
        report?.Invoke($"{candidates.Count} décisions étudiées dans {games.Count} parties ; {picked.Count} mesurées, {rollouts} parties jusqu'au bout par choix.");

        var results = new ConcurrentBag<ReferenceDecision>();
        var done = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(picked.GroupBy(p => p.G), new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = cancel }, group =>
        {
            var game = games[group.Key];
            var wanted = group.Select(p => p.N).ToHashSet();
            PolicyJournal.ReplayNumbered(kb, game, (duel, options, chosen, number) =>
            {
                if (!wanted.Contains(number)) return;
                var studied = game.Studied![number].Where(c => c.Visits > 0).OrderByDescending(c => c.Visits).Take(maxOptions).ToList();
                var me = duel.CurrentPlayer;
                var a = new double[studied.Count];
                var b = new double[studied.Count];
                var half = Math.Max(1, rollouts / 2);
                for (var r = 0; r < 2 * half; r++)
                {
                    var rs = seed ^ ((ulong)group.Key * 1_000_003UL + (ulong)number) * 0x9E3779B97F4A7C15UL ^ (ulong)r * 0xD1B54A32D192ED03UL;
                    for (var o = 0; o < studied.Count; o++) (r < half ? a : b)[o] += Rollout(duel, options, studied[o].Option, me, policy, rs);
                }
                var search = Enumerable.Range(0, studied.Count).MaxBy(i => (studied[i].Visits, studied[i].Mean));
                var pol = Enumerable.Range(0, studied.Count).MaxBy(i => studied[i].LogProb);
                results.Add(new ReferenceDecision(group.Key, number, studied.Select(c => c.Option).ToList(),
                    Enumerable.Range(0, studied.Count).Select(o => (a[o] + b[o]) / (2 * half)).ToList(),
                    studied.Select(c => c.Mean).ToList(), search, pol, a.Select(v => v / half).ToList(), b.Select(v => v / half).ToList()));
                var k = Interlocked.Increment(ref done);
                if (k % 50 == 0) report?.Invoke($"   {k}/{picked.Count} décisions, {watch.Elapsed.TotalMinutes:0} min");
            });
        });
        return results.OrderBy(r => r.Game).ThenBy(r => r.Number).ToList();
    }

    /// <summary>Une partie jouée jusqu'au bout par la politique (les deux camps) après le choix ; 1 si celui qui décide gagne.</summary>
    /// <param name="option">Choix joué d'abord ; null = aucun (la position telle quelle, lot G2).</param>
    internal static double Rollout(Duel duel, IReadOnlyList<DuelAction> options, int? option, int me, PolicyNetwork policy, ulong seed)
    {
        var copy = duel.Clone(reseed: seed);
        var rng = new Rng(seed ^ 0x9E3779B97F4A7C15UL);
        copy.ShuffleHidden(me, rng);
        var rules = new RuleDecider(seed ^ 0x5DEECE66DUL);
        copy.Deciders[0] = copy.Deciders[1] = rules;
        if (option == PolicyJournal.EndTurn) copy.EndTurn();
        else if (option is { } o) copy.Apply(copy.Resolve(duel.RefOf(options[o])));
        var actions = 0;
        while (copy.Phase == DuelPhase.Main && copy.Round <= DuelRunner.MaxRounds)
        {
            DuelAction? action = null;
            if (actions < 60)
            {
                var legal = copy.LegalActions();
                if (legal.Count > 0)
                {
                    var m = PolicyMoves.Rank(policy, copy, legal)[0];
                    if (!m.IsEndTurn) action = legal[m.Options.Length == 1 ? m.Options[0] : m.Options[rng.Next(0, m.Options.Length)]];
                }
            }
            if (action is null) { copy.EndTurn(); actions = 0; }
            else { copy.Apply(action); actions++; }
        }
        return copy.Winner is null ? 0.5 : copy.Winner == me ? 1 : 0;
    }

    /// <summary>Bilan : accord avec la référence et perte moyenne (en points de chance de gagner) de la recherche et de la politique seule.</summary>
    public static string Summary(IReadOnlyList<ReferenceDecision> r, double clear = 0.10)
    {
        var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        string P(double x) => (100 * x).ToString("0.0", fr);
        var clearOnes = r.Where(d => d.Clearness >= clear).ToList();
        var lines = new List<string>
        {
            $"{r.Count} décisions mesurées ; {clearOnes.Count} à écart net (meilleur choix de référence devant le 2ᵉ d'au moins {P(clear)} points).",
            $"Recherche actuelle : meilleur choix de référence dans {P(clearOnes.Count == 0 ? 0 : clearOnes.Count(d => d.Search == d.Best) / (double)clearOnes.Count)} % des décisions à écart net ; " +
            $"perte moyenne {P(r.Average(d => d.Regret(d.Search)))} points de chance de gagner par décision (toutes décisions).",
            $"Politique seule : meilleur choix dans {P(clearOnes.Count == 0 ? 0 : clearOnes.Count(d => d.Policy == d.Best) / (double)clearOnes.Count)} % ; perte moyenne {P(r.Average(d => d.Regret(d.Policy)))} points.",
            $"Hasard parmi les choix étudiés : perte moyenne {P(r.Average(d => Enumerable.Range(0, d.HalfB.Count).Average(d.Regret)))} points.",
            "(Pertes mesurées sur une moitié des parties indépendante de celle qui désigne le meilleur choix : sans « malédiction du gagnant ».)",
        };
        return string.Join(Environment.NewLine, lines);
    }
}
