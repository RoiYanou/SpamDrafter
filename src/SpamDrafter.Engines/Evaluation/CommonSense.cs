using System.Collections.Concurrent;
using System.Text;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Evaluation;

/// <summary>
/// Phase R1 (D-111) : fautes de bon sens. Contrôles <b>généraux</b>, calculés depuis les règles du simulateur et les données
/// (aucun cas écrit pour une carte, D-108). Chaque sorte dit si elle est sûre (🔒, suit les règles du duel) ou probable (🟡).
/// </summary>
public enum FaultKind
{
    /// <summary>🔒 Cœur d'élément acheté alors qu'aucune carte vivante du joueur ne se sert du niveau de cet élément.</summary>
    UselessHeart,
    /// <summary>🔒 Tox d'attaque (zone, vol de vie, poison, brut, multiplicateur) acheté alors qu'aucune carte vivante ne peut s'en servir.</summary>
    UselessAttackTox,
    /// <summary>🔒 Tox d'attaque posé sur une carte qui ne peut pas s'en servir, alors qu'une autre carte vivante le pouvait.</summary>
    WrongCarrier,
    /// <summary>🔒 Achat qui retire une capacité ou un Tox utile, alors que le même achat pouvait retirer un Tox inutile de la carte.</summary>
    UsefulSlotRemoved,
    /// <summary>🟡 Attaque qui n'élimine rien, alors que la même attaque sur une autre carte adverse visible l'éliminait (mêmes dés).</summary>
    MissedKill,
    /// <summary>🟡 Tour fini alors qu'une attaque sans coût sur l'adversaire était encore possible.</summary>
    EndTurnWithAttack,
}

/// <summary>Une faute trouvée : sorte, joueur (0 ou 1), tour, explication courte.</summary>
public sealed record Fault(FaultKind Kind, int Player, int Round, string Detail);

/// <summary>Contrôles de bon sens sur une décision (phase R1).</summary>
public static class CommonSense
{
    /// <summary>🔒 Tox qui n'agissent que quand leur porteur frappe (Duel.Tox / Duel.Effects : AoE, vol de vie, poison, Brut).</summary>
    public static readonly IReadOnlySet<string> HitTox = new HashSet<string> { "Aoe", "LifeSteal", "Poisoned", "Brut" };

    /// <summary>🔒 Effets de dégâts du simulateur (classes qui appellent le calcul de dégâts puis DamageCard).</summary>
    private static readonly HashSet<string> DamageEffects =
    [
        "EffectDamage", "EffectDamageAll", "EffectDamageCasterHP", "EffectDamageWithCardElement", "EffectDamageOpponentHPmax",
        "EffectDamageOnShield", "EffectStealMaxHPWithDamage",
    ];

    public static string Label(FaultKind k) => k switch
    {
        FaultKind.UselessHeart => "Cœur d'élément inutile",
        FaultKind.UselessAttackTox => "Tox d'attaque inutile",
        FaultKind.WrongCarrier => "Tox d'attaque sur la mauvaise carte",
        FaultKind.UsefulSlotRemoved => "Emplacement utile retiré",
        FaultKind.MissedKill => "Élimination manquée",
        FaultKind.EndTurnWithAttack => "Tour fini avec une attaque possible",
        _ => k.ToString(),
    };

    public static bool Sure(FaultKind k) => k is not (FaultKind.MissedKill or FaultKind.EndTurnWithAttack);

    // ================================================================ ce qu'une carte utilise

    /// <summary>Capacités et talents d'une carte, enchaînements et combinaisons compris.</summary>
    private static IEnumerable<AbilityDef> Walk(SimKnowledge kb, CardState card)
    {
        var seen = new HashSet<string>();
        var stack = new Stack<AbilityDef>(card.Abilities.Select(a => a.Def).Concat(card.Talents.Select(t => t.Def)));
        while (stack.Count > 0)
        {
            var a = stack.Pop();
            if (!seen.Add(a.Id)) continue;
            yield return a;
            foreach (var id in a.ChainAbilities.Concat(a.ComboAbilities))
                if (kb.HasAbility(id)) stack.Push(kb.Ability(id));
        }
    }

    /// <summary>La capacité inflige-t-elle des dégâts (elle-même, sans ses enchaînements) ?</summary>
    public static bool Damages(SimKnowledge kb, AbilityDef a) =>
        a.Actions.Any(act => kb.Effect(act.Effect) is { } e && DamageEffects.Contains(e.Class));

    /// <summary>La carte peut-elle frapper (une capacité ou un talent, enchaînements compris, inflige des dégâts) ?</summary>
    public static bool Hits(SimKnowledge kb, CardState card) => Walk(kb, card).Any(a => Damages(kb, a));

    /// <summary>
    /// 🔒 Éléments dont le <b>niveau</b> sert à la carte, d'après les seuls endroits où le simulateur lit un niveau :
    /// dégâts et soins calculés avec l'élément, PV max augmentés selon l'élément, coûts en niveaux. « * » = élément tiré au hasard
    /// (tout niveau peut servir).
    /// </summary>
    public static HashSet<string> ElementsUsed(SimKnowledge kb, CardState card)
    {
        var used = new HashSet<string>();
        foreach (var a in Walk(kb, card))
        {
            foreach (var cost in a.Costs)
                if (kb.Cost(cost.Cost) is { Class: "CostDataElement" } brick && brick.Link("team") is { } team) used.Add(team);
            foreach (var act in a.Actions)
            {
                if (kb.Effect(act.Effect) is not { } e) continue;
                var any = act.Element ?? "*";
                switch (e.Class)
                {
                    case "EffectDamage":
                        if (e.Bool("mustUseElement") && !e.Bool("useCasterSpamton")) used.Add(any);
                        break;
                    case "EffectDamageWithCardElement":
                        used.Add(card.Element);
                        break;
                    case "EffectDamageAll" or "EffectDamageCasterHP" or "EffectDamageOnShield" or "EffectStealMaxHPWithDamage":
                        used.Add(any);
                        break;
                    case "EffectHeal":
                        if (act.Effect != "healCasterWithoutElement") used.Add(any);
                        break;
                    case "EffectAddStat" or "EffectAddAllStat" or "EffectAddStatPerLaunch"
                        when e.Int("StatToModify") == 100 && act.Element is { } hp:
                        used.Add(hp);
                        break;
                }
            }
        }
        return used;
    }

    /// <summary>Le joueur se sert-il du niveau de cet élément (une carte vivante au moins) ?</summary>
    public static bool PlayerUses(SimKnowledge kb, PlayerState p, string element) =>
        p.Board.Where(c => c.IsAlive).Any(c => ElementsUsed(kb, c) is var u && (u.Contains(element) || u.Contains("*")));

    /// <summary>
    /// Le Tox peut-il servir s'il est posé sur <paramref name="holder"/> ? null = sorte de Tox non jugée en R1.
    /// </summary>
    public static bool? Useful(SimKnowledge kb, PlayerState p, CardState holder, ToxDef tox)
    {
        if (tox.StatusType == "CoeurElement") return PlayerUses(kb, p, tox.Element ?? holder.Element);
        if (HitTox.Contains(tox.StatusType)) return Hits(kb, holder);
        // 🔒 Multiplicateur : multiplie le niveau d'élément des dégâts et des PV max du porteur.
        if (tox.StatusType == "Multiplicator") return ElementsUsed(kb, holder).Count > 0;
        return null;
    }

    private static bool AttackTox(ToxDef t) => HitTox.Contains(t.StatusType) || t.StatusType == "Multiplicator";

    // ================================================================ contrôle d'une décision

    /// <summary>
    /// Fautes de la décision <paramref name="chosen"/> (numéro dans <paramref name="options"/>, ou <see cref="PolicyJournal.EndTurn"/>)
    /// prise par le joueur actif. La partie n'est pas modifiée (les essais se font sur des copies).
    /// </summary>
    public static List<Fault> Check(Duel duel, IReadOnlyList<DuelAction> options, int chosen)
    {
        var kb = duel.Knowledge;
        var me = duel.CurrentPlayer;
        var p = duel.Players[me];
        var faults = new List<Fault>();
        void Add(FaultKind k, string d) => faults.Add(new Fault(k, me, duel.Round, d));
        string N(CardState c) => kb.CardName(c.Def);
        string Slot(CardState c, string origin) => origin.StartsWith("A:", StringComparison.Ordinal) ? "la capacité « " + kb.AbilityName(origin[2..]) + " »"
            : int.TryParse(origin.AsSpan(2), out var k) && k >= 0 && k < c.Toxes.Count ? "le Tox " + c.Toxes[k].Def.AssetName : origin;

        if (chosen == PolicyJournal.EndTurn)
        {
            var attack = options.FirstOrDefault(o => o.Kind == ActionKind.Cast && o.Cast!.Ability.Def.Costs.Count == 0
                && o.Cast.Target is { } t && t.Owner != me && Damages(kb, o.Cast.Ability.Def));
            if (attack is not null)
                Add(FaultKind.EndTurnWithAttack, $"{N(attack.Cast!.Card)} pouvait lancer « {kb.AbilityName(attack.Cast.Ability.Def.Id)} »");
            return faults;
        }
        if (chosen < 0 || chosen >= options.Count) return faults;
        var a = options[chosen];

        if (a.Kind == ActionKind.Buy && a.Item is { } item && a.Card is { } card)
        {
            var useful = Useful(kb, p, card, item);
            if (item.StatusType == "CoeurElement" && useful == false)
                Add(FaultKind.UselessHeart, $"{item.AssetName} ({item.Element ?? card.Element}) sur {N(card)}");
            else if (AttackTox(item) && useful == false)
            {
                var other = p.Board.FirstOrDefault(c => c.IsAlive && c != card && Useful(kb, p, c, item) == true
                    && options.Any(o => o.Kind == ActionKind.Buy && o.Item == item && o.Card == c));
                if (other is not null) Add(FaultKind.WrongCarrier, $"{item.AssetName} sur {N(card)} au lieu de {N(other)}");
                else Add(FaultKind.UselessAttackTox, $"{item.AssetName} sur {N(card)}");
            }
            if (a.Origin is { } origin && !RemovesUseless(kb, p, card, origin))
            {
                var better = options.FirstOrDefault(o => o.Kind == ActionKind.Buy && o.Item == item && o.Card == card
                    && o.Origin is { } other && other != origin && RemovesUseless(kb, p, card, other));
                if (better is not null) Add(FaultKind.UsefulSlotRemoved, $"{N(card)} : retire {Slot(card, origin)} au lieu de {Slot(card, better.Origin!)}");
            }
        }
        else if (a.Kind == ActionKind.Cast && a.Cast is { Target: { } target } cast && target.Owner != me && Damages(kb, cast.Ability.Def))
        {
            var alternatives = new List<int>();
            for (var k = 0; k < options.Count; k++)
                if (k != chosen && options[k].Cast is { Target: { } t2 } c2 && c2.Card == cast.Card && c2.Ability == cast.Ability
                    && t2 != target && t2.Owner != me && t2.IsAlive && !t2.IsSmokeHidden)
                    alternatives.Add(k);
            if (alternatives.Count > 0 && Kills(duel, chosen) == 0)
                foreach (var k in alternatives)
                    if (Kills(duel, k) > 0)
                    {
                        Add(FaultKind.MissedKill, $"{N(cast.Card)} (« {kb.AbilityName(cast.Ability.Def.Id)} ») vise {N(target)} ; {N(options[k].Cast!.Target!)} était éliminée");
                        break;
                    }
        }
        return faults;
    }

    /// <summary>Retirer cet emplacement retire-t-il un Tox jugé inutile sur cette carte ?</summary>
    private static bool RemovesUseless(SimKnowledge kb, PlayerState p, CardState card, string origin) =>
        origin.StartsWith("T:", StringComparison.Ordinal) && int.TryParse(origin.AsSpan(2), out var k) && k >= 0 && k < card.Toxes.Count
        && Useful(kb, p, card, card.Toxes[k].Def) == false;

    /// <summary>Cartes adverses éliminées par l'action n° <paramref name="index"/>, jouée sur une copie (mêmes dés).</summary>
    private static int Kills(Duel duel, int index)
    {
        var copy = duel.Clone();
        var opp = copy.Players[1 - copy.CurrentPlayer];
        var before = opp.Board.Count(c => c.IsAlive);
        var opts = copy.LegalActions();
        if (index >= opts.Count) return 0;
        copy.Apply(opts[index]);
        return before - opp.Board.Count(c => c.IsAlive);
    }
}

/// <summary>Bilan des fautes d'un joueur : décisions vues, achats, lancers, fautes par sorte.</summary>
public sealed class CommonSenseTally
{
    public string Player { get; }
    public int Games { get; set; }
    public int Won { get; set; }
    public int Decisions { get; set; }
    public int Buys { get; set; }
    public int Hearts { get; set; }
    public int AttackToxBuys { get; set; }
    public int Casts { get; set; }
    public int EndTurns { get; set; }
    public Dictionary<FaultKind, int> Faults { get; } = Enum.GetValues<FaultKind>().ToDictionary(k => k, _ => 0);
    public List<Fault> Examples { get; } = new();

    public CommonSenseTally(string player) => Player = player;

    public int Total => Faults.Values.Sum();
    public int SureTotal => Faults.Where(kv => CommonSense.Sure(kv.Key)).Sum(kv => kv.Value);
    public double Per100(int n) => Decisions == 0 ? 0 : 100.0 * n / Decisions;

    /// <summary>Compte une décision et ses fautes.</summary>
    public void Add(DuelAction? action, IReadOnlyList<Fault> faults)
    {
        Decisions++;
        if (action is null) EndTurns++;
        else if (action.Kind == ActionKind.Cast) Casts++;
        else if (action.Kind == ActionKind.Buy)
        {
            Buys++;
            if (action.Item!.StatusType == "CoeurElement") Hearts++;
            else if (CommonSense.HitTox.Contains(action.Item.StatusType) || action.Item.StatusType == "Multiplicator") AttackToxBuys++;
        }
        foreach (var f in faults)
        {
            Faults[f.Kind]++;
            if (Examples.Count(e => e.Kind == f.Kind) < 5) Examples.Add(f);
        }
    }

    public void Merge(CommonSenseTally o)
    {
        Games += o.Games; Won += o.Won; Decisions += o.Decisions; Buys += o.Buys; Hearts += o.Hearts;
        AttackToxBuys += o.AttackToxBuys; Casts += o.Casts; EndTurns += o.EndTurns;
        foreach (var (k, v) in o.Faults) Faults[k] += v;
        foreach (var e in o.Examples) if (Examples.Count(x => x.Kind == e.Kind) < 5) Examples.Add(e);
    }
}

/// <summary>Audit du bon sens (phase R1) : parties rejouées, fautes comptées par joueur.</summary>
public static class CommonSenseAudit
{
    /// <summary>
    /// Rejoue les parties et compte les fautes de chaque place. <paramref name="who"/> donne le nom du joueur d'une place
    /// (0 ou 1), ou null pour ne pas la compter (par exemple l'IA dans une partie de l'utilisateur).
    /// </summary>
    public static Dictionary<string, CommonSenseTally> Audit(SimKnowledge kb, IEnumerable<PolicyGame> games, Func<PolicyGame, int, string?> who,
        int threads = 0)
    {
        var bag = new ConcurrentBag<Dictionary<string, CommonSenseTally>>();
        Parallel.ForEach(games, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Environment.ProcessorCount },
            () => new Dictionary<string, CommonSenseTally>(),
            (game, _, local) =>
            {
                var names = new[] { who(game, 0), who(game, 1) };
                // Une partie compte une fois par joueur (contre lui-même : une seule fois).
                foreach (var n in names.OfType<string>().Distinct())
                {
                    var t = Get(local, n);
                    t.Games++;
                    if (game.Winner is 0 or 1 && names[game.Winner] == n && names[1 - game.Winner] != n) t.Won++;
                }
                PolicyJournal.Replay(kb, game, (duel, options, chosen) =>
                {
                    if (names[duel.CurrentPlayer] is not { } name) return;
                    var faults = CommonSense.Check(duel, options, chosen);
                    Get(local, name).Add(chosen >= 0 && chosen < options.Count ? options[chosen] : null, faults);
                });
                return local;
            },
            bag.Add);
        var all = new Dictionary<string, CommonSenseTally>();
        foreach (var part in bag)
            foreach (var (n, t) in part) Get(all, n).Merge(t);
        return all;
    }

    private static CommonSenseTally Get(Dictionary<string, CommonSenseTally> d, string n) =>
        d.TryGetValue(n, out var t) ? t : d[n] = new CommonSenseTally(n);

    /// <summary>
    /// Parties d'un joueur contre lui-même sur les decks donnés (deck n° g contre deck n° 7g+3, comme la mesure du 25/11/2026),
    /// enregistrées pour être rejouées par <see cref="Audit"/>.
    /// </summary>
    public static List<PolicyGame> SelfPlay(SimKnowledge kb, IReadOnlyList<IReadOnlyList<DuelSlot>> decks, Func<ulong, IDuelPlayer> factory,
        string name, int games, ulong seed, int threads = 0)
    {
        var result = new PolicyGame[games];
        Parallel.For(0, games, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Environment.ProcessorCount }, g =>
        {
            var d0 = decks[g % decks.Count];
            var d1 = decks[(g * 7 + 3) % decks.Count];
            var s = seed + (ulong)g;
            result[g] = PolicyJournal.Play(kb, g, s, d0, d1, factory(s * 2 + 1), factory(s * 2 + 2), name);
        });
        return result.ToList();
    }

    /// <summary>Tableau lisible des fautes (une ligne par joueur), pour le rapport.</summary>
    public static string Table(IEnumerable<CommonSenseTally> tallies)
    {
        var kinds = Enum.GetValues<FaultKind>();
        var sb = new StringBuilder();
        sb.AppendLine("| Joueur | Parties | Décisions | Achats | " + string.Join(" | ", kinds.Select(k => CommonSense.Label(k) + (CommonSense.Sure(k) ? "" : " 🟡")))
            + " | Fautes sûres / 100 décisions | Toutes / 100 décisions |");
        sb.AppendLine("|---|---|---|---|" + string.Concat(kinds.Select(_ => "---|")) + "---|---|");
        foreach (var t in tallies)
        {
            string Of(FaultKind k) => k switch
            {
                FaultKind.UselessHeart => Ratio(t.Faults[k], t.Hearts, "Cœurs"),
                FaultKind.UselessAttackTox or FaultKind.WrongCarrier => Ratio(t.Faults[k], t.AttackToxBuys, "achats"),
                FaultKind.MissedKill => Ratio(t.Faults[k], t.Casts, "lancers"),
                FaultKind.EndTurnWithAttack => Ratio(t.Faults[k], t.EndTurns, "fins de tour"),
                _ => Ratio(t.Faults[k], t.Buys, "achats"),
            };
            sb.AppendLine($"| {t.Player} | {t.Games} | {t.Decisions} | {t.Buys} | {string.Join(" | ", kinds.Select(Of))} | {t.Per100(t.SureTotal):0.0} | {t.Per100(t.Total):0.0} |");
        }
        return sb.ToString();
    }

    private static string Ratio(int n, int of, string what) => of == 0 ? $"{n}" : $"{n} / {of} {what} ({100.0 * n / of:0} %)";
}
