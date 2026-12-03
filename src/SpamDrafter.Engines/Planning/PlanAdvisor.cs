using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Planning;

/// <summary>
/// Phase R4 (D-114) : le plan de jeu (R3) donné à la recherche guidée.
/// <list type="bullet">
/// <item><b>Coups refusés</b> : un achat sans effet possible ou nuisible pour le deck n'est ni étudié à la racine, ni joué dans les
/// suites imaginées (pour les deux camps).</item>
/// <item><b>Fin des suites</b> : la note écrite à la main compte chaque Tox selon sa rareté, qu'il serve ou non ; le plan ramène
/// chaque Tox porté à son utilité pour l'équipe (le même calcul que le planificateur raisonné), des deux côtés. Ainsi l'avancement
/// du plan, et pas seulement les PV, juge la fin d'une suite.</item>
/// </list>
/// Rien n'est écrit pour une carte (D-108) : seulement les fiches R2 et les notions R3.
/// </summary>
public sealed class PlanAdvisor(ReasonedSettings? settings = null) : ISearchAdvisor
{
    private readonly ReasonedSettings _s = settings ?? ReasonedSettings.Default;

    public bool Forbidden(Duel duel, DuelAction action)
    {
        if (action is not { Kind: ActionKind.Buy, Item: { } tox, Card: { } holder } || !holder.IsAlive) return false;
        var kb = duel.Knowledge;
        var alive = duel.Players[holder.Owner].Board.Where(c => c.IsAlive).ToList();
        var team = alive.Select(c => CardSheet.Of(kb, c)).ToList();
        var fit = ToxProfiles.Fit(team, team[alive.IndexOf(holder)], tox, NoName);
        return fit.Useful == false || fit.Harmful;
    }

    public double LeafBonus(Duel duel, int me) => _s.ToxWeight == 0 ? 0 : Side(duel, me) - Side(duel, 1 - me);

    /// <summary>Correction de la valeur des Tox portés par un camp : valeur de base × (2 × utilité − 1), comme le planificateur raisonné.</summary>
    private double Side(Duel duel, int player)
    {
        var kb = duel.Knowledge;
        var alive = duel.Players[player].Board.Where(c => c.IsAlive).ToList();
        if (alive.Count == 0 || alive.All(c => c.Toxes.Count == 0)) return 0;
        var team = alive.Select(c => CardSheet.Of(kb, c)).ToList();
        var w = kb.PlayerWeights ?? HeuristicWeights.Default;
        var v = 0.0;
        for (var i = 0; i < alive.Count; i++)
        {
            var c = alive[i];
            if (c.Toxes.Count == 0) continue;
            var health = c.HpMax > 0 ? Math.Clamp((double)c.Hp / c.HpMax, 0, 1) : 0;
            foreach (var t in c.Toxes)
            {
                var fit = ToxProfiles.Fit(team, team[i], t.Def, NoName);
                var useful = fit.Useful == false ? 0 : fit.Score;
                v += _s.ToxWeight * Evaluator.ToxValue(t.Def, w) * (0.5 + 0.5 * health) * (2 * useful - 1);
            }
        }
        return v;
    }

    private static string NoName(CardSheet _) => "";
}

/// <summary>Fabrique de la recherche guidée avec plan : « guide-plan:fichier.bin;sims=48 » (mêmes réglages que « guide: »).</summary>
public static class PlanGuided
{
    public static Func<ulong, IDuelPlayer> Factory(string spec)
    {
        var parts = spec.Trim('"').Split(';');
        var policy = PolicyNetwork.Load(parts[0]);
        var settings = GuidedSettings.Parse(parts.Skip(1));
        return seed => new GuidedPlayer(seed, policy, settings, new PlanAdvisor());
    }
}
