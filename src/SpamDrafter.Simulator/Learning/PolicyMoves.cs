using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Un choix possible pour le joueur, tel qu'il le voit : une action, ou un <b>groupe</b> d'actions qu'il ne peut pas distinguer
/// (même capacité, cibles adverses cachées par la Fumée), ou « finir le tour » (aucune action).
/// </summary>
/// <param name="Options">Numéros des actions du groupe dans la liste des actions possibles (vide = finir le tour).</param>
/// <param name="LogProb">Logarithme de la probabilité que la politique choisisse ce groupe.</param>
public sealed record PolicyMove(int[] Options, double LogProb)
{
    public bool IsEndTurn => Options.Length == 0;
    /// <summary>Vrai si le groupe vise une carte adverse cachée (cible à tirer au hasard).</summary>
    public bool Hidden { get; init; }
}

/// <summary>
/// Choix possibles d'une décision, notés par la politique (phase 18, lot D). Information cachée (KI-030) : les actions qui ne
/// diffèrent que par la carte adverse <b>cachée</b> visée forment un seul choix (probabilités additionnées) ; la carte est
/// ensuite tirée au hasard. Sans cela, la description du coup (PV max, revenu, dégâts de la cible) permettrait de reconnaître
/// la carte cachée.
/// </summary>
public static class PolicyMoves
{
    /// <summary>Groupes d'actions indiscernables, dans l'ordre de la liste (sans « finir le tour »).</summary>
    public static List<(List<int> Options, bool Hidden)> Groups(IReadOnlyList<DuelAction> options, int me)
    {
        var groups = new List<(List<int>, bool)>(options.Count);
        Dictionary<(CardState, AbilityState, string?), List<int>>? hidden = null;
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i].Cast is { Target: { } t } c && t.Owner != me && t.IsSmokeHidden)
            {
                hidden ??= new();
                var key = (c.Card, c.Ability, c.Origin);
                if (hidden.TryGetValue(key, out var list)) { list.Add(i); continue; }
                hidden[key] = list = [i];
                groups.Add((list, true));
            }
            else groups.Add(([i], false));
        }
        return groups;
    }

    /// <summary>Choix possibles, du plus probable au moins probable selon la politique (à égalité : ordre de la liste, fin de tour en dernier).</summary>
    public static List<PolicyMove> Rank(PolicyNetwork policy, Duel duel, IReadOnlyList<DuelAction> options)
    {
        var scores = policy.Scores(duel, options);
        var max = scores.Max();
        double total = 0;
        foreach (var s in scores) total += Math.Exp(s - max);
        var moves = new List<PolicyMove>(options.Count + 1);
        foreach (var (list, hidden) in Groups(options, duel.CurrentPlayer))
        {
            double p = 0;
            foreach (var i in list) p += Math.Exp(scores[i] - max);
            moves.Add(new PolicyMove(list.ToArray(), Math.Log(Math.Max(p / total, 1e-12))) { Hidden = hidden });
        }
        moves.Add(new PolicyMove([], Math.Log(Math.Max(Math.Exp(scores[^1] - max) / total, 1e-12))));
        return moves.OrderByDescending(m => m.LogProb).ToList();   // tri stable
    }
}
