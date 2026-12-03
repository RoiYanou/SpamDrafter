using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Planning;

/// <summary>Un schéma du carnet présent dans la situation : son numéro, l'action proposée (ou null) et une phrase lisible.</summary>
public sealed record TipHit(string Id, DuelAction? Action, string Text);

/// <summary>
/// Étape 6 B (D-118) : carnet d'astuces de l'utilisateur, réécrites en <b>schémas généraux</b> (docs/rapports/ETAPE6B_CARNET.md,
/// validés le 30/11/2026). Tout est lu dans les données des capacités et des Tox (🃏) : aucune carte, aucun deck n'est nommé (D-108).
/// Un schéma <b>propose</b> une action ; la recherche la compare aux autres, elle n'est jamais imposée.
/// <list type="bullet">
/// <item><b>J1, J2</b> : une carte qui porte le Vengeur attaque d'abord ; une fois ses attaques en recharge, une capacité qui détruit
/// une carte visée fait mourir l'alliée qui sert le moins (jamais le porteur du Vengeur) pour qu'elle récupère ses attaques.</item>
/// <item><b>J3, J4</b> : un bonus (niveaux d'élément, critique, dégâts de base, recharges raccourcies) se joue avant les attaques
/// qu'il renforce, sur l'alliée qui en profite le plus ; un bonus pur n'est jamais donné à une carte adverse.</item>
/// <item><b>B1</b> : relancer la boutique quand un Tox clé manque et qu'on peut encore le payer après la relance.</item>
/// <item><b>B2</b> : ne pas remplacer une pièce de combo (capacité qui détruit une alliée, Vengeur, Cimetière) tant que l'autre
/// pièce est là.</item>
/// </list>
/// </summary>
public static class TipSchemas
{
    /// <summary>🟡 Valeur donnée à une capacité encore prête d'une alliée, pour choisir celle qu'on sacrifie (J2).</summary>
    public const double ReadyAbilityValue = 30;

    private static readonly HashSet<string> DamageClasses =
        ["EffectDamage", "EffectDamageAll", "EffectDamageWithCardElement", "EffectDamageWithElement", "EffectDamageOpponentHPmax", "EffectStealMaxHPWithDamage"];

    /// <summary>Statistiques qui renforcent une attaque : niveaux d'élément (1), critique (25), dégâts critiques (40), dégâts de base (92), dégâts (110).</summary>
    private static readonly HashSet<int> AttackStats = [1, 25, 40, 92, 110];

    // ================================================================ lecture des capacités

    public static bool Damages(SimKnowledge kb, AbilityDef a) => a.Actions.Any(x => kb.Effect(x.Effect) is { } e && DamageClasses.Contains(e.Class));

    /// <summary>La capacité détruit la carte qu'elle vise (🃏 effet de destruction sur une cible choisie).</summary>
    public static bool DestroysTarget(SimKnowledge kb, AbilityDef a) =>
        a.Target == "SelectTarget" && a.Actions.Any(x => kb.Effect(x.Effect)?.Class == "EffectDestroy");

    /// <summary>Ce qu'un lancer donne à une carte : vrai si la carte touchée y gagne (bonus d'attaque, recharge raccourcie).</summary>
    private enum Reach { None, Caster, Target, MySide, OtherSide }

    /// <summary>Effets « bonus » d'un lancer : qui les reçoit, et s'ils renforcent les attaques (stat) ou les recharges.</summary>
    private static IEnumerable<(Reach Reach, bool Good, bool Attack, string? Element, bool Cooldown)> Bonuses(SimKnowledge kb, AbilityDef a)
    {
        // Capacité « au choix » : les bonus de chacune des options (avis de l'utilisateur, 30/11 : un choix de bonus est un bonus).
        var actions = a.Target == "ChoiceSelector"
            ? a.ChainAbilities.Where(kb.HasAbility).SelectMany(id => kb.Ability(id).Actions).ToList()
            : a.Actions;
        foreach (var x in actions)
        {
            if (kb.Effect(x.Effect) is not { } e) continue;
            switch (e.Class)
            {
                case "EffectAddAllStat":
                {
                    var stat = e.Int("StatToModify");
                    var good = stat == 70 ? x.Min < 0 : x.Min > 0;
                    yield return (e.Int("targetToModify") == 10 ? Reach.OtherSide : Reach.MySide, good, AttackStats.Contains(stat), stat == 1 ? x.Element : null, false);
                    break;
                }
                case "EffectAddStat":
                {
                    var stat = e.Int("StatToModify");
                    if (stat is 0 or 100 or 120) { yield return (Reach.None, x.Min > 0, false, null, false); break; }
                    var good = stat is 70 or 75 ? x.Min < 0 : x.Min > 0;
                    yield return (e.Int("targetToModify") == 1 ? Reach.Caster : Reach.Target, good, AttackStats.Contains(stat), null, stat == 75);
                    break;
                }
                case "EffectAddCooldown":
                    yield return (e.Int("targetToModify") == 20 ? Reach.Target : Reach.Caster, x.Min < 0, false, null, true);
                    break;
            }
        }
    }

    /// <summary>Bonus pur : la capacité ne frappe pas et ne fait que du bien à la carte visée (J4 : jamais sur une carte adverse).</summary>
    public static bool PureTargetBonus(SimKnowledge kb, AbilityDef a)
    {
        if (a.Target != "SelectTarget" || Damages(kb, a) || DestroysTarget(kb, a)) return false;
        var b = Bonuses(kb, a).ToList();
        return b.Count > 0 && b.Count == a.Actions.Count && b.All(x => x.Good && x.Reach == Reach.Target);
    }

    // ================================================================ coups refusés (J4, B2)

    public static bool Forbidden(Duel duel, DuelAction action)
    {
        var kb = duel.Knowledge;
        if (action is { Kind: ActionKind.Cast, Cast: { Target: { } t } cast } && t.Owner != cast.Card.Owner && PureTargetBonus(kb, cast.Ability.Def))
            return true;   // J4
        if (action is { Kind: ActionKind.Buy, Card: { } holder, Origin: { } origin })
            return ComboPiece(duel, holder, origin);   // B2
        return false;
    }

    /// <summary>B2 : la place libérée par un achat est-elle une pièce de combo dont l'autre pièce est dans l'équipe ?</summary>
    private static bool ComboPiece(Duel duel, CardState holder, string origin)
    {
        var kb = duel.Knowledge;
        var team = duel.Players[holder.Owner].Board.Where(c => c.IsAlive).ToList();
        var deathTox = team.Any(c => c.HasTox("Vengeur") || c.HasTox("Cimetierre"));
        var sacrifice = team.Any(c => c.Abilities.Any(a => DestroysTarget(kb, a.Def)));
        if (origin.StartsWith("A:", StringComparison.Ordinal))
            return deathTox && holder.Abilities.FirstOrDefault(a => a.Def.Id == origin[2..]) is { } ab && DestroysTarget(kb, ab.Def);
        if (origin.StartsWith("T:", StringComparison.Ordinal) && int.TryParse(origin.AsSpan(2), out var k) && k >= 0 && k < holder.Toxes.Count)
            return sacrifice && holder.Toxes[k].Def.StatusType is "Vengeur" or "Cimetierre";
        return false;
    }

    // ================================================================ actions proposées

    /// <summary>Les schémas présents, chacun avec l'action qu'il propose parmi les actions permises (la plus importante d'abord).</summary>
    public static IReadOnlyList<TipHit> Detect(Duel duel, IReadOnlyList<DuelAction> legal)
    {
        var list = new List<TipHit>();
        if (legal.Count == 0) return list;
        var me = duel.CurrentPlayer;
        // Ordre (avis de l'utilisateur, 30/11) : sacrifice si le Vengeur a déjà frappé, puis les bonus, puis son attaque.
        Vengeur(duel, legal, me, list, attackFirst: false);
        Boosts(duel, legal, me, list);
        Vengeur(duel, legal, me, list, attackFirst: true);
        Protect(duel, legal, me, list);
        Reroll(duel, legal, me, list);
        return list;
    }

    /// <summary>L'action proposée par le schéma le plus important (null = aucun schéma ne propose rien).</summary>
    public static DuelAction? Suggest(Duel duel, IReadOnlyList<DuelAction> legal) => Detect(duel, legal).FirstOrDefault(h => h.Action is not null)?.Action;

    private static void Vengeur(Duel duel, IReadOnlyList<DuelAction> legal, int me, List<TipHit> list, bool attackFirst)
    {
        var kb = duel.Knowledge;
        var avengers = duel.Players[me].Board.Where(c => c.IsAlive && c.HasTox("Vengeur")).ToList();
        if (avengers.Count == 0) return;
        var casts = legal.Where(a => a is { Kind: ActionKind.Cast, Cast: not null }).ToList();
        var sacrifices = casts.Where(a => DestroysTarget(kb, a.Cast!.Ability.Def) && a.Cast.Target is { } t && t.Owner == me && t.IsAlive
                                          && (!avengers.Contains(t) || ComesBack(t))).ToList();
        if (sacrifices.Count == 0) return;
        foreach (var v in avengers)
        {
            var spent = v.Abilities.Any(a => a.CurrentCooldown > 0 && Damages(kb, a.Def));
            var ready = casts.Where(a => ReferenceEquals(a.Cast!.Card, v) && Damages(kb, a.Cast.Ability.Def)).ToList();
            if (ready.Count > 0)
            {
                if (!attackFirst) return;
                list.Add(new TipHit("J1", ready[0], $"{Name(kb, v)} porte le Vengeur et une alliée peut être sacrifiée : attaquer d'abord avec elle"));
                return;
            }
            if (!spent || attackFirst) continue;
            var best = sacrifices.OrderBy(a => Worth(duel, a.Cast!.Target!)).First();
            list.Add(new TipHit("J1", best,
                $"{Name(kb, v)} a attaqué et porte le Vengeur : sacrifier {Name(kb, best.Cast!.Target!)} (l'alliée qui sert le moins) pour qu'elle récupère ses attaques"));
            return;
        }
    }

    /// <summary>J2 : ce que vaut encore une alliée (dégâts et soins par tour, capacités encore prêtes).</summary>
    private static double Worth(Duel duel, CardState c)
    {
        var s = CardSheet.Of(duel.Knowledge, c);
        var worth = s.DamagePerTurn + s.HealPerTurn + ReadyAbilityValue * c.Abilities.Count(a => a.CurrentCooldown <= 0);
        // Avis de l'utilisateur (30/11) : la carte qui revient à la vie (Phénix) ou qui déclenche un effet en mourant est le meilleur sacrifice.
        if (ComesBack(c)) worth -= 10_000;
        else if (c.Talents.Any(t => t.Def.Trigger == "OnDeath")) worth -= 5_000;
        return worth;
    }

    /// <summary>🃏 La carte reviendra à la vie si elle meurt (Tox Phénix ou Plume de Phénix).</summary>
    private static bool ComesBack(CardState c) => c.HasTox("Phoenix") || c.HasTox("PlumePhoenix");

    private static void Boosts(Duel duel, IReadOnlyList<DuelAction> legal, int me, List<TipHit> list)
    {
        var best = BoostChoices(duel, legal).FirstOrDefault();
        if (best.Action is not null) list.Add(new TipHit("J3", best.Action, best.Text));
    }

    /// <summary>
    /// J3, J4 : les bonus à jouer avant une attaque prête ce tour, du meilleur au moins bon. Le gain est la force (dégâts par tour)
    /// de l'alliée renforcée ; à gain égal, un bonus pur passe avant une attaque qui donne aussi un bonus. Un bonus qui touche aussi
    /// les cartes adverses (tout le terrain) n'est pas proposé ici (J5 : seulement au tour du coup décisif).
    /// </summary>
    public static List<(DuelAction Action, double Gain, string Text)> BoostChoices(Duel duel, IReadOnlyList<DuelAction> legal)
    {
        var kb = duel.Knowledge;
        var me = duel.CurrentPlayer;
        var result = new List<(DuelAction Action, double Gain, double Order, string Text)>();
        var casts = legal.Where(a => a is { Kind: ActionKind.Cast, Cast: not null } && a.Cast!.Card.Owner == me).ToList();
        if (casts.Count < 2) return [];
        // Attaques prêtes ce tour : (carte, capacité).
        var attacks = casts.Where(a => Damages(kb, a.Cast!.Ability.Def)).Select(a => (a.Cast!.Card, a.Cast.Ability)).Distinct().ToList();
        foreach (var b in casts)
        {
            var cast = b.Cast!;
            var def = cast.Ability.Def;
            var bonuses = Bonuses(kb, def).Where(x => x.Good).ToList();
            if (bonuses.Count == 0) continue;
            if (def.Target == "AllCardsBoard" && !def.ConditionsTarget.Contains("is_ally") && bonuses.Any(x => x.Reach == Reach.Target)) continue;
            var gain = 0.0;
            CardState? helped = null;
            foreach (var (card, ability) in attacks)
            {
                if (ReferenceEquals(card, cast.Card) && ReferenceEquals(ability, cast.Ability)) continue;
                if (!bonuses.Any(x => x.Attack && Touches(x.Reach, cast, card, me) && (x.Element is null || CardSheet.Of(kb, card).LevelsUsed.Contains(x.Element)))) continue;
                var g = CardSheet.Of(kb, card).DamagePerTurn;
                if (g > gain) { gain = g; helped = card; }
            }
            // Recharges raccourcies (Temporalité) sur l'alliée dont la plus forte attaque attend.
            if (bonuses.Any(x => x.Cooldown && x.Reach == Reach.Target) && cast.Target is { } t && t.Owner == me
                && t.Abilities.Any(a => a.CurrentCooldown > 0 && Damages(kb, a.Def)))
            {
                var g = CardSheet.Of(kb, t).DamagePerTurn;
                if (g > gain) { gain = g; helped = t; }
            }
            if (helped is null) continue;
            var pure = !Damages(kb, def);
            // Départage de la cible quand le bonus ne dépend pas d'elle : soin sur l'alliée la plus blessée, coup sur l'adversaire le plus faible.
            var order = (pure ? 1 : 0) + TargetPreference(kb, cast, me) * 1e-3;
            result.Add((b, gain, order, $"{Name(kb, cast.Card)} : « {def.Id} » d'abord, pour renforcer {Name(kb, helped)}"));
        }
        return result.OrderByDescending(x => x.Gain).ThenByDescending(x => x.Order).Select(x => (x.Action, x.Gain, x.Text)).ToList();
    }

    /// <summary>Entre 0 et 1 : soin → alliée la plus blessée ; bonus → alliée la plus forte ; attaque → adversaire le plus bas en PV.</summary>
    private static double TargetPreference(SimKnowledge kb, CastOption cast, int me)
    {
        if (cast.Target is not { } t) return 0.5;
        var heals = cast.Ability.Def.Actions.Any(x => kb.Effect(x.Effect)?.Class is { } c && c.StartsWith("EffectHeal", StringComparison.Ordinal));
        if (t.Owner == me)
            return heals ? Math.Clamp((double)t.Damage / Math.Max(1, t.HpMax), 0, 1) : Math.Clamp(CardSheet.Of(kb, t).DamagePerTurn / 1000, 0, 1);
        return 1 - Math.Clamp((double)t.Hp / Math.Max(1, t.HpMax), 0, 1);
    }

    /// <summary>Le bonus touche-t-il cette carte de mon camp ?</summary>
    private static bool Touches(Reach reach, CastOption cast, CardState card, int me) => reach switch
    {
        Reach.MySide => card.Owner == me,
        Reach.Caster => ReferenceEquals(card, cast.Card),
        Reach.Target => cast.Target is { } t ? ReferenceEquals(card, t) : cast.Ability.Def.Target is "AllCardsBoard" && card.Owner == me,
        _ => false,
    };

    /// <summary>
    /// B4 (avis de l'utilisateur sur la Tisseuse, 30/11 et 01/12) : contre un adversaire qui détruit d'un coup ou ampute les PV
    /// (🔒 la destruction épargne Ténacité et Immunité), acheter Ténacité ou Immunité pour sa carte la plus forte qui ne l'a pas.
    /// </summary>
    private static void Protect(Duel duel, IReadOnlyList<DuelAction> legal, int me, List<TipHit> list)
    {
        var kb = duel.Knowledge;
        var buys = legal.Where(a => a is { Kind: ActionKind.Buy, Item.StatusType: "Tenacite" or "ImunityStatus", Card: not null }
                                    && !(a.Origin?.StartsWith("A:", StringComparison.Ordinal) ?? false)).ToList();
        if (buys.Count == 0) return;
        var threat = duel.Players[1 - me].Board.Where(c => c.IsAlive).Select(c => CardSheet.Of(kb, c))
            .FirstOrDefault(s => s.DestroysPerTurn > 0 || s.HpCutPerTurn > 0);
        if (threat is null) return;
        var best = buys.Where(a => !a.Card!.HasTox("Tenacite") && !a.Card.HasTox("ImunityStatus"))
            .OrderByDescending(a => CardSheet.Of(kb, a.Card!).DamagePerTurn).ThenBy(a => a.Origin is null ? 0 : 1).FirstOrDefault();
        if (best is null) return;
        list.Add(new TipHit("B4", best, $"l'adversaire détruit d'un coup : acheter {best.Item!.AssetName} pour {Name(kb, best.Card!)}"));
    }

    private static void Reroll(Duel duel, IReadOnlyList<DuelAction> legal, int me, List<TipHit> list)
    {
        var reroll = legal.FirstOrDefault(a => a.Kind == ActionKind.Reroll);
        if (reroll is null) return;
        var kb = duel.Knowledge;
        var missing = KeyTox.For(duel, me).Where(k => !k.Card.HasTox(k.Type)).ToList();
        if (missing.Count == 0) return;
        if (legal.Any(a => a is { Kind: ActionKind.Buy, Item: { } item, Card: { } card } && missing.Any(k => k.Type == item.StatusType && ReferenceEquals(k.Card, card))))
            return;   // le Tox clé est déjà proposé : l'acheter, pas relancer
        var p = duel.Players[me];
        var cheapest = kb.AllTox.Where(t => t.ShopPool is not null && missing.Any(k => k.Type == t.StatusType)).Select(t => t.Cost).DefaultIfEmpty(int.MaxValue).Min();
        if (p.Spamtons - duel.RerollPrice(p) < cheapest) return;
        var names = string.Join(", ", missing.Select(k => k.Type).Distinct());
        list.Add(new TipHit("B1", reroll, $"{p.Spamtons} Spamtons et un Tox clé manque ({names}) : relancer la boutique"));
    }

    private static string Name(SimKnowledge kb, CardState c) => kb.CardName(c.Def);
}

/// <summary>
/// Étape 6 B : recherche guidée avec le plan (R4) et le carnet d'astuces. Le schéma le plus important propose son action à la racine
/// (étudiée même si la politique l'écarte) ; dans les suites imaginées à partir de cette action, le reste du tour suit les schémas
/// tant qu'ils proposent quelque chose (un tour complet). Les coups refusés par le carnet (J4, B2) ne sont jamais étudiés.
/// Spécification : « astuces:fichier.bin;sims=48 ».
/// </summary>
public sealed class TipAdvisor : ISearchAdvisor
{
    private readonly PlanAdvisor _plan = new();

    public bool Forbidden(Duel duel, DuelAction action) => _plan.Forbidden(duel, action) || TipSchemas.Forbidden(duel, action);
    public double LeafBonus(Duel duel, int me) => _plan.LeafBonus(duel, me);
    public DuelAction? Suggest(Duel duel, IReadOnlyList<DuelAction> legal) => TipSchemas.Suggest(duel, legal);

    public static Func<ulong, IDuelPlayer> Factory(string spec)
    {
        var parts = spec.Trim('"').Split(';');
        var policy = SpamDrafter.Simulator.Learning.PolicyNetwork.Load(parts[0]);
        var settings = GuidedSettings.Parse(parts.Skip(1));
        return seed => new GuidedPlayer(seed, policy, settings, new TipAdvisor());
    }
}
