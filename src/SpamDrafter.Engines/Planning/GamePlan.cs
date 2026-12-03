using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Planning;

/// <summary>Une carte adverse vue par le plan : sa menace, sa résistance, son rang dans l'ordre d'élimination.</summary>
/// <param name="Threat">Ce qu'elle apporte à son camp par tour (dégâts, éliminations, moteur, soins, soutien), en équivalent dégâts.</param>
/// <param name="Toughness">PV à retirer pour l'éliminer (PV + bouclier).</param>
/// <param name="Priority">Menace retirée par PV dépensé (plus = à abattre d'abord).</param>
/// <param name="Rank">1 = première cible ; 0 = carte cachée (Fumée) : on ne sait pas laquelle c'est.</param>
public sealed record EnemyThreat(CardState Card, CardSheet Sheet, double Threat, double Toughness, double Priority, int Rank);

/// <summary>Une carte de mon équipe vue par le plan.</summary>
/// <param name="KillPower">Dégâts par tour qu'elle porte (niveaux d'élément du moment compris, éliminations comptées en PV).</param>
/// <param name="Carrier">Vrai si elle fait partie de la condition de victoire (les cartes qui portent l'essentiel des dégâts).</param>
public sealed record AllyRole(CardState Card, CardSheet Sheet, double KillPower, bool Carrier);

/// <summary>Valeur d'un achat pour le plan.</summary>
/// <param name="Fit">Utilité du Tox sur ce porteur (fiche R2).</param>
/// <param name="Removed">Utilité de ce que l'achat retire (Tox ou capacité), même échelle que <see cref="ToxFit.Score"/> ; 0 = rien.</param>
/// <param name="RemovedText">Ce que l'achat retire (« le Tox X », « la capacité « Y » »), ou null.</param>
public sealed record PurchaseValue(ToxFit Fit, double Removed, string? RemovedText)
{
    /// <summary>Gain du plan : utilité de ce qui arrive moins utilité de ce qui part (entre −1 et 1).</summary>
    public double Gain => Fit.Score - Removed;
    /// <summary>L'achat ne peut rien apporter (ou nuit) : un joueur sensé ne le fait pas.</summary>
    public bool Pointless => Fit.Useful == false || Fit.Harmful;
}

/// <summary>
/// Phase R3 (D-113) : le plan de jeu d'un joueur à un moment de la partie, calculé depuis les fiches des cartes (R2) et le plateau.
/// Rien n'est écrit pour une carte (D-108) : seulement des notions générales chiffrées depuis les données.
/// <list type="bullet">
/// <item><b>Condition de victoire</b> : les cartes qui portent l'essentiel des dégâts, ce dont elles ont besoin, et le nombre de tours
/// pour vider le plateau adverse à ce rythme.</item>
/// <item><b>Menace adverse</b> : pour chaque carte adverse visible, ce qu'elle apporte par tour et ce qu'il faut pour l'abattre ;
/// l'ordre d'élimination range les cartes par menace retirée par PV dépensé.</item>
/// <item><b>Valeur d'un achat</b> : utilité du Tox sur le porteur (R2) moins utilité de ce qu'il remplace.</item>
/// </list>
/// </summary>
public sealed class GamePlan
{
    /// <summary>🟡 Part des dégâts de l'équipe que doivent porter les cartes de la condition de victoire.</summary>
    public const double CarrierShare = 0.7;
    /// <summary>🟡 PV minimaux comptés pour une carte à abattre (évite qu'une carte presque morte écrase l'ordre).</summary>
    public const double MinToughness = 50;
    /// <summary>🟡 Utilité donnée à une capacité retirée (une capacité vaut en général plus qu'un Tox moyen).</summary>
    public const double AbilityKeep = 0.6;

    private readonly SimKnowledge _kb;

    public int Me { get; }
    public IReadOnlyList<AllyRole> Allies { get; }
    public IReadOnlyList<EnemyThreat> Enemies { get; }
    /// <summary>Fiches des cartes vivantes de mon équipe (même ordre que <see cref="Allies"/>).</summary>
    public IReadOnlyList<CardSheet> Team { get; }
    /// <summary>Dégâts par tour de toute mon équipe.</summary>
    public double TeamKillPower { get; }
    /// <summary>Tours pour vider le plateau adverse au rythme actuel (estimation, ∞ si mon équipe ne frappe pas).</summary>
    public double TurnsToWin { get; }
    /// <summary>Même estimation pour l'adversaire contre moi.</summary>
    public double TurnsToLose { get; }
    /// <summary>Éléments dont les niveaux servent aux cartes de la condition de victoire (poids = part de leurs dégâts).</summary>
    public IReadOnlyDictionary<string, double> CarrierElements { get; }

    private GamePlan(SimKnowledge kb, int me, List<AllyRole> allies, List<EnemyThreat> enemies, double turnsToLose)
    {
        _kb = kb;
        Me = me;
        Allies = allies;
        Enemies = enemies;
        Team = allies.Select(a => a.Sheet).ToList();
        TeamKillPower = allies.Sum(a => a.KillPower);
        var enemyHp = enemies.Sum(e => e.Toughness);
        TurnsToWin = TeamKillPower > 0 ? enemyHp / TeamKillPower : double.PositiveInfinity;
        TurnsToLose = turnsToLose;
        var elements = new Dictionary<string, double>();
        var carrierDamage = allies.Where(a => a.Carrier).Sum(a => a.Sheet.DamagePerTurn);
        foreach (var a in allies.Where(a => a.Carrier))
            foreach (var (el, w) in a.Sheet.LevelWeight)
                elements[el] = elements.GetValueOrDefault(el) + (carrierDamage > 0 ? w / carrierDamage : 0);
        CarrierElements = elements;
    }

    /// <summary>Plan du joueur <paramref name="me"/> dans cette position.</summary>
    public static GamePlan Of(Duel duel, int me)
    {
        var kb = duel.Knowledge;
        var mine = duel.Players[me];
        var theirs = duel.Players[1 - me];

        var allies = Roles(kb, mine);
        var enemyRoles = Roles(kb, theirs);
        var myHp = mine.Board.Where(c => c.IsAlive).Sum(Toughness);
        var theirPower = enemyRoles.Sum(r => r.KillPower);
        var turnsToLose = theirPower > 0 ? myHp / theirPower : double.PositiveInfinity;

        var support = enemyRoles.ToDictionary(r => r.Card, r => r.KillPower + Support(r.Sheet));
        var enemies = enemyRoles.Select(r =>
        {
            var tough = Toughness(r.Card);
            var threat = support[r.Card];
            return new EnemyThreat(r.Card, r.Sheet, threat, tough, threat / Math.Max(MinToughness, tough), 0);
        }).ToList();
        // Ordre d'élimination : seules les cartes visibles sont rangées (on ne sait pas qui est qui sous la Fumée, KI-030).
        var rank = 1;
        foreach (var e in enemies.Where(e => !e.Card.IsSmokeHidden).OrderByDescending(e => e.Priority).ToList())
            enemies[enemies.IndexOf(e)] = e with { Rank = rank++ };
        enemies = enemies.OrderBy(e => e.Rank == 0 ? int.MaxValue : e.Rank).ToList();
        return new GamePlan(kb, me, allies, enemies, turnsToLose);
    }

    /// <summary>Cartes vivantes d'un joueur, avec leurs dégâts par tour du moment et la condition de victoire.</summary>
    private static List<AllyRole> Roles(SimKnowledge kb, PlayerState p)
    {
        var list = p.Board.Where(c => c.IsAlive).Select(c =>
        {
            var s = CardSheet.Of(kb, c);
            return (Card: c, Sheet: s, Power: KillPower(s, p));
        }).ToList();
        var total = list.Sum(x => x.Power);
        var carriers = new HashSet<CardState>();
        var acc = 0.0;
        foreach (var x in list.Where(x => x.Power > 0).OrderByDescending(x => x.Power))
        {
            if (acc >= CarrierShare * total) break;
            carriers.Add(x.Card);
            acc += x.Power;
        }
        return list.Select(x => new AllyRole(x.Card, x.Sheet, x.Power, carriers.Contains(x.Card))).ToList();
    }

    /// <summary>
    /// Dégâts par tour d'une carte avec les niveaux d'élément actuels de son joueur (🔒 +10 % par niveau sur les dégâts qui
    /// utilisent l'élément), plus les éliminations directes comptées comme une carte typique (🟡 800 PV).
    /// </summary>
    public static double KillPower(CardSheet s, PlayerState p)
    {
        var v = 0.0;
        foreach (var (el, dmg) in s.Damage)
        {
            var level = el == "poison" || !s.LevelsUsed.Contains(el) ? 0 : Math.Max(0, p.Level(el));
            v += dmg * (1 + 0.1 * level);
        }
        return v + CardSheet.TypicalHp * (s.DestroysPerTurn + s.HpCutPerTurn);
    }

    /// <summary>🟡 Ce qu'une carte apporte à son camp sans frapper, en équivalent dégâts (mêmes poids que la valeur d'une carte en R2).</summary>
    private static double Support(CardSheet s) =>
        30 * s.RoleRaw[CardRole.Engine] + 0.5 * s.HealPerTurn + 15 * s.RoleRaw[CardRole.Support] + 10 * s.RoleRaw[CardRole.Control];

    /// <summary>PV à retirer pour éliminer la carte (PV + bouclier).</summary>
    public static double Toughness(CardState c) => c.Hp + c.StatusValue(StatusKind.Shield);

    /// <summary>Menace d'une carte adverse (null si elle n'est pas dans le plan : morte ou alliée).</summary>
    public EnemyThreat? Enemy(CardState card) => Enemies.FirstOrDefault(e => ReferenceEquals(e.Card, card));

    /// <summary>Rang de priorité ramené entre 0 et 1 (1 = première cible, 0 = dernière ou inconnue).</summary>
    public double PriorityShare(CardState card)
    {
        var ranked = Enemies.Count(e => e.Rank > 0);
        if (Enemy(card) is not { Rank: > 0 } e || ranked == 0) return 0;
        return ranked == 1 ? 1 : 1 - (e.Rank - 1) / (double)(ranked - 1);
    }

    // ================================================================ achats

    /// <summary>Valeur pour le plan d'un achat (Tox <paramref name="tox"/> posé sur <paramref name="holder"/>, en libérant <paramref name="origin"/>).</summary>
    public PurchaseValue Purchase(CardState holder, ToxDef tox, string? origin)
    {
        var i = Allies.Select(a => a.Card).ToList().IndexOf(holder);
        if (i < 0) return new PurchaseValue(new ToxFit(0, false, "La carte n'est plus en jeu."), 0, null);
        var fit = ToxProfiles.Fit(Team, Team[i], tox, Name, El);
        if (origin is null) return new PurchaseValue(fit, 0, null);
        if (origin.StartsWith("T:", StringComparison.Ordinal) && int.TryParse(origin.AsSpan(2), out var k) && k >= 0 && k < holder.Toxes.Count)
        {
            var old = holder.Toxes[k].Def;
            var oldFit = ToxProfiles.Fit(Team, Team[i], old, Name, El);
            return new PurchaseValue(fit, oldFit.Useful == false ? 0 : oldFit.Score, "le Tox " + ToxProfiles.Name(_kb, old));
        }
        if (origin.StartsWith("A:", StringComparison.Ordinal))
            return new PurchaseValue(fit, AbilityKeep, "la capacité « " + _kb.AbilityName(origin[2..]) + " »");
        return new PurchaseValue(fit, 0, null);
    }

    // ================================================================ textes

    private string Name(CardSheet s) => Allies.FirstOrDefault(a => ReferenceEquals(a.Sheet, s)) is { } a ? CardName(a.Card) : _kb.CardName(_kb.Card(s.CardId));
    private string El(string el) => SheetText.Element(_kb, el);
    public string CardName(CardState c) => _kb.CardName(c.Def);

    /// <summary>Condition de victoire en une phrase.</summary>
    public string WinText()
    {
        var carriers = Allies.Where(a => a.Carrier).ToList();
        if (carriers.Count == 0) return "Aucune carte ne peut éliminer l'adversaire : le deck ne gagne qu'au temps.";
        var needs = CarrierElements.Where(kv => kv.Value >= 0.15).OrderByDescending(kv => kv.Value).Select(kv => El(kv.Key)).ToList();
        var turns = double.IsInfinity(TurnsToWin) ? "?" : TurnsToWin.ToString("0.#");
        return $"Gagner avec {string.Join(", ", carriers.Select(c => CardName(c.Card)))} ({carriers.Sum(c => c.KillPower):0} dégâts par tour sur {TeamKillPower:0})"
               + (needs.Count > 0 ? $", qui ont besoin des niveaux : {string.Join(", ", needs)}" : "")
               + $" ; plateau adverse vidé en ≈ {turns} tours à ce rythme.";
    }

    /// <summary>Ordre d'élimination en une phrase.</summary>
    public string ThreatText() =>
        Enemies.All(e => e.Rank == 0) ? "Cartes adverses cachées : ordre inconnu."
        : "Cibles dans l'ordre : " + string.Join(", ", Enemies.Where(e => e.Rank > 0).Select(e => $"{e.Rank}. {CardName(e.Card)} (menace {e.Threat:0}/tour, {e.Toughness:0} PV)")) + ".";
}
