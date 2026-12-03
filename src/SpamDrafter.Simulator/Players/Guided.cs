using System.Globalization;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Simulator.Players;

/// <summary>Réglages de la recherche guidée (réglages de l'IA, pas du jeu).</summary>
public sealed record GuidedSettings
{
    /// <summary>Nombre de choix étudiés à la racine (les plus probables selon la politique).</summary>
    public int TopK { get; init; } = 6;
    /// <summary>Un choix moins probable que cela n'est pas étudié (sauf le premier).</summary>
    public double MinPrior { get; init; } = 0.01;
    /// <summary>Temps de réflexion : nombre de suites imaginées par décision.</summary>
    public int Simulations { get; init; } = 48;
    /// <summary>Décisions suivantes explorées en arbre (0 = seulement la racine ; au-delà, la politique joue la suite).</summary>
    public int Depth { get; init; } = 0;
    /// <summary>Nombre de tours adverses imaginés (1 = jusqu'au début de mon prochain tour).</summary>
    public int Horizon { get; init; } = 1;
    /// <summary>
    /// Confiance dans la politique : on choisit le plus grand « chance de gagner imaginée + PriorWeight × ln(probabilité) ».
    /// 0 = seules les suites imaginées comptent.
    /// </summary>
    public double PriorWeight { get; init; } = 0.01;
    /// <summary>Exploration dans l'arbre (formule PUCT).</summary>
    public double Exploration { get; init; } = 1.0;
    /// <summary>Échelle qui change la note de position en chance de gagner : 1 / (1 + e^(−note / échelle)).</summary>
    /// <remarks>1 303 mesuré sur 4 000 parties de la recherche (SPAM 1.31, commande <c>--caler-note</c>).</remarks>
    public double Scale { get; init; } = 1300;
    /// <summary>Les suites imaginées sont jouées par la politique rapide (écrite à la main) au lieu de la politique apprise.</summary>
    public bool FastRollouts { get; init; }
    /// <summary>
    /// Exploration (0 à 1) : part des décisions où un choix de plus, tiré au hasard parmi ceux que la politique écarte, est étudié.
    /// Pour la collecte de la boucle d'apprentissage seulement : sans elle, un bon coup que la politique croit mauvais ne serait
    /// jamais essayé, donc jamais appris. 0 pour jouer au mieux.
    /// </summary>
    public double Explore { get; init; }
    /// <summary>
    /// Étape 3 (P-034), recherche <b>ancrée</b> : marge de chance de gagner qu'un autre choix doit avoir sur le coup « sensé » proposé
    /// par le plan (<see cref="ISearchAdvisor.Prefer"/>, à défaut le premier choix de la politique) pour être joué à sa place.
    /// 0 = pas d'ancre (recherche guidée habituelle).
    /// </summary>
    public double AnchorMargin { get; init; }

    public static GuidedSettings Default { get; } = new();

    /// <summary>Réglages écrits « clé=valeur » séparés par « ; » : sims, topk, min, prof, tours, conf, expl, echelle, explo, suite (politique ou rapide).</summary>
    public static GuidedSettings Parse(IEnumerable<string> parts)
    {
        var s = Default;
        foreach (var part in parts)
        {
            var cut = part.IndexOf('=');
            if (cut <= 0) throw new ArgumentException($"Réglage illisible : {part}.");
            var (key, v) = (part[..cut].Trim().ToLowerInvariant(), part[(cut + 1)..].Trim());
            double D() => double.Parse(v, CultureInfo.InvariantCulture);
            int I() => int.Parse(v, CultureInfo.InvariantCulture);
            s = key switch
            {
                "sims" => s with { Simulations = I() },
                "topk" => s with { TopK = I() },
                "min" => s with { MinPrior = D() },
                "prof" => s with { Depth = I() },
                "tours" => s with { Horizon = I() },
                "conf" => s with { PriorWeight = D() },
                "expl" => s with { Exploration = D() },
                "echelle" => s with { Scale = D() },
                "explo" => s with { Explore = D() },
                "ancre" => s with { AnchorMargin = D() },
                "suite" => s with { FastRollouts = v == "rapide" ? true : v == "politique" ? false : throw new ArgumentException($"Suite inconnue : {v}.") },
                _ => throw new ArgumentException($"Réglage inconnu : {key}."),
            };
        }
        return s;
    }
}

/// <summary>
/// Phase R4 (D-114) : conseils d'un plan de jeu à la recherche guidée (fournis par les moteurs, qui connaissent les fiches des cartes).
/// </summary>
public interface ISearchAdvisor
{
    /// <summary>Coup que le plan refuse (achat sans effet possible ou nuisible) : ni étudié, ni joué dans les suites imaginées.</summary>
    bool Forbidden(Duel duel, DuelAction action);
    /// <summary>Correction de la note de fin de suite (même échelle que <see cref="Evaluator.Score"/>), du point de vue de <paramref name="me"/>.</summary>
    double LeafBonus(Duel duel, int me);
    /// <summary>Étape 3 : coup que le plan joue d'office s'il est permis (achat d'un Tox clé), dans les suites imaginées et comme
    /// ancre à la racine ; null = rien à imposer.</summary>
    DuelAction? Prefer(Duel duel, IReadOnlyList<DuelAction> legal) => null;
    /// <summary>Étape 6 B : action proposée par le carnet d'astuces (jamais imposée) : étudiée à la racine, et suivie pour le reste du
    /// tour dans les suites qui partent d'elle ; null = rien à proposer.</summary>
    DuelAction? Suggest(Duel duel, IReadOnlyList<DuelAction> legal) => null;
}

/// <summary>
/// Grand Joueur par <b>recherche guidée</b> (phase 18, lot D, D-102). La politique apprise propose les choix les plus prometteurs ;
/// pour chacun, le joueur imagine plusieurs suites (la politique joue les deux camps) jusqu'au début d'un de ses prochains tours,
/// juge la position avec la note écrite à la main (changée en chance de gagner) et garde le meilleur choix.
/// <list type="bullet">
/// <item>Le temps de réflexion est partagé par <b>moitiés successives</b> : à chaque manche, les moins bons choix sont abandonnés.</item>
/// <item><b>Hasard</b> : chaque suite a sa graine ; tous les choix sont comparés sur les mêmes graines. L'arbre est rangé par
/// suite d'actions, pas par résultat : chaque passage rejoue les dés (ratés, critiques, boutique).</item>
/// <item><b>Fumée</b> : les cartes cachées sont rangées au hasard dans chaque suite ; les viser est un seul choix.</item>
/// </list>
/// </summary>
public sealed class GuidedPlayer : IDuelPlayer, IStudyReporter
{
    /// <summary>Choix étudiés à la dernière décision (null : un seul choix retenu, rien n'a été cherché).</summary>
    public IReadOnlyList<StudiedChoice>? LastStudied { get; private set; }

    private readonly PolicyNetwork _policy;
    private readonly GuidedSettings _s;
    private readonly Rng _rng;
    private readonly HeuristicPlayer _h;
    private readonly ISearchAdvisor? _advisor;

    /// <param name="advisor">Phase R4 : plan de jeu qui écarte les coups absurdes et corrige la note des fins de suites (null = sans plan).</param>
    public GuidedPlayer(ulong seed, PolicyNetwork policy, GuidedSettings? settings = null, ISearchAdvisor? advisor = null)
    {
        _advisor = advisor;
        _policy = policy;
        _s = settings ?? GuidedSettings.Default;
        _rng = new Rng(seed);
        _h = new HeuristicPlayer(seed ^ 0x2545F4914F6CDD1DUL);
    }

    /// <summary>Un choix étudié à la racine.</summary>
    internal sealed class Candidate(PolicyMove move, HeuristicPlayer.Plan? plan, int[] committed)
    {
        public PolicyMove Move { get; } = move;
        public HeuristicPlayer.Plan? Plan { get; } = plan;
        public int[] Committed { get; } = committed;
        public Node Node { get; } = new();
        public double Sum;
        public int Visits;
        public double Mean => Visits == 0 ? 0 : Sum / Visits;
        /// <summary>Proposé par le carnet : ses suites finissent le tour en suivant le carnet.</summary>
        public bool Tip { get; set; }
    }

    /// <summary>Nœud de l'arbre : statistiques par choix (valeurs du point de vue de celui qui décide).</summary>
    internal sealed class Node
    {
        public int Visits;
        public Dictionary<string, Edge>? Edges;
    }

    internal sealed class Edge { public int Visits; public double Sum; public readonly Node Node = new(); }

    public DuelAction? Choose(Duel duel, IReadOnlyList<DuelAction> options)
    {
        _h.ClearPlan();
        LastStudied = null;
        if (options.Count == 0) return null;
        var best = Search(duel, options);
        if (best.Move.IsEndTurn) return null;
        var k = best.Committed.Length == 1 ? best.Committed[0] : best.Committed[_rng.Next(0, best.Committed.Length)];
        _h.SetPlan(best.Plan);
        return options[k];
    }

    /// <summary>Choix retenu pour cette décision, avec ce que la recherche en pense (réutilisé par les tests et l'itération experte).</summary>
    internal Candidate Search(Duel duel, IReadOnlyList<DuelAction> options)
    {
        var me = duel.CurrentPlayer;
        var ranked = Allowed(duel, options, PolicyMoves.Rank(_policy, duel, options));
        var floor = Math.Log(_s.MinPrior);
        var kept = ranked.Where((m, i) => i == 0 || (i < _s.TopK && m.LogProb >= floor)).ToList();
        if (_s.Explore > 0 && _rng.NextDouble() < _s.Explore)
        {
            var others = ranked.Except(kept).ToList();
            if (others.Count > 0) kept.Add(others[_rng.Next(0, others.Count)]);
        }
        // Réponse à la 1ʳᵉ question d'un lancer : essayée un coup à l'avance (pas pour une cible cachée : elle la trahirait).
        // Ancre : le coup sensé du plan (ou le premier de la politique) est toujours étudié.
        PolicyMove? anchorMove = null;
        if (_s.AnchorMargin > 0)
        {
            var prefer = _advisor?.Prefer(duel, options);
            var k0 = prefer is null ? -1 : IndexOf(options, prefer);
            anchorMove = k0 < 0 ? ranked[0] : ranked.FirstOrDefault(m => m.Options.Contains(k0)) ?? new PolicyMove([k0], 0);
            if (!kept.Contains(anchorMove)) kept.Insert(0, anchorMove);
        }
        // Carnet d'astuces : l'action proposée est étudiée, avec la suite du tour selon le carnet.
        PolicyMove? tipMove = null;
        if (_advisor?.Suggest(duel, options) is { } tip && IndexOf(options, tip) is var kt and >= 0)
        {
            tipMove = ranked.FirstOrDefault(m => m.Options.Contains(kt)) ?? new PolicyMove([kt], 0);
            if (!kept.Contains(tipMove)) kept.Add(tipMove);
        }
        var live = kept.Select(m => new Candidate(m, m.IsEndTurn || m.Hidden ? null : _h.PlanFor(duel, options[m.Options[0]], me), m.Options)
            { Tip = ReferenceEquals(m, tipMove) }).ToList();
        LastStudied = null;
        if (live.Count == 1) return live[0];
        var all = live;

        var rounds = (int)Math.Ceiling(Math.Log2(live.Count));
        var seeds = new List<ulong>();
        for (var round = 0; round < rounds; round++)
        {
            var each = Math.Max(1, _s.Simulations / (rounds * live.Count));
            foreach (var c in live)
                for (var v = 0; v < each; v++)
                {
                    if (c.Visits >= seeds.Count) seeds.Add(_rng.NextULong());
                    c.Sum += Simulate(duel, options, c, me, seeds[c.Visits]);
                    c.Visits++;
                }
            live = live.OrderByDescending(Value).Take((live.Count + 1) / 2).ToList();   // tri stable : à égalité, l'ordre de la politique
        }
        LastStudied = all.Select(c => new StudiedChoice(c.Move.IsEndTurn ? PolicyJournal.EndTurn : c.Move.Options[0], c.Visits, c.Mean, c.Move.LogProb)).ToList();
        // Recherche ancrée : on ne quitte le coup sensé que pour un gain net.
        if (anchorMove is not null && all.FirstOrDefault(c => ReferenceEquals(c.Move, anchorMove)) is { } anchor
            && !ReferenceEquals(live[0], anchor) && live[0].Mean - anchor.Mean < _s.AnchorMargin)
            return anchor;
        return live[0];
    }

    private static int IndexOf(IReadOnlyList<DuelAction> options, DuelAction a)
    {
        for (var i = 0; i < options.Count; i++) if (ReferenceEquals(options[i], a) || options[i] == a) return i;
        return -1;
    }

    /// <summary>Coups de la politique sans ceux que le plan refuse (« finir le tour » est toujours permis).</summary>
    private IReadOnlyList<PolicyMove> Allowed(Duel duel, IReadOnlyList<DuelAction> legal, IReadOnlyList<PolicyMove> ranked)
    {
        if (_advisor is null) return ranked;
        var kept = ranked.Where(m => m.IsEndTurn || !_advisor.Forbidden(duel, legal[m.Options[0]])).ToList();
        return kept.Count > 0 ? kept : ranked;
    }

    /// <summary>L'avis de la politique est borné : un choix exploré est jugé surtout sur ses suites, pas sur l'avis qui l'écarte.</summary>
    private double Value(Candidate c) => c.Mean + _s.PriorWeight * Math.Max(c.Move.LogProb, Math.Log(_s.MinPrior));

    /// <summary>Une suite imaginée à partir d'un choix de la racine ; renvoie ma chance de gagner estimée à la fin.</summary>
    private double Simulate(Duel duel, IReadOnlyList<DuelAction> options, Candidate c, int me, ulong seed)
    {
        var copy = duel.Clone(reseed: seed);
        var rng = new Rng(seed ^ 0x9E3779B97F4A7C15UL);
        copy.ShuffleHidden(me, rng);
        var rules = new RuleDecider(seed ^ 0x5DEECE66DUL);
        copy.Deciders[0] = copy.Deciders[1] = rules;
        var start = duel.CurrentPlayer;
        var turns = 0;                       // fins de tour imaginées : 2 par tour adverse joué, la dernière rend la main
        var stop = 2 * _s.Horizon;
        if (c.Move.IsEndTurn) { copy.EndTurn(); turns++; }
        else
        {
            var k = c.Move.Options.Length == 1 ? c.Move.Options[0] : c.Move.Options[rng.Next(0, c.Move.Options.Length)];
            if (c.Plan is { } plan) copy.Deciders[me] = new AnswerOnce(rules, plan, me, rng);
            copy.Apply(copy.Resolve(duel.RefOf(options[k])));
            copy.Deciders[me] = rules;
            // Proposé par le carnet : le reste du tour suit le carnet tant qu'il propose une action (un tour complet).
            for (var step = 0; c.Tip && step < 8 && copy.Phase == DuelPhase.Main && copy.CurrentPlayer == me; step++)
            {
                if (_advisor!.Suggest(copy, copy.LegalActions()) is not { } next) break;
                copy.Apply(next);
            }
        }

        // Arbre : mes décisions (et celles de l'adversaire) tant que la profondeur le permet.
        var path = new List<(Node Node, Edge Edge, int Player)>();
        var node = c.Node;
        var depth = 0;
        var actions = 0;
        while (copy.Phase == DuelPhase.Main && turns < stop && depth < _s.Depth)
        {
            node.Visits++;
            if (node.Edges is null && node.Visits == 1) { node.Edges = new(); break; }   // nouveau nœud : la politique joue la suite
            var edge = Select(copy, node, rng, out var action);
            path.Add((node, edge, copy.CurrentPlayer));
            node = edge.Node;
            depth++;
            Play(copy, action, ref turns, ref actions);
        }

        // Suite jouée par la politique (apprise ou rapide) pour les deux camps.
        var fast = _s.FastRollouts ? new FastPlayer(rules) : null;
        while (copy.Phase == DuelPhase.Main && turns < stop)
        {
            DuelAction? action = null;
            if (actions < 60)
            {
                var legal = copy.LegalActions();
                if (legal.Count > 0) action = fast is not null ? fast.Choose(copy, legal) : Greedy(copy, legal, rng);
            }
            Play(copy, action, ref turns, ref actions);
        }

        var value = WinChance(copy, start);
        foreach (var (_, edge, player) in path)
        {
            edge.Visits++;
            edge.Sum += player == start ? value : 1 - value;
        }
        return value;
    }

    private static void Play(Duel copy, DuelAction? action, ref int turns, ref int actions)
    {
        if (action is null) { copy.EndTurn(); turns++; actions = 0; }
        else { copy.Apply(action); actions++; }
    }

    private DuelAction? Greedy(Duel copy, IReadOnlyList<DuelAction> legal, Rng rng)
    {
        if (_advisor?.Prefer(copy, legal) is { } forced) return forced;
        var ranked = PolicyMoves.Rank(_policy, copy, legal);
        var m = ranked[0];
        if (_advisor is not null)
            foreach (var r in ranked)
                if (r.IsEndTurn || !_advisor.Forbidden(copy, legal[r.Options[0]])) { m = r; break; }
        return m.IsEndTurn ? null : legal[m.Options.Length == 1 ? m.Options[0] : m.Options[rng.Next(0, m.Options.Length)]];
    }

    /// <summary>Choix à explorer dans un nœud (formule PUCT). L'état varie d'un passage à l'autre : les choix sont retrouvés par leur nom.</summary>
    private Edge Select(Duel copy, Node node, Rng rng, out DuelAction? action)
    {
        var legal = copy.LegalActions();
        var moves = legal.Count == 0 ? [new PolicyMove([], 0)] : Allowed(copy, legal, PolicyMoves.Rank(_policy, copy, legal));
        var edges = node.Edges ??= new();
        double sum = 0; var visits = 0;
        foreach (var e in edges.Values) { sum += e.Sum; visits += e.Visits; }
        var unseen = visits == 0 ? 0.5 : sum / visits;      // choix jamais essayé : la moyenne du nœud
        var root = Math.Sqrt(visits + 1);
        PolicyMove? best = null; var bestKey = ""; var bestScore = double.NegativeInfinity;
        foreach (var m in moves.Take(Math.Max(1, _s.TopK)))
        {
            var key = Key(copy, legal, m);
            var known = edges.TryGetValue(key, out var e);
            var q = known && e!.Visits > 0 ? e.Sum / e.Visits : unseen;
            var score = q + _s.Exploration * Math.Exp(m.LogProb) * root / (1 + (known ? e!.Visits : 0));
            if (score > bestScore) { bestScore = score; best = m; bestKey = key; }
        }
        if (!edges.TryGetValue(bestKey, out var edge)) edges[bestKey] = edge = new Edge();
        action = best!.IsEndTurn ? null : legal[best.Options.Length == 1 ? best.Options[0] : best.Options[rng.Next(0, best.Options.Length)]];
        return edge;
    }

    private static string Key(Duel copy, IReadOnlyList<DuelAction> legal, PolicyMove m)
    {
        if (m.IsEndTurn) return "fin";
        var r = copy.RefOf(legal[m.Options[0]]);
        return $"{(int)r.Kind}/{r.CardUid}/{r.AbilityIndex}/{(m.Hidden ? "?" : r.TargetUid)}/{r.ItemUuid}/{r.Origin}";
    }

    private double WinChance(Duel copy, int me)
    {
        if (copy.Phase == DuelPhase.Ended) return copy.Winner == me ? 1 : copy.Winner == 1 - me ? 0 : 0.5;
        var score = Evaluator.Score(copy, me, _h.WeightsFor(copy.Knowledge)) + (_advisor?.LeafBonus(copy, me) ?? 0);
        return 1 / (1 + Math.Exp(-score / _s.Scale));
    }

    /// <summary>Répond à la 1ʳᵉ question d'un lancer comme prévu, puis suit les règles simples.</summary>
    private sealed class AnswerOnce(RuleDecider rules, HeuristicPlayer.Plan plan, int me, Rng rng) : IDuelDecider
    {
        private bool _used;

        private int? Take(int count)
        {
            if (_used) return null;
            _used = true;
            return plan.Index < count ? plan.Index : null;
        }

        public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets)
        {
            if (Take(targets.Count) is not { } k) return rules.ChooseTarget(duel, caster, ability, targets);
            if (!plan.Hidden) return targets[k];
            var hidden = targets.Where(t => t.Owner != me && t.IsSmokeHidden).ToList();
            return hidden.Count > 0 ? hidden[rng.Next(0, hidden.Count)] : rules.ChooseTarget(duel, caster, ability, targets);
        }

        public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) =>
            Take(options.Count) ?? rules.ChooseOption(duel, caster, ability, options);

        public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) =>
            Take(options.Count) ?? rules.ChooseAmong(duel, card, kind, options);
    }

    public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets) =>
        _h.ChooseTarget(duel, caster, ability, targets);

    public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) =>
        _h.ChooseOption(duel, caster, ability, options);

    public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) =>
        _h.ChooseAmong(duel, card, kind, options);
}
