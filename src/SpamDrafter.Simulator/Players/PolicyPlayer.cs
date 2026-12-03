using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Simulator.Players;

/// <summary>
/// Joueur « politique » (phase 18, lot C, D-102) : joue le coup le mieux noté par la politique apprise, <b>sans aucune
/// recherche</b> (« finir le tour » est un coup comme un autre). Les décisions prises pendant un lancer (cibles d'un
/// enchaînement, options) suivent les règles simples, comme la politique rapide.
/// Cartes cachées par la Fumée : les viser forme un seul choix, la carte est tirée au hasard (<see cref="PolicyMoves"/>).
/// </summary>
public sealed class PolicyPlayer : IDuelPlayer
{
    private readonly PolicyNetwork _policy;
    private readonly RuleDecider _rules;
    private readonly Rng _rng;

    public PolicyPlayer(ulong seed, PolicyNetwork policy)
    {
        _policy = policy;
        _rules = new RuleDecider(seed);
        _rng = new Rng(seed ^ 0xA0761D6478BD642FUL);
    }

    public DuelAction? Choose(Duel duel, IReadOnlyList<DuelAction> options)
    {
        if (options.Count == 0) return null;
        var best = PolicyMoves.Rank(_policy, duel, options)[0];
        return best.IsEndTurn ? null : options[best.Options[best.Options.Length == 1 ? 0 : _rng.Next(0, best.Options.Length)]];
    }

    public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets) =>
        _rules.ChooseTarget(duel, caster, ability, targets);

    public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) =>
        _rules.ChooseOption(duel, caster, ability, options);

    public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) =>
        _rules.ChooseAmong(duel, card, kind, options);
}
