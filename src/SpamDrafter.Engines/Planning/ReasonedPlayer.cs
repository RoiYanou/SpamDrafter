using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Planning;

/// <summary>Un joueur qui garde la raison de son dernier coup (affichée dans la page « Affronter », reprise par l'Analyseur).</summary>
public interface IReasonReporter
{
    /// <summary>Raison courte du dernier coup choisi (ou de la fin du tour) ; null si aucune.</summary>
    string? LastReason { get; }
    /// <summary>Plan du joueur au moment du dernier coup ; null si aucun.</summary>
    GamePlan? LastPlan { get; }
}

/// <summary>Réglages du planificateur raisonné. Ce sont des réglages DE L'IA (🟡, à mesurer), pas du jeu.</summary>
/// <param name="ToxWeight">Poids du plan dans la valeur d'un Tox : un Tox parfaitement adapté vaut (1 + ToxWeight) fois sa valeur
/// de base, un Tox à moitié adapté la garde, un Tox inutile ne vaut plus rien.</param>
/// <param name="TargetWeight">Bonus d'une attaque sur la première cible de l'ordre d'élimination (dégressif jusqu'à la dernière).</param>
public sealed record ReasonedSettings(double ToxWeight = 1, double TargetWeight = 40)
{
    public static ReasonedSettings Default { get; } = new();
}

/// <summary>
/// Phase R3 (D-113) : le <b>planificateur raisonné</b>. Il juge chaque coup comme le joueur heuristique (un coup à l'avance, sur une
/// copie de la partie), puis le corrige avec le plan (<see cref="GamePlan"/>), sans aucune recherche :
/// <list type="bullet">
/// <item>un achat qui ne peut rien apporter au deck (Tox sans effet possible, ou nuisible) n'est jamais fait ;</item>
/// <item>un Tox vaut d'autant plus qu'il sert le plan, et retirer un Tox inutile ne coûte rien ;</item>
/// <item>à dégâts égaux, il vise la carte adverse la plus menaçante pour ce qu'elle coûte à abattre.</item>
/// </list>
/// Chaque coup garde une raison courte (<see cref="LastReason"/>).
/// </summary>
public sealed class ReasonedPlayer : IDuelPlayer, IReasonReporter
{
    private readonly HeuristicPlayer _h;
    public ReasonedSettings Settings { get; }

    public ReasonedPlayer(ulong seed, ReasonedSettings? settings = null)
    {
        _h = new HeuristicPlayer(seed);
        Settings = settings ?? ReasonedSettings.Default;
    }

    public string? LastReason { get; private set; }
    public GamePlan? LastPlan { get; private set; }

    public DuelAction? Choose(Duel duel, IReadOnlyList<DuelAction> options)
    {
        LastReason = null;
        if (options.Count == 0) { LastReason = "Plus aucune action possible."; return null; }
        var kb = duel.Knowledge;
        var me = duel.CurrentPlayer;
        var plan = LastPlan = GamePlan.Of(duel, me);
        var r = _h.Rank(duel, options);
        var w = _h.WeightsFor(kb);
        var scores = (double[])r.Scores.Clone();
        var playable = (bool[])r.Playable.Clone();
        var reasons = new string?[options.Count];

        for (var i = 0; i < options.Count; i++)
        {
            var o = options[i];
            if (o is { Kind: ActionKind.Buy, Item: { } tox, Card: { } holder })
            {
                var pv = plan.Purchase(holder, tox, o.Origin);
                var what = $"{ToxProfiles.Name(kb, tox)} sur {plan.CardName(holder)}";
                if (pv.Pointless) { playable[i] = false; reasons[i] = $"{what} refusé. {Trim(pv.Fit.Reason)}"; continue; }
                var bonus = Settings.ToxWeight * Evaluator.ToxValue(tox, w) * (2 * pv.Fit.Score - 1);
                // Le Tox retiré : la note de base lui donnait sa valeur entière ; le plan la ramène à son utilité réelle.
                if (o.Origin is { } origin && origin.StartsWith("T:", StringComparison.Ordinal)
                    && int.TryParse(origin.AsSpan(2), out var k) && k >= 0 && k < holder.Toxes.Count)
                    bonus -= Settings.ToxWeight * Evaluator.ToxValue(holder.Toxes[k].Def, w) * (2 * pv.Removed - 1);
                scores[i] += bonus;
                playable[i] = scores[i] > r.Baseline + 1e-6;
                reasons[i] = $"{what}" + (pv.RemovedText is { } rem ? $", à la place de {rem}" : "") + $". {Trim(pv.Fit.Reason)}";
            }
            else if (o is { Kind: ActionKind.Cast, Cast: { } cast })
            {
                var ability = kb.AbilityName(cast.Ability.Def.Id);
                if (cast.Target is { } t && t.Owner != me && CommonSense.Damages(kb, cast.Ability.Def))
                {
                    if (plan.Enemy(t) is { Rank: > 0 } e)
                    {
                        scores[i] += Settings.TargetWeight * plan.PriorityShare(t);
                        reasons[i] = $"« {ability} » sur {plan.CardName(t)} : cible n° {e.Rank} (menace {e.Threat:0} par tour, {e.Toughness:0} PV à retirer)";
                    }
                    else reasons[i] = $"« {ability} » sur une carte cachée par la Fumée";
                }
                else if (cast.Target is { } ally && ally.Owner == me)
                    reasons[i] = $"« {ability} » de {plan.CardName(cast.Card)} sur {plan.CardName(ally)}";
                else
                    reasons[i] = $"« {ability} » de {plan.CardName(cast.Card)}";
            }
            else reasons[i] = o.Kind switch
            {
                ActionKind.Reroll => "Relancer la boutique : rien d'assez utile au plan",
                ActionKind.Skip => "Passer la boutique",
                ActionKind.Ban => "Bannir un Tox de la boutique",
                _ => null,
            };
        }

        var best = -1;
        for (var i = 0; i < options.Count; i++)
            if (playable[i] && (best < 0 || scores[i] > scores[best])) best = i;
        if (best < 0)
        {
            _h.ClearPlan();
            LastReason = "Aucun coup n'aide le plan : fin du tour.";
            return null;
        }
        LastReason = reasons[best];
        return _h.Commit(options, r, best);
    }

    private static string Trim(string s) => s.TrimEnd('.', ' ');

    public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets) =>
        _h.ChooseTarget(duel, caster, ability, targets);

    public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) =>
        _h.ChooseOption(duel, caster, ability, options);

    public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) =>
        _h.ChooseAmong(duel, card, kind, options);
}

/// <summary>Joueurs du simulateur, plus ceux des moteurs (« raisonne » : planificateur raisonné, phase R3).</summary>
public static class EnginePlayers
{
    public static Func<ulong, IDuelPlayer>? Factory(string name) => name.ToLowerInvariant() switch
    {
        "raisonne" or "raisonné" or "reasoned" => seed => new ReasonedPlayer(seed),
        _ when name.StartsWith("raisonne:", StringComparison.OrdinalIgnoreCase) => Parse(name["raisonne:".Length..]),
        // Phase R4 (D-114) : recherche guidée avec le plan de jeu.
        _ when name.StartsWith("guide-plan:", StringComparison.OrdinalIgnoreCase) => PlanGuided.Factory(name["guide-plan:".Length..]),
        // Étape 3 (P-034) : achats des Tox clés de l'idée de victoire, le reste par le joueur de base (« idee:politique:… »).
        _ when name.StartsWith("ancre:", StringComparison.OrdinalIgnoreCase) => AnchoredAdvisor.Factory(name["ancre:".Length..]),
        // Étape 6 B (D-118) : recherche guidée avec le plan et le carnet d'astuces de l'utilisateur.
        _ when name.StartsWith("astuces:", StringComparison.OrdinalIgnoreCase) => TipAdvisor.Factory(name["astuces:".Length..]),
        _ when name.StartsWith("idee:", StringComparison.OrdinalIgnoreCase)
            => Factory(name["idee:".Length..]) is { } inner ? seed => new KeyToxPlayer(inner(seed)) : null,
        _ => PlayerCatalog.Factory(name),
    };

    /// <summary>« raisonne:tox=1;cible=40 » : réglages d'essai.</summary>
    private static Func<ulong, IDuelPlayer> Parse(string spec)
    {
        var s = ReasonedSettings.Default;
        foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=');
            var v = double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture);
            s = kv[0] switch { "tox" => s with { ToxWeight = v }, "cible" => s with { TargetWeight = v }, _ => throw new ArgumentException("Réglage inconnu : " + kv[0]) };
        }
        return seed => new ReasonedPlayer(seed, s);
    }
}
