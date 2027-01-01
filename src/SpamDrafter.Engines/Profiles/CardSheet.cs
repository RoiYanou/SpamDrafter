using System.Collections.Concurrent;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Profiles;

/// <summary>Rôles d'une carte dans un deck (phase R2, D-112), déduits de sa fiche. 🟡 Seuils de notre choix, mesurés.</summary>
public enum CardRole
{
    /// <summary>Porte les dégâts : gagne la partie.</summary>
    Finisher,
    /// <summary>Produit des ressources (niveaux d'élément, Spamtons) pour les autres.</summary>
    Engine,
    /// <summary>Protège : provocation, bouclier, soins, résistances données aux alliées.</summary>
    Protector,
    /// <summary>Renforce les alliées : critique, dégâts de base, PV max.</summary>
    Support,
    /// <summary>Gêne l'adversaire : gel, silence, Fumée, recharges allongées, ratés, niveaux volés.</summary>
    Control,
}

/// <summary>
/// Fiche complète d'une carte (phase R2, D-112) : ce qu'elle <b>utilise</b> et ce qu'elle <b>donne</b>, lu dans ses capacités
/// (enchaînements compris), son talent et ses Tox de départ. Les règles suivies sont celles du simulateur (🔒) ; les valeurs
/// viennent des cartes (🃏). « Par tour » = valeur moyenne d'une action divisée par la recharge de sa capacité (🟡 estimation :
/// ignore les conditions, ratés et coûts).
/// </summary>
public sealed class CardSheet
{
    public required string CardId { get; init; }
    public string? TalentId { get; init; }
    public required string Element { get; init; }
    public int Hp { get; init; }
    /// <summary>Spamtons gagnés par tour (revenu de la carte + effets qui en donnent).</summary>
    public double SpamtonsPerTurn { get; set; }

    // ---------------------------------------------------------------- ce qu'elle utilise
    /// <summary>Dégâts moyens par tour, par élément de l'action (« * » = élément tiré au hasard).</summary>
    public Dictionary<string, double> Damage { get; } = new();
    public double DamagePerTurn => Damage.Values.Sum();
    /// <summary>Une de ses attaques touche toutes les cartes adverses.</summary>
    public bool HitsAll { get; set; }
    /// <summary>Cartes adverses détruites d'un coup, par tour (🔒 EffectDestroy : sauf Ténacité ou Immunité).</summary>
    public double DestroysPerTurn { get; set; }
    /// <summary>Part des PV d'une carte adverse retirée d'un coup, par tour (🔒 EffectSetHP : PV ramenés à X % des PV max).</summary>
    public double HpCutPerTurn { get; set; }
    /// <summary>Soins moyens par tour donnés aux alliées (elle comprise).</summary>
    public double HealPerTurn { get; set; }
    /// <summary>🔒 Éléments dont le niveau compte pour elle (dégâts et soins calculés avec l'élément, PV max, coûts).</summary>
    public HashSet<string> LevelsUsed { get; } = new();
    /// <summary>🔒 Niveaux d'élément dépensés par tour (coûts des capacités, CostDataElement) : le « rythme » de la carte.</summary>
    public Dictionary<string, double> LevelCost { get; } = new();
    /// <summary>🔒 Plus gros coût d'un seul lancer, par élément : il faut l'avoir <b>avant</b> de lancer (les niveaux partent de 0,
    /// le coût est vérifié avant et payé après la résolution).</summary>
    public Dictionary<string, double> LevelCostPerCast { get; } = new();
    /// <summary>Poids de chaque niveau d'élément pour elle : dégâts et soins par tour qui en dépendent.</summary>
    public Dictionary<string, double> LevelWeight { get; } = new();
    /// <summary>Plus forte chance de critique de base (%) et plus fort multiplicateur critique de ses attaques.</summary>
    public double CritChance { get; set; }
    public double CritRatio { get; set; } = 1;
    /// <summary>Plus forte chance de rater (%) de ses attaques (0 : elles touchent toujours, précision 100 %).</summary>
    public double MissChance { get; set; }
    /// <summary>Écart moyen par tour entre la valeur tirée et la plus forte possible (dégâts et soins à fourchette) : ce que gagne l'Optimisation.</summary>
    public double Spread { get; set; }

    // ---------------------------------------------------------------- ce qu'elle donne
    /// <summary>Niveaux d'élément donnés à son joueur, par tour (« * » = tous ou au hasard).</summary>
    public Dictionary<string, double> Generates { get; } = new();
    public double GivesCrit { get; set; }
    public double GivesCritRatio { get; set; }
    public double GivesBaseDamage { get; set; }
    public double GivesHpMax { get; set; }
    public double GivesResistance { get; set; }
    /// <summary>Chance de rater retirée aux alliées (%).</summary>
    public double GivesAccuracy { get; set; }
    /// <summary>Part de <see cref="GivesAccuracy"/> et de <see cref="GivesCrit"/> que la carte se donne à elle-même seulement.</summary>
    public double SelfAccuracyGiven { get; set; }
    public double SelfCritGiven { get; set; }
    /// <summary>Parts données à toute l'équipe d'un coup (EffectAddAllStat ou capacité qui vise tout le plateau) : chance de
    /// critique, précision (ratés retirés), dégâts de base. Le reste va à une carte visée (ou à elle-même).</summary>
    public double TeamCritGiven { get; set; }
    public double TeamAccuracyGiven { get; set; }
    public double TeamBaseDamageGiven { get; set; }
    /// <summary>Résistance retirée aux cartes adverses, par élément (« * » : sans élément) : profite aux alliées qui frappent dans cet élément.</summary>
    public Dictionary<string, double> EnemyResistanceDownBy { get; } = new();
    /// <summary>
    /// 🔒 Sac de frappe (Tox de départ ou talent) : chaque coup adverse reçu donne des niveaux de l'élément de la carte à son
    /// joueur. Niveaux par tour 🟡 (valeur du Tox × 0,5 coup reçu par tour). Compté à part de <see cref="Generates"/>.
    /// </summary>
    public double BagLevels { get; set; }
    /// <summary>
    /// Éléments présents sur ses capacités (utilisés ou produits, Sac de frappe compris) : l'élément de la carte elle-même ne
    /// veut rien dire pour la cohérence (demande du 02/12/2026), sauf s'il sert à une capacité.
    /// </summary>
    public IReadOnlySet<string> AbilityElements => _abilityElements ??= LevelWeight.Keys.Concat(LevelsUsed).Concat(Generates.Where(g => g.Value > 0).Select(g => g.Key))
        .Concat(BagLevels > 0 ? [Element] : []).Concat(HeartLevels.Keys).Where(x => x != "*").ToHashSet();
    private HashSet<string>? _abilityElements;   // la fiche ne change plus après sa construction
    /// <summary>
    /// 🔒 Cœur d'élément (Tox de départ, ou posé sur elle par un talent de début de partie) : au début de chaque tour, son joueur
    /// gagne la valeur du Cœur en niveaux de son élément. Niveaux par tour, comptés à part de <see cref="Generates"/>.
    /// </summary>
    public Dictionary<string, double> HeartLevels { get; } = new();
    /// <summary>Tous les niveaux produits par tour : capacités, Cœurs, Sac de frappe (élément de la carte).</summary>
    public double ProducedLevels(string el) => Generates.GetValueOrDefault(el) + HeartLevels.GetValueOrDefault(el) + (el == Element ? BagLevels : 0);
    /// <summary>Provocation, bouclier : la carte attire ou encaisse les coups.</summary>
    public bool Taunts { get; set; }
    /// <summary>Part des tours où sa Provocation est active (1 = toujours ; 🔒 durée comptée en demi-tours : 2 = un de ses tours).
    /// Ex. 1 tour tous les 4 tours = 0,25 (remarque de l'utilisateur du 05/12/2026 : protection faible).</summary>
    public double TauntUptime { get; set; }
    /// <summary>Élément de la carte pour ses effets « dans son élément » ; une carte hors des 6 éléments (divine) change d'élément au
    /// hasard : « * » (#247, remarque de l'utilisateur du 05/12/2026).</summary>
    private string OwnElement => Element is "fire" or "water" or "earth" or "nature" or "light" or "shadow" ? Element : "*";
    public bool Shields { get; set; }

    // ---------------------------------------------------------------- ce qu'elle fait à l'adversaire
    public double EnemyMiss { get; set; }
    public double EnemyCooldown { get; set; }
    public double EnemyResistanceDown { get; set; }
    public double EnemyLevelsDrain { get; set; }
    /// <summary>Sortes de Tox (statuts) que ses attaques posent ou déclenchent : gel, silence, Fumée, poison, vol de vie…</summary>
    public HashSet<string> OnHit { get; } = new();
    /// <summary>Sortes de ses Tox de départ.</summary>
    public List<string> Innate { get; } = new();
    /// <summary>Poison des Tox de départ (% des PV max de la cible, par coup).</summary>
    private double _innatePoison;
    /// <summary>Capacité en cours de lecture : elle vise tout le plateau (« All… »), donc toutes les alliées d'un coup.</summary>
    private bool _teamWide;
    /// <summary>Capacité en cours de lecture : elle vise une alliée tirée au hasard (filtre « au hasard »), pas une alliée choisie.</summary>
    private bool _randomAlly;
    private string _abilityId = "";

    /// <summary>
    /// Bonus donnés d'un coup à une seule carte visée par une même capacité (précision, chance de critique, dégâts de base) : ils
    /// vont ensemble à la même carte (02/12/2026 : ex. Aventure de Rob donne les trois à la carte visée).
    /// </summary>
    public sealed class TargetedGift
    {
        public required string Ability { get; init; }
        public double Accuracy { get; set; }
        public double Crit { get; set; }
        public double BaseDamage { get; set; }
        /// <summary>La carte qui reçoit est tirée au hasard parmi les alliées (🔒 filtre « au hasard ») : le joueur ne la choisit pas.</summary>
        public bool Random { get; set; }
        /// <summary>Lancers par tour de la capacité (un bonus qui reste s'accumule à chaque lancer).</summary>
        public double PerTurn { get; set; }
        /// <summary>Capacité à choix dont ce bonus est une option (null si la capacité n'a pas d'options). <see cref="PerTurn"/> est déjà
        /// divisé par <see cref="Options"/> : pour une seule option utile, multiplier par <see cref="Options"/>.</summary>
        public string? Group { get; set; }
        public int Options { get; set; } = 1;
    }
    private string? _choiceGroup;
    private int _choiceOptions = 1;
    private readonly Dictionary<string, TargetedGift> _targeted = new();
    public IReadOnlyCollection<TargetedGift> TargetedGifts => _targeted.Values;
    private TargetedGift Package() => _targeted.TryGetValue(_abilityId, out var g) ? g : _targeted[_abilityId] = new TargetedGift { Ability = _abilityId, Random = _randomAlly, PerTurn = _perTurn, Group = _choiceGroup, Options = _choiceOptions };
    private double _perTurn;
    /// <summary>Nombre de fois que la capacité en cours de lecture est jouée par lancer (écho répété dans une chaîne : Enroulement de
    /// liane frappe une fois puis trois échos). S'applique aux dégâts et aux soins.</summary>
    private double _repeat = 1;
    /// <summary>Dégâts de poison estimés par tour (🟡 cible de 800 PV, poison entretenu tant que la recharge ne dépasse pas 6 tours).</summary>
    public double PoisonPerTurn { get; set; }

    /// <summary>🟡 PV typiques d'une carte (estimation des dégâts « en % des PV max »).</summary>
    public const double TypicalHp = 800;
    /// <summary>🟡 Cartes adverses touchées par une attaque « sur tout le plateau ».</summary>
    public const int BoardTargets = 4;
    /// <summary>Ce que son talent fait au début de la partie (texte court), ou null.</summary>
    public List<string> AtStart { get; } = new();

    /// <summary>Notes brutes de chaque rôle (avant comparaison avec les autres cartes).</summary>
    public Dictionary<CardRole, double> RoleRaw { get; } = new();

    public bool Hits => DamagePerTurn > 0;
    /// <summary>Elle peut éliminer des cartes (dégâts ou destruction).</summary>
    public bool Kills => DamagePerTurn > 0 || DestroysPerTurn > 0 || HpCutPerTurn > 0;

    /// <summary>🟡 Spamtons typiques d'un joueur en cours de partie (dégâts « selon les Spamtons »).</summary>
    public const double TypicalSpamtons = 50;
    /// <summary>Elle gagne des PV max en prenant ceux d'une cible.</summary>
    public bool SelfHpGain { get; set; }
    /// <summary>🔒 Ses dégâts augmentent avec ses PV manquants (la moitié des PV max moins les PV) : des PV max en plus l'aident.</summary>
    public bool DamageFromMissingHp { get; set; }

    // ---------------------------------------------------------------- étape 2 (P-034) : notions pour l'idée de victoire
    // Champs nouveaux, lus seulement par l'idée de victoire : les rôles et le plan R3 ne changent pas.
    /// <summary>Plus grand nombre de coups (lignes de dégâts) d'une même capacité sur une cible.</summary>
    public int HitLines { get; set; }
    /// <summary>Dégâts de base que ses capacités se donnent à elles-mêmes à chaque utilisation (par tour, dégâts par tour gagnés).</summary>
    public double SelfDamageGrowth { get; set; }
    /// <summary>Part de <see cref="GivesBaseDamage"/> qu'elle se donne à elle-même.</summary>
    public double SelfBaseGiven { get; set; }
    /// <summary>PV max qu'elle se donne à elle-même par tour (ou vol de PV max).</summary>
    public double SelfHpGrowth { get; set; }
    /// <summary>Chance de critique qu'elle se donne (ou se retire) par tour, en points.</summary>
    public double SelfCritGrowth { get; set; }
    /// <summary>Chance de critique donnée par tour à toutes les cartes de son joueur, en points.</summary>
    public double TeamCritPerTurn { get; set; }
    /// <summary>Premier lancer des dons de critique d'équipe répétés : déjà compté dans <see cref="GivesCrit"/> et <see cref="TeamCritGiven"/>,
    /// à retirer quand on ajoute les tours de <see cref="TeamCritPerTurn"/> (sinon il compte deux fois).</summary>
    public double TeamCritFirstCast { get; set; }
    /// <summary>Hausse par tour de sa production de niveaux (bonus qui augmente à chaque utilisation), par élément.</summary>
    public Dictionary<string, double> GenerationGrowth { get; } = new();
    /// <summary>Recharges raccourcies par tour sur une carte visée (une alliée : elle joue plus souvent).</summary>
    public double GivesTempo { get; set; }
    /// <summary>Elle allonge les recharges de toutes les cartes du terrain, les siennes comprises.</summary>
    public bool SlowsWholeBoard { get; set; }
    /// <summary>Elle peut poser l'Immunité sur une alliée.</summary>
    public bool GivesImmunity { get; set; }
    /// <summary>Temporalité (Tox) posée sur une alliée visée : elle accélère une carte à la fois.</summary>
    public bool GivesTempoTox { get; set; }
    /// <summary>Une de ses attaques coûte des niveaux d'élément (le rythme compte pour ses dégâts, pas seulement pour un soin).</summary>
    public bool CostlyAttack { get; set; }
    /// <summary>Temporalité posée sur toute l'équipe d'un coup (ex. une remise des recharges de toutes les alliées).</summary>
    public bool TeamTempo { get; set; }
    /// <summary>Effet lors d'un coup critique sur une capacité qui vise tout le plateau : il profite aussi à l'adversaire.</summary>
    public bool CritEffectBothSides { get; set; }
    /// <summary>Lancers par tour de ce qui produit chaque élément (1 = chaque tour) : régularité de la production.</summary>
    public Dictionary<string, double> GenerationCasts { get; } = new();
    /// <summary>Part de <see cref="Generates"/> donnée une seule fois au début de la partie (talent) : pas une source constante.</summary>
    public Dictionary<string, double> GenerationAtStart { get; } = new();
    /// <summary>Sortes de Tox qu'elle pose sur une carte (alliée ou non) par une capacité.</summary>
    public HashSet<string> GivesTox { get; } = new();
    /// <summary>
    /// Dégâts par tour (éliminations comprises, en PV typiques) selon la recharge de la capacité qui les porte : 🔒 une capacité
    /// démarre à « recharge − 1 », elle ne sert donc qu'à partir du tour de sa recharge.
    /// </summary>
    public Dictionary<int, double> PowerByCooldown { get; } = new();
    /// <summary>Dégâts en % des PV max de la cible (par tour, en points de pourcentage).</summary>
    public double PercentHpDamage { get; set; }
    /// <summary>PV que ses capacités lui coûtent par tour.</summary>
    public double SelfHpCost { get; set; }
    /// <summary>Coups portés par tour par sa capacité la plus fréquente en coups (coups × fréquence) : un Tox posé à chaque coup
    /// (Poison) est posé autant de fois par tour.</summary>
    public double HitsPerTurn { get; set; }
    /// <summary>Pour l'affichage : dégâts infligés par tour, comptés un par un (chaque ligne de dégâts de chaque frappe, échos répétés
    /// compris) ; un bonus de dégâts de base s'ajoute à chacun. Meilleure capacité de la carte.</summary>
    public double DamageLinesPerTurn { get; set; }
    /// <summary>Pour l'affichage : dons à toute l'équipe — rythme par tour (capacités répétées) et part reçue une seule fois (début de partie).</summary>
    public double TeamCritRate { get; set; }
    public double TeamAccuracyAtStart { get; set; }
    public double TeamBaseDamageAtStart { get; set; }
    /// <summary>Son contrôle (gel, Éternité…) ne s'applique qu'en cas de critique (🔒 freezeOnlyOnCrit).</summary>
    public bool ControlOnCrit { get; set; }
    /// <summary>Une de ses capacités a un effet lors d'un coup critique (le critique compte pour elle comme un gros multiplicateur).</summary>
    public bool EffectOnCrit { get; set; }
    /// <summary>Plus grand pourcentage de PV max auquel elle peut remonter une alliée (0 = jamais).</summary>
    public double LiftsAllyTo { get; set; }

    // ---------------------------------------------------------------- lecture complète des Tox (04/12/2026, demande de l'utilisateur)
    // Champs lus seulement par le Cuisinier (besoins et liens) : les champs plus haut, lus aussi par le Grand Joueur (plans,
    // astuces), ne changent pas. Chaque Tox de la carte compte (Tox de départ et Tox qu'un talent lui pose au début de la
    // partie) ; un Tox peut être retiré en cours de partie, la carte garde donc aussi ce qu'elle fait sans lui.
    /// <summary>Ses Tox : de départ, et posés sur elle-même par un talent de début de partie (sorte → valeur totale).</summary>
    public Dictionary<string, double> OwnTox { get; } = new();
    /// <summary>Soins par tour qui peuvent aller à une alliée (pas les soins sur elle-même seule).</summary>
    public double AllyHealPerTurn { get; set; }
    /// <summary>Lancers par tour des capacités qui soignent une alliée (🔒 Temporalité : chaque soin raccourcit les recharges de la carte soignée).</summary>
    public double AllyHealCastsPerTurn { get; set; }
    /// <summary>Soins par tour sur elle-même seule.</summary>
    public double SelfHealPerTurn { get; set; }
    /// <summary>Résistance donnée aux alliées (pas à elle seule), Cœur de résistance compris (🟡 sur 5 tours).</summary>
    public double TeamResistanceGiven { get; set; }
    /// <summary>Résistance qu'elle se donne à elle seule (ex. Blindage, talent qui vise « Self »).</summary>
    public double SelfResistanceGiven { get; set; }
    /// <summary>Elle pose un bouclier sur une alliée (pas sur elle seule).</summary>
    public bool AllyShields { get; set; }
    /// <summary>🔒 Berserk : % de dégâts <b>et de soins</b> en plus pour toutes les cartes de son joueur (elle comprise).</summary>
    public double TeamPowerBoost { get; set; }
    /// <summary>🔒 Fumée : après chacun de ses coups, les cartes de son joueur changent de place et sont cachées.</summary>
    public bool HidesTeam { get; set; }
    /// <summary>🔒 Temporalité sur elle : ses soins raccourcissent les recharges des alliées soignées (ses coups, celles des adverses).</summary>
    public bool HealsAccelerate { get; set; }
    /// <summary>Poison, Gel, Silence ou Éternité sur elle : ses soins font du tort aux alliées soignées.</summary>
    public bool HealsHarm { get; set; }
    /// <summary>Ce qui la protège elle-même (bouclier, Ténacité, Phénix, Cœur vital, Soin primitif, Immunité, Camouflage, Renvoi,
    /// Vol de vie, soins et résistance sur elle seule) : 0 = rien.</summary>
    public double SelfCare { get; set; }
    /// <summary>🔒 Contrecoup : elle subit une part des dégâts qu'elle inflige (besoin de protection en plus).</summary>
    public double SelfRecoil { get; set; }
    /// <summary>🔒 Multiplicateur : ses niveaux d'élément comptent × cette valeur (1 = sans).</summary>
    public double LevelMultiplier { get; set; } = 1;
    /// <summary>🔒 AoE : part de ses dégâts qui touche aussi les voisines de la cible.</summary>
    public double SplashShare { get; set; }
    /// <summary>Niveaux par tour dans tous les éléments en plus (🔒 Mimétisme, Cimetière ; 🟡 fréquence estimée).</summary>
    public double ExtraLevelsAll { get; set; }
    /// <summary>Spamtons par tour donnés en plus du revenu (effets, Pays des Spams).</summary>
    public double ExtraSpamtons { get; set; }
    /// <summary>Ses dégâts dépendent des Spamtons de son joueur (🔒 useCasterSpamton).</summary>
    public bool SpamtonDamage { get; set; }
    /// <summary>Accélération donnée aux alliées : recharges raccourcies, et soins avec Temporalité.</summary>
    public double AllyTempo => GivesTempo + (HealsAccelerate && !HealsHarm ? AllyHealCastsPerTurn : 0);
    /// <summary>Soins utiles aux alliées (soins qui font du tort exclus).</summary>
    public double AllyHealUseful => HealsHarm ? 0 : AllyHealPerTurn;
    private bool _selfAbility;
    private double _abilityMiss;
    private bool _startOfGame;
    private bool _abilityHealsAlly;

    // ================================================================ calcul

    private static readonly ConcurrentDictionary<(SimKnowledge, string, string?), CardSheet> Cache = new();

    /// <summary>Fiche d'une carte avec ce talent (avant la partie : capacités et Tox de départ des données).</summary>
    public static CardSheet Of(SimKnowledge kb, string cardId, string? talentId) =>
        Cache.GetOrAdd((kb, cardId, talentId), k =>
        {
            var c = kb.Card(k.Item2);
            var abilities = c.Abilities.Where(kb.HasAbility).Select(kb.Ability);
            var talents = k.Item3 is { } t && kb.Talent(t) is { } td ? [td] : Array.Empty<AbilityDef>();
            var innate = c.InnatePassives.Select(kb.Tox).OfType<ToxDef>();
            var sheet = Build(kb, c.Id, k.Item3, c.Element, c.Hp, c.GoldIncome, abilities, talents, innate);
            // Talent qui change la carte en une carte au hasard au début de la partie (Imprudent) : ses capacités et Tox de
            // départ ne seront jamais joués ; seul l'effet du talent compte (remarque de l'utilisateur du 05/12/2026).
            if (talents.Length > 0 && !sheet.Innate.Any(t => t.StartsWith("Metamorph", StringComparison.Ordinal))
                && sheet.OwnTox.Keys.Any(t => t.StartsWith("Metamorph", StringComparison.Ordinal)))
                sheet = Build(kb, c.Id, k.Item3, c.Element, c.Hp, c.GoldIncome, [], talents, []);
            return sheet;
        });

    /// <summary>Fiche d'une carte en jeu (capacités et Tox actuels : une carte peut en gagner ou en perdre).</summary>
    /// <remarks>Gardée en mémoire selon ce qui la décide (carte, élément, PV max, revenu, capacités, talents, Tox) : la recherche
    /// en demande des milliers par décision. Une fiche n'est jamais modifiée après son calcul.</remarks>
    public static CardSheet Of(SimKnowledge kb, CardState card)
    {
        var key = new System.Text.StringBuilder(card.Def.Id).Append('|').Append(card.Element).Append('|').Append(card.HpMax).Append('|').Append(card.Income);
        foreach (var a in card.Abilities) key.Append("|a").Append(a.Def.Id);
        foreach (var t in card.Talents) key.Append("|t").Append(t.Def.Id);
        foreach (var t in card.Toxes) key.Append("|x").Append(t.Def.AssetName);
        var cache = StateCache.GetValue(kb, _ => new ConcurrentDictionary<string, CardSheet>());
        if (cache.Count > 200_000) cache.Clear();
        return cache.GetOrAdd(key.ToString(), _ => Build(kb, card.Def.Id, null, card.Element, card.HpMax, card.Income, card.Abilities.Select(a => a.Def),
            card.Talents.Select(t => t.Def), card.Toxes.Select(t => t.Def)));
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SimKnowledge, ConcurrentDictionary<string, CardSheet>> StateCache = new();

    private static CardSheet Build(SimKnowledge kb, string id, string? talent, string element, int hp, int income,
        IEnumerable<AbilityDef> abilities, IEnumerable<AbilityDef> talents, IEnumerable<ToxDef> innate)
    {
        var s = new CardSheet { CardId = id, TalentId = talent, Element = element, Hp = hp, SpamtonsPerTurn = income };
        foreach (var t in innate)
        {
            s.Innate.Add(t.StatusType);
            if (t.StatusType == "Poisoned") s._innatePoison += t.Value;
        }
        var seen = new HashSet<string>();
        foreach (var a in abilities) s.Walk(kb, a, 1.0 / Math.Max(1, a.Cooldown), seen);
        // Coups par tour échos compris (la lecture capacité par capacité ne voit chaque écho qu'à part).
        foreach (var a in abilities)
        {
            var hits = DamageLines(kb, a, 0, countTargets: false);
            s.HitsPerTurn = Math.Max(s.HitsPerTurn, hits / Math.Max(1, a.Cooldown));
            s.HitLines = Math.Max(s.HitLines, (int)Math.Round(hits));
        }
        foreach (var a in abilities) s.DamageLinesPerTurn = Math.Max(s.DamageLinesPerTurn, DamageLines(kb, a, 0) / Math.Max(1, a.Cooldown));
        foreach (var t in talents)
        {
            // Talents : début de partie = une seule fois (noté à part) ; début de tour = chaque tour ; autres déclencheurs
            // (mort, dégâts reçus…) 🟡 comptés pour un quart de tour.
            var f = t.Trigger switch { "StartOfGame" => 0.0, "StartOfTurn" => 1.0, _ => 0.25 };
            if (t.Trigger == "StartOfGame") s.AtStart.Add(t.Id);
            s.Walk(kb, t, f, seen, startOfGame: t.Trigger == "StartOfGame");
        }
        foreach (var tox in s.Innate)
        {
            if (tox == "Protection") { s.Taunts = true; s.TauntUptime = 1; }
            if (tox == "Shield") s.Shields = true;
        }
        foreach (var t in innate.Where(t => t.StatusType == "CoeurElement"))
            s.HeartLevels[t.Element ?? element] = s.HeartLevels.GetValueOrDefault(t.Element ?? element) + t.Value;
        var bag = innate.Where(t => t.StatusType == "SacDeFrappe").Sum(t => t.Value) + (s.GivesTox.Contains("SacDeFrappe") ? 1 : 0);
        s.BagLevels = 0.5 * bag;
        foreach (var t in innate) s.OwnTox[t.StatusType] = s.OwnTox.GetValueOrDefault(t.StatusType) + t.Value;
        s.ReadOwnTox(income);
        s.ScoreRoles();
        return s;
    }

    /// <summary>🟡 Tour moyen d'une partie (effets qui s'accumulent à chaque tour).</summary>
    private const double MeanTurn = 5;

    /// <summary>
    /// Ce que ses Tox changent pour le Cuisinier (🔒 effets du duel, voir <see cref="ToxProfiles"/>) ; les
    /// effets qui ne changent que sa force (Brut, Érosion, Reset, Revanche, Bomba, Mystère…) sont joués par le simulateur et
    /// comptent dans les duels, pas dans les besoins.
    /// </summary>
    private void ReadOwnTox(int income)
    {
        double V(string t) => OwnTox.GetValueOrDefault(t);
        bool Has(string t) => OwnTox.ContainsKey(t);
        TeamPowerBoost += V("Berserk");
        TeamResistanceGiven += V("CoeurResistance") * MeanTurn;
        if (Has("Smoked") && Hits) HidesTeam = true;
        if (Has("Temporality")) HealsAccelerate = true;
        if (Has("Poisoned") || Has("Frozen") || Has("Silenced") || Has("Eternity")) HealsHarm = true;
        // 🔒 Inversement : ses dégâts soignent la carte visée (une alliée) et ses soins blessent ; le Tox peut être retiré, la
        // carte garde donc les deux rôles.
        if (Has("Inversement") && Hits)
        {
            AllyHealPerTurn += DamagePerTurn;
            AllyHealCastsPerTurn += HitsPerTurn / Math.Max(1, HitLines);
        }
        if (Has("Multiplicator")) LevelMultiplier = Math.Max(1, V("Multiplicator"));
        if (Has("Aoe")) SplashShare = V("Aoe") / 100.0;
        if (Has("ContreCoup")) SelfRecoil = V("ContreCoup") / 100.0;
        if (Has("Mimetisme")) ExtraLevelsAll += 0.5;                      // 🟡 l'adversaire gagne des niveaux presque chaque tour
        if (Has("Cimetierre")) ExtraLevelsAll += V("Cimetierre") * 0.25;   // 🟡 une mort tous les 4 tours
        ExtraSpamtons += V("SpamLand") + Math.Max(0, SpamtonsPerTurn - income);
        SelfCare += (Has("Shield") ? 0.5 : 0) + 0.3 * new[] { "Tenacite", "Phoenix", "CoeurVital", "SoinPrimitif", "ImunityStatus",
            "SolCamouflage", "Renvoie", "LifeSteal" }.Count(Has)
            + Half(SelfHealPerTurn, 25) + Half(SelfResistanceGiven, 15);
    }

    private static double Half(double x, double half) => x <= 0 ? 0 : x / (x + half);

    private enum Side { Ally, Enemy, Any }

    /// <summary>Nombre de lignes de dégâts d'un lancer (cibles multipliées si <paramref name="countTargets"/>), échos compris (une même capacité d'écho compte à chaque fois qu'elle revient).</summary>
    private static double DamageLines(SimKnowledge kb, AbilityDef a, int depth, bool countTargets = true)
    {
        if (depth > 8) return 0;
        var pick = a.FiltersTarget.Select(kb.Filter).Where(f => f?.Class == "FilterRandom").Select(f => f!.Int("amount", 1)).DefaultIfEmpty(0).Min();
        double n = 0;
        foreach (var act in a.Actions)
        {
            if (kb.Effect(act.Effect) is not { } e) continue;
            if (e.Class is not ("EffectDamage" or "EffectDamageAll" or "EffectDamageWithCardElement" or "EffectDamageCasterHP" or "EffectDamageOnShield" or "EffectStealMaxHPWithDamage")) continue;
            if (e.Class == "EffectDamage" && SideOf(kb, a, act) == Side.Ally) continue;
            var whole = a.Target == "AllCardsBoard" || e.Class == "EffectDamageAll";
            n += whole && countTargets ? (pick > 0 ? Math.Min(BoardTargets, pick) : BoardTargets) : 1;
        }
        var chain = a.ChainAbilities.Where(kb.HasAbility).Select(id => DamageLines(kb, kb.Ability(id), depth + 1, countTargets)).ToList();
        if (chain.Count > 0) n += a.Target == "ChoiceSelector" ? chain.Average() : chain.Sum();
        foreach (var id in a.ComboAbilities.Where(kb.HasAbility)) n += DamageLines(kb, kb.Ability(id), depth + 1, countTargets);
        return n;
    }

    private static Side SideOf(SimKnowledge kb, AbilityDef a, ActionDef act)
    {
        if (a.Target is "Self" or "PlayerSelf") return Side.Ally;
        if (a.Target == "PlayerOpponent") return Side.Enemy;
        foreach (var id in (act.Condition is { } c ? [c] : Array.Empty<string>()).Concat(a.ConditionsTarget))
            if (kb.Condition(id) is { Class: "ConditionOwner" or "ConditionOwnerAI" } cond)
                return cond.Int("oper") == 1 ? Side.Enemy : Side.Ally;
        return Side.Any;
    }

    /// <summary>
    /// Camp visé par un joueur humain : 🔒 les conditions « ai_is_enemy » / « ai_is_ally » (ConditionOwnerAI) ne s'appliquent
    /// qu'à l'IA du jeu ; un joueur peut viser l'autre camp (ex. remonter une alliée à 75 % de ses PV max).
    /// </summary>
    private static Side HumanSide(SimKnowledge kb, AbilityDef a, ActionDef act)
    {
        if (a.Target is "Self" or "PlayerSelf") return Side.Ally;
        if (a.Target == "PlayerOpponent") return Side.Enemy;
        foreach (var id in (act.Condition is { } c ? [c] : Array.Empty<string>()).Concat(a.ConditionsTarget))
            if (kb.Condition(id) is { Class: "ConditionOwner" } cond)
                return cond.Int("oper") == 1 ? Side.Enemy : Side.Ally;
        return Side.Any;
    }

    private static double Mean(ActionDef act) => (act.Min + (double.IsNaN(act.Max) ? act.Min : act.Max)) / 2;

    private void Walk(SimKnowledge kb, AbilityDef a, double perTurn, HashSet<string> seen, bool startOfGame = false)
    {
        if (!seen.Add(a.Id)) return;
        var deals = false;
        var maxTargets = 0;
        var lines = 0;
        foreach (var cost in a.Costs)
        {
            if (kb.Cost(cost.Cost) is { Class: "CostDataElement" } brick && brick.Link("team") is { } team)
            {
                LevelsUsed.Add(team);
                // 🔒 valeur 0 = dépense tous les niveaux de l'élément (il en faut au moins 1).
                LevelCost[team] = LevelCost.GetValueOrDefault(team) + Math.Max(1, cost.Value) * perTurn;
                LevelCostPerCast[team] = Math.Max(LevelCostPerCast.GetValueOrDefault(team), Math.Max(1, cost.Value));
            }
            if (kb.Cost(cost.Cost) is { Class: "CostDataHP" }) SelfHpCost += cost.Value * perTurn;
        }
        var cd = perTurn > 0 && perTurn <= 1 ? Math.Max(1, (int)Math.Round(1 / perTurn)) : 1;
        // 🔒 Filtre « au hasard » (FilterRandom, Duel.Cast ApplyFilters) : parmi les cartes visées, seules N tirées au hasard sont
        // touchées. Une capacité « tout le plateau » avec ce filtre ne touche qu'une carte (06/12/2026 : avant, comptée sur 4).
        var randomPick = a.FiltersTarget.Select(kb.Filter).Where(f => f?.Class == "FilterRandom").Select(f => f!.Int("amount", 1)).DefaultIfEmpty(0).Min();
        var allTargets = a.Target.StartsWith("All", StringComparison.Ordinal) && (randomPick == 0 || randomPick >= BoardTargets);
        _randomAlly = randomPick > 0 && a.Target.StartsWith("All", StringComparison.Ordinal);
        _selfAbility = a.Target is "Self";
        _abilityMiss = a.ChanceOfMiss;
        _startOfGame = startOfGame;
        _abilityHealsAlly = false;
        foreach (var act in a.Actions)
        {
            if (kb.Effect(act.Effect) is not { } e) continue;
            var side = SideOf(kb, a, act);
            var v = Mean(act);
            if (!double.IsNaN(act.Max) && act.Max > act.Min && e.Class is "EffectDamage" or "EffectDamageAll" or "EffectHeal")
                Spread += (act.Max - act.Min) / 2 * perTurn;
            var any = act.Element ?? "*";
            // 🟡 Attaque sur tout le plateau : comptée sur 4 cartes adverses.
            var targets = (a.Target == "AllCardsBoard" && allTargets) || e.Class == "EffectDamageAll" ? BoardTargets
                : a.Target == "AllCardsBoard" ? Math.Min(BoardTargets, randomPick) : 1;
            void Hit(string el, bool scaled)
            {
                maxTargets = Math.Max(maxTargets, targets);
                lines++;
                var amount = Math.Max(0, v) * perTurn * _repeat;
                Damage[el] = Damage.GetValueOrDefault(el) + amount * targets;
                PowerByCooldown[cd] = PowerByCooldown.GetValueOrDefault(cd) + amount * targets;
                if (scaled) { LevelsUsed.Add(el); LevelWeight[el] = LevelWeight.GetValueOrDefault(el) + amount; }
                deals = true;
            }
            switch (e.Class)
            {
                case "EffectDamage":
                    if (side == Side.Ally)
                    {
                        if (e.Bool("mustUseElement") && !e.Bool("useCasterSpamton")) LevelsUsed.Add(any);   // 🔒 le niveau compte quand même
                        break;
                    }
                    if (a.Target == "AllCardsBoard" && allTargets) HitsAll = true;
                    // 🔒 Dégâts = Spamtons du lanceur ; 🟡 estimés à 50 (valeur typique en cours de partie).
                    if (e.Bool("useCasterSpamton")) { v = TypicalSpamtons; SpamtonDamage = true; }
                    Hit(any, e.Bool("mustUseElement") && !e.Bool("useCasterSpamton"));
                    break;
                case "EffectDamageAll":
                    HitsAll = true;
                    Hit(any, true);
                    break;
                case "EffectDamageWithCardElement": Hit(OwnElement, true); break;
                case "EffectDamageCasterHP":
                    // 🔒 Dégâts + (PV max − PV) ÷ 2 du lanceur (ComputeDamage, UseCasterHp) : elle profite des PV max gagnés.
                    DamageFromMissingHp = true;
                    Hit(any, true);
                    break;
                case "EffectDamageOnShield" or "EffectStealMaxHPWithDamage": Hit(any, true); break;
                case "EffectDamageOpponentHPmax":
                    Hit(any, false);
                    PercentHpDamage += Math.Max(0, v) * perTurn * targets;
                    break;
                case "EffectSetHP" when side != Side.Ally && v < 100:
                    HpCutPerTurn += (100 - v) / 100.0 * perTurn;
                    PowerByCooldown[cd] = PowerByCooldown.GetValueOrDefault(cd) + TypicalHp * (100 - v) / 100.0 * perTurn;
                    if (HumanSide(kb, a, act) != Side.Enemy) LiftsAllyTo = Math.Max(LiftsAllyTo, v);
                    break;
                case "EffectDestroy" when side != Side.Ally:
                    DestroysPerTurn += perTurn;
                    PowerByCooldown[cd] = PowerByCooldown.GetValueOrDefault(cd) + TypicalHp * perTurn;
                    break;
                case "EffectHealCasterWithTargetMaxHP":
                    SelfHpGain = true;
                    SelfHpGrowth += 100 * perTurn;   // 🟡 ordre de grandeur des PV max volés
                    break;
                case "EffectHeal" or "EffectHealPVMAX":
                {
                    var healed = Math.Max(0, v) * perTurn * _repeat * ((a.Target == "AllCardsBoard" && allTargets) || e.Int("targetType") == 40 ? BoardTargets : 1);
                    HealPerTurn += healed;
                    // Soin sur elle seule : capacité qui vise « Self », ou effet « soigne le lanceur » (🔒 noms des effets).
                    if (_selfAbility || act.Effect is "healCaster" or "healCasterWithoutElement" or "healPVmaxCaster" || side == Side.Enemy)
                        SelfHealPerTurn += side == Side.Enemy ? 0 : healed;
                    else { AllyHealPerTurn += healed; _abilityHealsAlly = true; }
                }
                    if (e.Class == "EffectHeal" && act.Effect != "healCasterWithoutElement")
                    {
                        LevelsUsed.Add(any);
                        LevelWeight[any] = LevelWeight.GetValueOrDefault(any) + Math.Max(0, v) * perTurn * _repeat;
                    }
                    break;
                case "EffectAddSpamton" when side != Side.Enemy:
                    SpamtonsPerTurn += Math.Max(0, v) * perTurn;
                    break;
                case "EffectAddSpamtonGeneration":
                    SpamtonsPerTurn += Math.Max(0, v);
                    break;
                case "StealSpamton":
                    SpamtonsPerTurn += Math.Max(0, v) * perTurn;
                    break;
                case "EffectStealElement":
                    EnemyLevelsDrain += Math.Max(0, v) * perTurn;
                    // Vole des niveaux d'un élément précis : il compte comme une génération de cet élément (06/12/2026, remarque de l'utilisateur).
                    Generates[any] = Generates.GetValueOrDefault(any) + Math.Max(0, v) * perTurn;
                    break;
                case "EffectAddCooldown":
                    if (e.Int("targetToModify") == 20 && a.Target == "AllCardsBoard" && allTargets && v > 0) SlowsWholeBoard = true;
                    if (e.Int("targetToModify") == 20 && a.Target is "SelectTarget" && v < 0 && side != Side.Enemy) GivesTempo += -v * perTurn;
                    // 🔒 targetToModify 20 = la carte visée, sinon le lanceur. Visée sans condition : le joueur vise le bon camp (🟡).
                    if (e.Int("targetToModify") == 20 && (side == Side.Enemy || (side == Side.Any && v > 0)))
                        EnemyCooldown += Math.Max(0, v) * perTurn;
                    break;
                case "EffectAddPassive" when e.Link("modificatorToAdd") is { } given && kb.Tox(given) is { } gt:
                    GivesTox.Add(gt.StatusType);
                    // Cœur posé sur elle-même au début de la partie (talent) : comme un Cœur de départ.
                    if (gt.StatusType == "CoeurElement" && startOfGame && a.Target == "Self")
                        HeartLevels[gt.Element ?? Element] = HeartLevels.GetValueOrDefault(gt.Element ?? Element) + gt.Value;
                    if (gt.StatusType == "ImunityStatus" && side != Side.Enemy) GivesImmunity = true;
                    if (gt.StatusType == "Temporality" && side != Side.Enemy && !startOfGame)
                    {
                        if (allTargets) TeamTempo = true;
                        else if (!_selfAbility) GivesTempoTox = true;
                    }
                    // Tox posé sur elle-même au début de la partie (talent) : compte comme un Tox de départ. Tox d'équipe posé sur
                    // une alliée : il agit pour tout son joueur, où qu'il soit. Bouclier posé sur une alliée : protection donnée.
                    if (startOfGame && a.Target == "Self")
                        OwnTox[gt.StatusType] = OwnTox.GetValueOrDefault(gt.StatusType) + gt.Value;
                    else if (side != Side.Enemy && !_selfAbility)
                    {
                        if (gt.StatusType is "Berserk" or "CoeurResistance" or "SpamLand" or "Mimetisme" or "Cimetierre")
                            OwnTox[gt.StatusType] = OwnTox.GetValueOrDefault(gt.StatusType) + gt.Value * (startOfGame ? 1 : Math.Min(1, perTurn * MeanTurn));
                        if (gt.StatusType == "Shield") AllyShields = true;
                    }
                    break;
                case "EffectAddAllStat" or "EffectAddStat" or "EffectAddStatPerLaunch":
                    Growth(e, act, v, perTurn);
                    // 🔒 PV max augmentés selon le niveau de l'élément de l'action.
                    if (e.Int("StatToModify") == 100 && act.Element is { } hpEl) LevelsUsed.Add(hpEl);
                    _teamWide = allTargets;
                    _abilityId = a.Id;
                    _perTurn = startOfGame ? 0 : perTurn;
                    Stat(e, act, side, v, startOfGame ? 1 : perTurn);
                    break;
            }
        }
        foreach (var p in a.Passives)
            if (kb.Tox(p) is { } t)
            {
                OnHit.Add(t.StatusType);
                if (t.StatusType == "Protection")
                {
                    Taunts = true;
                    TauntUptime = Math.Min(1, TauntUptime + (perTurn > 0 ? perTurn * Math.Max(2, a.Duration) / 2.0 : 0.1));
                }
                if (t.StatusType == "Shield") Shields = true;
                // Bouclier porté par une capacité qui ne frappe pas et ne vise pas elle seule : posé sur une alliée.
                if (t.StatusType == "Shield" && !_selfAbility && !deals) AllyShields = true;
                if (t.StatusType == "Shield" && _selfAbility) SelfCare += 0.5;
            }
        if (_abilityHealsAlly) AllyHealCastsPerTurn += perTurn;
        HitLines = Math.Max(HitLines, lines);
        HitsPerTurn = Math.Max(HitsPerTurn, lines * perTurn);
        if (a.FreezeOnlyOnCrit && (a.Passives.Any() || a.Actions.Any(x => kb.Effect(x.Effect)?.Class is "EffectAddCooldown"))) ControlOnCrit = true;
        // 🔒 Effet lors d'un coup critique : Tox posés seulement sur critique (freezeOnlyOnCrit), ou action à condition
        // « was_critick » / « was_critick_previous_hit ».
        var poisonOnCrit = a.PoisonOnlyOnCrit && a.Passives.Any(p => kb.Tox(p)?.StatusType == "Poisoned");   // 1.34
        if ((a.FreezeOnlyOnCrit && (a.Passives.Any() || a.Actions.Count > 1)) || poisonOnCrit
            || a.Actions.Any(x => x.Condition is "was_critick" or "was_critick_previous_hit"))
        {
            EffectOnCrit = true;
            // Capacité sur tout le plateau sans condition de camp : l'effet du critique touche aussi l'adversaire (05/12/2026).
            if (a.Target == "AllCardsBoard" && a.ConditionsTarget.Count == 0) CritEffectBothSides = true;
        }
        if (deals && a.Costs.Any(c => kb.Cost(c.Cost) is { Class: "CostDataElement" })) CostlyAttack = true;
        if (deals)
        {
            CritRatio = Math.Max(CritRatio, a.CritDamageRatio);
            CritChance = Math.Max(CritChance, a.ChanceOfCrit);
            // 🔒 Raté : tirage seulement pour les actions qui l'utilisent (useMissRoll), chance de la capacité.
            if (a.ChanceOfMiss > 0 && a.Actions.Any(x => x.UseMissRoll && !(kb.Rules132 && kb.Effect(x.Effect)?.Class == "EffectDamageAll"))) MissChance = Math.Max(MissChance, a.ChanceOfMiss);   // 1.32 : une attaque sur tout le plateau ne rate jamais
            // 🔒 Poison à chaque coup : Tox de départ + Tox porté par la capacité (% des PV max de la cible, 6 tours).
            // 🔒 1.34 « poisonOnlyOnCrit » : compté selon la chance qu'au moins un coup de l'attaque soit critique.
            var poisonChance = poisonOnCrit ? 1 - Math.Pow(1 - Math.Clamp(a.ChanceOfCrit, 0, 100) / 100, Math.Max(1, lines)) : 1;
            var pct = _innatePoison + a.Passives.Select(kb.Tox).Where(t => t?.StatusType == "Poisoned").Sum(t => t!.Value) * poisonChance;
            if (pct > 0)
            {
                var upkeep = Math.Min(1.0, 6.0 / Math.Max(1, a.Cooldown) * (perTurn > 0 ? 1 : 0));
                var poison = pct / 100.0 * TypicalHp * maxTargets * upkeep;
                if (poison > PoisonPerTurn) { Damage["poison"] = Damage.GetValueOrDefault("poison") - PoisonPerTurn + poison; PoisonPerTurn = poison; }
            }
        }
        // Capacité à choix : une seule des options est jouée à chaque lancer (05/12/2026, remarque de l'utilisateur).
        var options = a.Target == "ChoiceSelector" ? Math.Max(1, a.ChainAbilities.Count(kb.HasAbility)) : 1;
        foreach (var chain in a.ChainAbilities.GroupBy(id => id))
        {
            if (!kb.HasAbility(chain.Key)) continue;
            var before = _repeat;
            if (a.Target != "ChoiceSelector") _repeat *= chain.Count();
            // Les bonus donnés à une carte visée gardent le groupe de choix : c'est le joueur qui choisit l'option, le Cuisinier
            // répartit les lancers entre les options qui servent (et non plus une part égale pour chacune).
            var (group0, options0) = (_choiceGroup, _choiceOptions);
            if (a.Target == "ChoiceSelector") { _choiceGroup = a.Id; _choiceOptions = options; }
            Walk(kb, kb.Ability(chain.Key), perTurn / options, seen, startOfGame);
            (_choiceGroup, _choiceOptions) = (group0, options0);
            _repeat = before;
        }
        foreach (var id in a.ComboAbilities)
            if (kb.HasAbility(id)) Walk(kb, kb.Ability(id), perTurn, seen, startOfGame);
    }

    /// <summary>
    /// Étape 2 : ce que la carte se donne à elle-même (🔒 EffectAddStat, targetToModify 1 = le lanceur) et la hausse d'un bonus à
    /// chaque utilisation (🔒 ratioNumberActivation : valeur + ratio × nombre d'utilisations).
    /// </summary>
    private void Growth(BrickDef e, ActionDef act, double v, double perTurn)
    {
        var stat = e.Int("StatToModify");
        if (e.Class == "EffectAddStat" && e.Int("targetToModify") == 1)
        {
            if (stat == 92) { SelfDamageGrowth += v * perTurn * perTurn; SelfBaseGiven += v * perTurn; }
            if (stat == 100 && v > 0) SelfHpGrowth += v * perTurn;   // une perte de ses propres PV max n'aide personne (05/12/2026)
            if (stat == 25) SelfCritGrowth += v * perTurn;
        }
        if (e.Class == "EffectAddAllStat" && e.Int("targetToModify") != 10 && stat == 25 && v > 0) { TeamCritPerTurn += v * perTurn; if (perTurn > 0) TeamCritFirstCast += v; }
        if (e.Class == "EffectAddAllStat" && e.Int("targetToModify") != 10 && stat == 1 && e.Int("ratioNumberActivation") is var r and > 0)
        {
            var el = e.Bool("randomTeam") ? "*" : e.Bool("useCardTypeForDamage") ? OwnElement : act.Element ?? "*";
            GenerationGrowth[el] = GenerationGrowth.GetValueOrDefault(el) + r * perTurn * perTurn;
        }
    }

    /// <summary>🔒 Codes de statistique des effets du duel.</summary>
    private void Stat(BrickDef e, ActionDef act, Side side, double v, double perTurn)
    {
        var stat = e.Int("StatToModify");
        // 🔒 Camp touché : EffectAddAllStat → targetToModify 10 = joueur adverse, sinon son joueur ; EffectAddStat →
        // targetToModify 1 = le lanceur, sinon la carte visée. Carte visée sans condition de camp : 🟡 le joueur vise le camp
        // où l'effet aide (bonus sur une alliée, malus sur une adverse ; pour les ratés, l'inverse).
        var helpsWhenPositive = stat != 70;
        bool mine = e.Class == "EffectAddAllStat" ? e.Int("targetToModify") != 10
            : e.Int("targetToModify") == 1 || side switch { Side.Ally => true, Side.Enemy => false, _ => (v > 0) == helpsWhenPositive };
        var gain = v * perTurn;
        // 🔒 EffectAddStat avec targetToModify 1 : la carte se le donne à elle-même (n'aide pas ses alliées).
        var self = e.Class == "EffectAddStat" && e.Int("targetToModify") == 1;
        // Donné à toute l'équipe d'un coup : EffectAddAllStat, ou capacité qui vise tout le plateau.
        var team = !self && (e.Class == "EffectAddAllStat" || _teamWide);
        switch (stat)
        {
            case 1:   // niveau d'élément (sans élément : tous les éléments)
                var el = e.Bool("randomTeam") ? "*" : e.Bool("useCardTypeForDamage") ? OwnElement : act.Element ?? "*";
                if (mine && v > 0) Generates[el] = Generates.GetValueOrDefault(el) + gain;
                if (mine && v > 0) GenerationCasts[el] = Math.Max(GenerationCasts.GetValueOrDefault(el), _startOfGame ? 1 : perTurn);
                if (mine && v > 0 && _startOfGame) GenerationAtStart[el] = GenerationAtStart.GetValueOrDefault(el) + gain;
                else if (!mine && v < 0) EnemyLevelsDrain += -gain;
                break;
            case 25:
                if (mine && v > 0) GivesCrit += v;
                if (mine && v > 0 && team) { TeamCritGiven += v; TeamCritRate += v * _perTurn; }
                if (mine && v > 0 && self) SelfCritGiven += v;
                if (mine && v > 0 && !self && !team) Package().Crit += v;
                break;
            case 40: if (mine && v > 0) GivesCritRatio += v; break;
            case 70:
                if (!mine && v > 0) EnemyMiss += v;
                else if (mine && v < 0)
                {
                    // Précision gagnée en milieu de partie (05/12/2026, remarque de l'utilisateur) : le bonus s'ajoute à chaque
                    // lancer (lancers par tour × tour moyen) et seulement si le lancer touche (🔒 useMissRoll : chance de rater de la
                    // capacité). Ex. un bonus de 3 chaque tour à 75 % de précision ≈ 2,25 par tour.
                    var hit = act.UseMissRoll ? 1 - _abilityMiss / 100.0 : 1;
                    var acc = _startOfGame ? -v : -v * perTurn * hit * MeanTurn;
                    GivesAccuracy += acc;
                    if (self) SelfAccuracyGiven += acc;
                    if (team) { TeamAccuracyGiven += acc; if (_startOfGame) TeamAccuracyAtStart += acc; }
                    if (!self && !team) Package().Accuracy += acc;
                }
                break;
            case 92:
                if (mine && v > 0) GivesBaseDamage += gain;
                if (mine && v > 0 && team) { TeamBaseDamageGiven += gain; if (_startOfGame) TeamBaseDamageAtStart += gain; }
                if (mine && v > 0 && !self && !team) Package().BaseDamage += gain;
                break;
            case 100: if (mine && v > 0) GivesHpMax += gain; break;
            case 120:
                if (mine && v > 0) GivesResistance += v;
                if (mine && v > 0 && (self || _selfAbility)) SelfResistanceGiven += v;
                else if (mine && v > 0) TeamResistanceGiven += v;
                else if (!mine && v < 0)
                {
                    EnemyResistanceDown += -v;
                    var rel = act.Element ?? "*";
                    EnemyResistanceDownBy[rel] = EnemyResistanceDownBy.GetValueOrDefault(rel) + -v;
                }
                break;
        }
    }

    /// <summary>Notes brutes des rôles (🟡 pondérations de notre choix ; comparées ensuite aux autres cartes).</summary>
    private void ScoreRoles()
    {
        static double Sat(double x, double half) => x <= 0 ? 0 : x / (x + half);
        // 🟡 Une destruction vaut 800 dégâts (ordre de grandeur des PV d'une carte).
        RoleRaw[CardRole.Finisher] = DamagePerTurn * (HitsAll ? 1.5 : 1) * (1 + (CritRatio - 1) * CritChance / 100) + 800 * DestroysPerTurn + 800 * HpCutPerTurn;
        RoleRaw[CardRole.Engine] = Sat(Generates.Values.Sum(), 1) + Sat(SpamtonsPerTurn, 15);
        RoleRaw[CardRole.Protector] = (Taunts ? 1 : 0) + (Shields ? 0.5 : 0) + Sat(HealPerTurn, 20) + Sat(GivesResistance, 20)
            + (Innate.Any(t => t is "Tenacite" or "Phoenix" or "CoeurVital" or "SoinPrimitif") ? 0.3 : 0);
        RoleRaw[CardRole.Support] = Sat(GivesCrit, 15) + Sat(GivesCritRatio, 0.5) + Sat(GivesBaseDamage, 5) + Sat(GivesHpMax, 20)
            + Sat(GivesAccuracy, 10);
        RoleRaw[CardRole.Control] = OnHit.Count(t => t is "Frozen" or "Silenced" or "Smoked" or "Eternity" or "Disparition") * 0.6
            + Sat(EnemyMiss, 15) + Sat(EnemyCooldown, 0.5) + Sat(DestroysPerTurn, 0.1) + Sat(EnemyLevelsDrain, 1) + Sat(EnemyResistanceDown, 15)
            + (OnHit.Contains("Poisoned") || Innate.Contains("Poisoned") ? 0.3 : 0);
    }
}

/// <summary>Rôles de toutes les cartes : chaque note brute est comparée à celle des autres cartes (rang de 0 à 1).</summary>
public sealed class CardRoles
{
    private static readonly ConcurrentDictionary<SimKnowledge, CardRoles> Cache = new();
    private readonly Dictionary<CardRole, double[]> _sorted;

    /// <summary>🟡 Une carte a un rôle si sa note dépasse celle de 70 % des cartes (et n'est pas nulle).</summary>
    public const double Threshold = 0.70;

    public static CardRoles For(SimKnowledge kb) => Cache.GetOrAdd(kb, k => new CardRoles(k));

    private CardRoles(SimKnowledge kb)
    {
        var sheets = kb.Cards.Select(c => CardSheet.Of(kb, c.Id, null)).ToList();
        _sorted = Enum.GetValues<CardRole>().ToDictionary(r => r, r => sheets.Select(s => s.RoleRaw[r]).Order().ToArray());
    }

    /// <summary>Rang de la note (0 = la plus faible des cartes, 1 = la plus forte).</summary>
    public double Rank(CardSheet s, CardRole r)
    {
        var all = _sorted[r];
        var v = s.RoleRaw[r];
        if (v <= 0) return 0;
        // Part des cartes dont la note est strictement plus faible (la carte ne se compte pas elle-même).
        return (double)all.Count(x => x < v) / all.Length;
    }

    /// <summary>Rôles de la carte, du plus marqué au moins marqué (à défaut, le plus marqué s'il dépasse 40 % des cartes).</summary>
    public IReadOnlyList<CardRole> Of(CardSheet s)
    {
        var ranks = Enum.GetValues<CardRole>().Select(r => (r, Rank(s, r))).OrderByDescending(x => x.Item2).ToList();
        var roles = ranks.Where(x => x.Item2 >= Threshold).Select(x => x.r).ToList();
        if (roles.Count == 0 && ranks[0].Item2 >= 0.4) roles.Add(ranks[0].r);
        return roles;
    }

    public static string Label(CardRole r) => r switch
    {
        CardRole.Finisher => "finisseuse",
        CardRole.Engine => "moteur",
        CardRole.Protector => "protectrice",
        CardRole.Support => "soutien",
        CardRole.Control => "contrôle",
        _ => r.ToString(),
    };
}
