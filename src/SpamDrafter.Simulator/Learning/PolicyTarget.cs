using System.Globalization;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Simulator.Learning;

/// <summary>Ce que la recherche pense d'un choix étudié (phase 18, lot E).</summary>
/// <param name="Option">Numéro de l'action (la 1ʳᵉ du groupe pour une cible cachée), ou <see cref="PolicyJournal.EndTurn"/>.</param>
/// <param name="Visits">Suites imaginées.</param>
/// <param name="Mean">Chance de gagner estimée (0 à 1).</param>
/// <param name="LogProb">Avis de la politique du joueur : logarithme de sa probabilité.</param>
public sealed record StudiedChoice(int Option, int Visits, double Mean, double LogProb)
{
    /// <summary>Texte court : « action/suites/chance en millièmes/−100 × log ».</summary>
    internal string Text => string.Create(CultureInfo.InvariantCulture, $"{Option}/{Visits}/{Math.Round(1000 * Mean)}/{Math.Round(-100 * LogProb)}");

    internal static StudiedChoice Parse(string text)
    {
        var f = text.Split('/');
        if (f.Length != 4) throw new FormatException("Choix étudié illisible.");
        int N(int i) => int.Parse(f[i], CultureInfo.InvariantCulture);
        return new StudiedChoice(N(0), N(1), N(2) / 1000.0, -N(3) / 100.0);
    }
}

/// <summary>Joueur qui sait dire ce qu'il a pensé des choix étudiés à sa dernière décision (null : il n'a pas cherché).</summary>
public interface IStudyReporter
{
    IReadOnlyList<StudiedChoice>? LastStudied { get; }
}

/// <summary>
/// Cible d'apprentissage d'une décision : les coups possibles (« finir le tour » en dernier) sont rangés en groupes, et chaque
/// groupe doit recevoir une part de probabilité. Erreur = −Σ part × ln(probabilité du groupe).
/// </summary>
public sealed record PolicyTarget(int[] Group, double[] Mass)
{
    /// <summary>Imitation simple : toute la probabilité sur le coup choisi.</summary>
    public static PolicyTarget Chosen(int moves, int chosen) =>
        new(Enumerable.Range(0, moves).Select(o => o == chosen ? 0 : 1).ToArray(), [1, 0]);

    /// <summary>
    /// Politique améliorée par la recherche : l'avis de départ de chaque choix étudié est multiplié par e^(force × chance de
    /// gagner). La chance d'un choix peu étudié est ramenée vers la moyenne (<paramref name="doubt"/> suites fictives) : peu de suites,
    /// peu de confiance. Les choix non étudiés gardent ensemble leur part (leur répartition entre eux est libre). Ainsi, quand la recherche
    /// n'a pas d'avis (chances égales), la politique ne bouge pas.
    /// </summary>
    public static PolicyTarget Improved(Duel duel, IReadOnlyList<DuelAction> options, IReadOnlyList<StudiedChoice> studied,
        double strength, double doubt, double minPrior)
    {
        var k = options.Count + 1;
        var group = Enumerable.Repeat(studied.Count, k).ToArray();               // dernier groupe : les choix non étudiés
        var groups = PolicyMoves.Groups(options, duel.CurrentPlayer);
        var prior = new double[studied.Count];
        double weight = 0, mean = 0;
        for (var i = 0; i < studied.Count; i++)
        {
            var s = studied[i];
            if (s.Option == PolicyJournal.EndTurn) group[options.Count] = i;
            else foreach (var o in (groups.FirstOrDefault(g => g.Options.Contains(s.Option)).Options
                                    ?? throw new InvalidOperationException("Choix étudié hors de la liste."))) group[o] = i;
            prior[i] = Math.Max(minPrior, Math.Exp(s.LogProb));
            weight += prior[i];
            mean += prior[i] * s.Mean;
        }
        mean /= weight;
        var rest = group.Contains(studied.Count) ? Math.Max(0, 1 - weight) : 0;
        var mass = new double[studied.Count + 1];
        double total = 0;
        for (var i = 0; i < studied.Count; i++)
        {
            var s = studied[i];
            var q = s.Visits * (s.Mean - mean) / (s.Visits + doubt);
            total += mass[i] = prior[i] * Math.Exp(strength * q);
        }
        for (var i = 0; i < studied.Count; i++) mass[i] *= (1 - rest) / total;
        mass[^1] = rest;
        return new PolicyTarget(group, mass);
    }

    /// <summary>Probabilité de chaque groupe d'après les notes des coups (softmax), et erreur.</summary>
    public double Loss(IReadOnlyList<double> scores, double[] probabilities, double[] groupTotals)
    {
        var max = scores.Max();
        double sum = 0;
        for (var o = 0; o < scores.Count; o++) sum += probabilities[o] = Math.Exp(scores[o] - max);
        Array.Clear(groupTotals);
        for (var o = 0; o < scores.Count; o++) groupTotals[Group[o]] += probabilities[o] /= sum;
        double loss = 0;
        for (var g = 0; g < Mass.Length; g++) if (Mass[g] > 0) loss -= Mass[g] * Math.Log(Math.Max(1e-12, groupTotals[g]));
        return loss;
    }
}