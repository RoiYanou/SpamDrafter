using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Planning;

/// <summary>Un Tox clé pour l'idée de victoire : sa sorte, la carte qui doit le porter, sa priorité (plus = d'abord).</summary>
public sealed record KeyToxTarget(string Type, CardState Card, double Priority, string Reason);

/// <summary>
/// Étape 3 (plan P-034) : les Tox qui servent l'idée de victoire d'un camp, calculés depuis l'état des cartes (fiches R2 et données
/// des capacités). Rien n'est écrit pour une carte (D-108) : seulement des notions générales.
/// <list type="bullet">
/// <item><b>Poison</b> : sur la carte qui pose le plus de coups par tour (coups de la capacité, échos compris, × cibles ÷ recharge).</item>
/// <item><b>Multiplicateur</b> : sur la carte qui frappe le plus, si ses dégâts vivent des niveaux d'élément que l'équipe produit.</item>
/// <item><b>Soin primitif, Immunité</b> : sur une carte qui grandit par ses PV max (le poison la contre).</item>
/// <item><b>Reset</b> : sur une carte qui élimine ou ampute, ou dont la grosse attaque a une longue recharge.</item>
/// <item><b>Vengeur</b> : sur une carte à grosse attaque de longue recharge.</item>
/// <item><b>Cimetière</b> : si les cartes qui frappent utilisent plusieurs éléments.</item>
/// </list>
/// </summary>
public static class KeyTox
{
    /// <summary>🟡 Poses de poison par tour à partir desquelles le Poison est un Tox clé.</summary>
    public const double PoisonPerTurn = 1.5;
    /// <summary>🟡 Grosse attaque : au moins ce montant de base…</summary>
    public const double BigHit = 60;
    /// <summary>🟡 …avec au moins cette recharge.</summary>
    public const int LongCooldown = 5;

    public static IReadOnlyList<KeyToxTarget> For(Duel duel, int player)
    {
        var kb = duel.Knowledge;
        var alive = duel.Players[player].Board.Where(c => c.IsAlive).ToList();
        if (alive.Count == 0) return [];
        var sheets = alive.Select(c => CardSheet.Of(kb, c)).ToList();
        var list = new List<KeyToxTarget>();
        var top = Enumerable.Range(0, alive.Count).OrderByDescending(k => sheets[k].DamagePerTurn).First();

        for (var k = 0; k < alive.Count; k++)
        {
            var c = alive[k];
            var s = sheets[k];
            var hits = HitsPerTurn(kb, c);
            if (hits >= PoisonPerTurn) list.Add(new("Poisoned", c, 2 + hits / 4, $"pose {hits:0.#} coups par tour"));
            if (s.SelfHpGain || s.SelfHpGrowth >= 15)
            {
                list.Add(new("SoinPrimitif", c, 2, "grandit par ses PV max"));
                list.Add(new("ImunityStatus", c, 1.8, "grandit par ses PV max (le poison le contre)"));
            }
            var longStrong = c.Abilities.Any(a => a.Def.Cooldown >= LongCooldown && a.Def.Actions.Any(x => x.Min >= BigHit && kb.Effect(x.Effect)?.Class is "EffectDamage" or "EffectDamageAll"));
            if (s.DestroysPerTurn > 0 || s.HpCutPerTurn > 0 || longStrong) list.Add(new("Reset", c, 2.2, "élimine ou frappe fort avec une longue recharge"));
            if (longStrong) list.Add(new("Vengeur", c, 2.1, "grosse attaque à longue recharge"));
        }

        var t = sheets[top];
        var scaled = t.LevelWeight.Values.Sum();
        if (t.DamagePerTurn > 0 && scaled >= 0.5 * t.DamagePerTurn / (t.HitsAll ? CardSheet.BoardTargets : 1)
            && t.LevelWeight.Keys.Any(el => sheets.Sum(x => x.Generates.GetValueOrDefault(el) + x.Generates.GetValueOrDefault("*") / 6) > 0.5 || el == "*"))
            list.Add(new("Multiplicator", alive[top], 2.3, "ses dégâts vivent des niveaux que l'équipe produit"));
        if (sheets.Where(x => x.Hits).Any(x => x.LevelWeight.ContainsKey("*") || x.LevelWeight.Count >= 3))
            foreach (var c in alive) list.Add(new("Cimetierre", c, 1.5, "les cartes qui frappent utilisent plusieurs éléments"));
        return list;
    }

    /// <summary>Coups portés par tour par la capacité la plus fréquente en coups : actions de dégâts, échos et enchaînements compris
    /// (chaque entrée de la chaîne compte), × cibles d'une attaque de zone, ÷ recharge.</summary>
    public static double HitsPerTurn(SimKnowledge kb, CardState c)
    {
        var best = 0.0;
        foreach (var a in c.Abilities.Select(x => x.Def))
        {
            var lines = Lines(kb, a, 0);
            var targets = a.Target == "AllCardsBoard" ? CardSheet.BoardTargets : 1;
            best = Math.Max(best, lines * targets / (double)Math.Max(1, a.Cooldown));
        }
        return best;
    }

    private static int Lines(SimKnowledge kb, AbilityDef a, int depth)
    {
        var n = a.Actions.Count(x => kb.Effect(x.Effect)?.Class is "EffectDamage" or "EffectDamageAll" or "EffectDamageWithCardElement");
        if (depth < 3)
            foreach (var id in a.ChainAbilities.Concat(a.ComboAbilities))
                if (kb.HasAbility(id)) n += Lines(kb, kb.Ability(id), depth + 1);
        return n;
    }
}

/// <summary>
/// Étape 3 : joueur qui achète les Tox clés de son idée de victoire quand la boutique les propose (sur la bonne carte, à une place
/// libre ou à la place d'un Tox qui n'est pas clé ; jamais à la place d'une capacité), et laisse le joueur de base faire le reste.
/// Spécification : « idee:&lt;joueur de base&gt; » (ex. « idee:politique:C:\…\politique.bin »).
/// </summary>
public sealed class KeyToxPlayer(IDuelPlayer inner) : IDuelPlayer, IStudyReporter
{
    /// <summary>Ce que le joueur de base a étudié pour cette décision (null quand l'achat d'un Tox clé a été fait d'office).</summary>
    public IReadOnlyList<StudiedChoice>? LastStudied { get; private set; }

    public DuelAction? Choose(Duel duel, IReadOnlyList<DuelAction> options)
    {
        if (BestBuy(duel, options) is { } buy) { LastStudied = null; return buy; }
        var choice = inner.Choose(duel, options);
        LastStudied = (inner as IStudyReporter)?.LastStudied;
        return choice;
    }

    /// <summary>L'achat d'un Tox clé à faire parmi les actions permises (null = aucun).</summary>
    public static DuelAction? BestBuy(Duel duel, IReadOnlyList<DuelAction> options)
    {
        var buys = options.Where(o => o is { Kind: ActionKind.Buy, Item: not null, Card: not null }).ToList();
        if (buys.Count > 0)
        {
            var me = buys[0].Card!.Owner;
            var targets = KeyTox.For(duel, me);
            DuelAction? best = null;
            var bestScore = double.MinValue;
            foreach (var b in buys)
            {
                var hit = targets.Where(x => x.Type == b.Item!.StatusType && ReferenceEquals(x.Card, b.Card)).Select(x => x.Priority).DefaultIfEmpty(-1).Max();
                if (hit < 0 || b.Card!.HasTox(b.Item!.StatusType)) continue;
                if (b.Origin is { } o && o.StartsWith("A:", StringComparison.Ordinal)) continue;
                if (b.Origin is { } r && r.StartsWith("T:", StringComparison.Ordinal) && int.TryParse(r.AsSpan(2), out var i)
                    && i >= 0 && i < b.Card.Toxes.Count && targets.Any(x => x.Type == b.Card.Toxes[i].Def.StatusType && ReferenceEquals(x.Card, b.Card))) continue;
                var score = hit + (b.Origin is null ? 0.5 : 0);
                if (score > bestScore) { bestScore = score; best = b; }
            }
            return best;
        }
        return null;
    }

    public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets) => inner.ChooseTarget(duel, caster, ability, targets);
    public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) => inner.ChooseOption(duel, caster, ability, options);
    public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) => inner.ChooseAmong(duel, card, kind, options);
}

/// <summary>
/// Étape 3 : conseiller de la recherche <b>ancrée</b> = le plan R4 (coups absurdes refusés, Tox portés jugés à leur utilité) + les
/// Tox clés : achetés d'office dans les suites imaginées (les deux camps), proposés comme ancre à la racine, et comptés en fin de
/// suite (🟡 <see cref="KeyBonus"/> par Tox clé porté par la bonne carte).
/// Spécification : « ancre:fichier.bin;sims=48;topk=3;ancre=0.03 » (réglages de « guide: », marge d'ancre par défaut 0,03).
/// </summary>
public sealed class AnchoredAdvisor : ISearchAdvisor
{
    /// <summary>🟡 Valeur en fin de suite d'un Tox clé porté par sa carte (échelle de la note de position).</summary>
    public const double KeyBonus = 150;
    private readonly PlanAdvisor _plan = new();

    public bool Forbidden(Duel duel, DuelAction action) => _plan.Forbidden(duel, action);
    public DuelAction? Prefer(Duel duel, IReadOnlyList<DuelAction> legal) => KeyToxPlayer.BestBuy(duel, legal);
    public double LeafBonus(Duel duel, int me) => _plan.LeafBonus(duel, me) + KeyBonus * (Keys(duel, me) - Keys(duel, 1 - me));

    private static int Keys(Duel duel, int player)
    {
        var targets = KeyTox.For(duel, player);
        return duel.Players[player].Board.Where(c => c.IsAlive).Sum(c => c.Toxes.Count(t => targets.Any(x => x.Type == t.Def.StatusType && ReferenceEquals(x.Card, c))));
    }

    public static Func<ulong, IDuelPlayer> Factory(string spec)
    {
        var parts = spec.Trim('"').Split(';');
        var policy = SpamDrafter.Simulator.Learning.PolicyNetwork.Load(parts[0]);
        var settings = GuidedSettings.Parse(parts.Skip(1));
        if (settings.AnchorMargin <= 0) settings = settings with { AnchorMargin = 0.03 };
        return seed => new GuidedPlayer(seed, policy, settings, new AnchoredAdvisor());
    }
}
