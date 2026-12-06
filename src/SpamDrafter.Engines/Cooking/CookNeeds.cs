using System.Text.Json;
using System.Text.Json.Serialization;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Cooking;

/// <summary>Les besoins d'une carte (refonte du Cuisinier, D-120, étape 3).</summary>
public enum NeedKind
{
    /// <summary>Elle rate une partie de ses attaques : de la précision.</summary>
    Precision,
    /// <summary>Gros multiplicateur critique ou effet lors d'un coup critique : de la chance de critique.</summary>
    Critique,
    /// <summary>Dégâts ou soins calculés avec des niveaux d'élément : quelqu'un qui produit ces niveaux.</summary>
    NiveauxDegats,
    /// <summary>Capacités qui coûtent des niveaux d'élément : assez de production de <b>chaque</b> élément dépensé.</summary>
    Rythme,
    /// <summary>Plusieurs coups par tour : des dégâts de base.</summary>
    DegatsBase,
    /// <summary>Capacités à longue recharge : de l'accélération.</summary>
    Acceleration,
    /// <summary>Elle grossit en PV max : l'Immunité la protège.</summary>
    Immunite,
    /// <summary>Elle frappe fort avec peu de PV : provocation, bouclier, soins ou résistance.</summary>
    Protection,
    /// <summary>Elle réagit à une mort (ou détruit d'un coup) : une carte qui fait l'autre moitié du combo.</summary>
    ComboMort,
    /// <summary>Elle frappe dans un élément : une baisse de résistance adverse de cet élément.</summary>
    ResistanceAdverse,
    /// <summary>Ses dégâts grandissent avec ses PV manquants : des PV max en plus.</summary>
    PvMax,
    /// <summary>Ses dégâts dépendent des Spamtons de son joueur : des cartes qui en donnent en plus de leur revenu.</summary>
    Spamtons,
    /// <summary>Elle monte sa chance de critique (ou l'a déjà forte) : des dégâts critiques en plus (05/12/2026).</summary>
    DegatsCritiques,
}

/// <summary>Un besoin d'une carte : sa sorte, son poids (0 à 1, importance pour cette carte) et la raison, en clair.</summary>
public sealed record CardNeed(NeedKind Kind, double Weight, string Why);

/// <summary>
/// Correction d'une carte (fichier de données, D-120 ; faite à la demande de l'utilisateur quand il trouve une erreur ou un
/// manque) : poids remplacés (0 = besoin retiré), cartes qui répondent à un de ses besoins (cas par cas).
/// </summary>
public sealed class NeedCorrection
{
    public string? Nom { get; set; }
    /// <summary>Poids remplacés, par sorte de besoin (0 : la carte n'en a pas besoin).</summary>
    public Dictionary<NeedKind, double> Poids { get; set; } = new();
    /// <summary>Cartes (identifiants) qui répondent à un besoin, avec la part du besoin couverte (0 à 1).</summary>
    public Dictionary<NeedKind, Dictionary<string, double>> Aides { get; set; } = new();
    public string? Remarque { get; set; }
}

/// <summary>
/// Besoins des cartes et réponse d'un deck à ces besoins. Les poids viennent des données de la carte (notions générales, D-108)
/// puis du fichier de corrections (des données, pas du code). 🟡 Seuils de notre choix, à régler sur les 30 cartes de réglage.
/// </summary>
public static class CookNeeds
{
    public const string FileName = "besoins-cuisinier.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Fichier de corrections de la version (vide s'il n'existe pas).</summary>
    public static Dictionary<string, NeedCorrection> LoadCorrections(string knowledgeDir)
    {
        var path = Path.Combine(knowledgeDir, FileName);
        return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, NeedCorrection>>(File.ReadAllText(path), Json) ?? new() : new();
    }

    public static void SaveCorrections(string path, Dictionary<string, NeedCorrection> corrections) =>
        File.WriteAllText(path, JsonSerializer.Serialize(corrections, Json));

    /// <summary>Nombre de cartes capables de couvrir un besoin à partir duquel son poids est plein (réglage de l'outil, ≈ 10 % des cartes).</summary>
    public const int RareHelpers = 15;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SimKnowledge, Dictionary<string, HashSet<string>>> ResDown = new();

    /// <summary>Cartes du jeu qui baissent la résistance ennemie dans un élément où <paramref name="s"/> frappe (ou dans tous).</summary>
    private static int ResistanceHelpers(SimKnowledge kb, CardSheet s)
    {
        var byElement = ResDown.GetValue(kb, k =>
        {
            var d = new Dictionary<string, HashSet<string>>();
            foreach (var c in k.Cards)
                foreach (var (el, amt) in CardSheet.Of(k, c.Id, null).EnemyResistanceDownBy)
                    if (amt > 0) (d.TryGetValue(el, out var set) ? set : d[el] = new()).Add(c.Id);
            return d;
        });
        var ids = new HashSet<string>(byElement.GetValueOrDefault("*") ?? []);
        foreach (var el in s.Damage.Where(kv => kv.Value > 0).Select(kv => kv.Key))
            if (byElement.TryGetValue(el, out var set)) ids.UnionWith(set);
        ids.Remove(s.CardId);
        return ids.Count;
    }

    /// <summary>Besoins calculés depuis les données de la carte (avant correction).</summary>
    public static IReadOnlyList<CardNeed> Computed(SimKnowledge kb, string cardId, string? talentId)
    {
        var s = CardSheet.Of(kb, cardId, talentId);
        var needs = new List<CardNeed>();
        string P(double x) => x.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        if (s.MissChance > 0)
            needs.Add(new(NeedKind.Precision, Math.Min(1, s.MissChance / 30), $"rate {P(s.MissChance)} % de ses attaques"));
        // Effet du critique qui profite aussi à l'adversaire (attaque sur tout le plateau) : il ne compte pas (05/12/2026).
        var critEffect = s.EffectOnCrit && !s.CritEffectBothSides;
        if (s.Hits && (s.CritRatio > 2 || critEffect))
            needs.Add(new(NeedKind.Critique, critEffect ? 1 : Math.Min(1, (s.CritRatio - 1) / 3),
                critEffect ? "effet lors d'un coup critique" : $"critique ×{P(s.CritRatio)}"));
        // Et l'inverse : une carte qui monte sa chance de critique profite des dégâts critiques en plus (05/12/2026).
        if (s.Hits && (s.SelfCritGrowth > 0 || s.CritChance >= 30))
            needs.Add(new(NeedKind.DegatsCritiques, 0.5, s.SelfCritGrowth > 0 ? "monte sa chance de critique" : $"{P(s.CritChance)} % de critique"));
        // Dégâts et soins par tour qui dépendent des niveaux (LevelWeight est compté par cible : × BoardTargets pour une attaque sur
        // tout le plateau). Poids selon ce montant, puis + 25 % par élément en plus (plusieurs éléments sont plus durs à réunir).
        // 🔒 Multiplicateur (niveaux × valeur) et AoE (voisines touchées aussi) : les niveaux pèsent plus pour elle.
        var scaled = ScaledPerTurn(s) * s.LevelMultiplier * (1 + s.SplashShare);
        var els = s.LevelWeight.Keys.Where(k => k != "*").ToList();
        if (scaled > 0)
            needs.Add(new(NeedKind.NiveauxDegats, Math.Min(1, scaled / LevelRef * (1 + 0.25 * (els.Count - 1))),
                $"{P(scaled)} dégâts ou soins par tour selon les niveaux " + string.Join(", ", els.Select(e => CookPriorities.ElementName(kb, e)))));
        if (s.LevelCost.Count > 0)
            needs.Add(new(NeedKind.Rythme, 1, "il faut " + string.Join(", ", s.LevelCostPerCast.Select(kv => $"{P(kv.Value)} {CookPriorities.ElementName(kb, kv.Key)}")) + " avant de lancer"));
        if (s.Hits && s.HitsPerTurn >= 1)
            needs.Add(new(NeedKind.DegatsBase, Math.Min(1, s.HitsPerTurn / 3), $"{P(s.HitsPerTurn)} coups par tour"));
        var power = Math.Max(1e-9, s.PowerByCooldown.Values.Sum());
        var longCd = s.PowerByCooldown.Where(kv => kv.Key >= 4).Sum(kv => kv.Value) / power;
        // Croissance à chaque attaque : plus d'attaques (accélération) = plus de croissance ; survivre longtemps (protection) aussi.
        var grow = GrowthShare(s);
        var growWhy = grow > 0 ? $" ; {P(100 * grow)} % de ses dégâts moyens viennent de sa croissance à chaque attaque" : "";
        // Une compétence qu'on garde pour achever (Tox Reset : elle se réarme en tuant) n'a pas besoin d'être accélérée.
        if (s.OwnTox.ContainsKey("Reset")) longCd = 0;
        if (Math.Max(longCd, grow) >= 0.3)
            needs.Add(new(NeedKind.Acceleration, Math.Min(1, Math.Max(longCd, grow)),
                (longCd >= 0.3 ? $"{P(100 * longCd)} % de sa force sur des recharges de 4 tours ou plus" : "accélérer ses attaques") + growWhy));
        if (s.SelfHpGain || s.SelfHpGrowth >= 15) needs.Add(new(NeedKind.Immunite, 0.5, "grossit en PV max"));
        // Protection : toute carte qui élimine (dégâts ou destruction) avec peu de PV ; moins si elle se protège elle-même, plus
        // si elle subit un contrecoup.
        if (s.Kills && (s.Hp < 900 || grow > 0 || s.SelfRecoil > 0))
        {
            var w = (0.5 * Math.Clamp((900 - s.Hp) / 600.0, 0.2, 1) + 0.5 * grow + 0.5 * s.SelfRecoil) / (1 + s.SelfCare);
            var why = $"{s.Hp} PV" + growWhy + (s.SelfRecoil > 0 ? " ; contrecoup" : "") + (s.SelfCare > 0 ? " ; se protège en partie elle-même" : "");
            if (w > 0.02) needs.Add(new(NeedKind.Protection, Math.Min(1, w), why));
        }
        // Combo de mort (05/12/2026) : Vengeur vaut selon les tours de recharge gagnés (recharge de 7 = plein) ; un talent qui
        // s'active à sa propre mort vaut peu (on ne veut pas faire mourir ses cartes).
        if (s.OwnTox.ContainsKey("Vengeur") || s.Innate.Contains("Vengeur"))
            needs.Add(new(NeedKind.ComboMort, Math.Min(1, s.PowerByCooldown.Keys.DefaultIfEmpty(1).Max() / 7.0), "Vengeur : recharges gagnées à la mort d'une alliée"));
        else if (s.Innate.Contains("Cimetierre") || (talentId is { } tt && kb.Talent(tt) is { Trigger: "OnDeathOther" }))
            needs.Add(new(NeedKind.ComboMort, 0.7, "réagit à une mort"));
        else if (talentId is { } ts && kb.Talent(ts) is { Trigger: "OnDeath" })
            needs.Add(new(NeedKind.ComboMort, 0.2, "talent à sa propre mort"));
        if (s.Hits)
        {
            // Remarque de l'utilisateur (04/12/2026) : très peu de cartes baissent la résistance ennemie. Le poids suit le nombre de
            // cartes du jeu qui peuvent couvrir ce besoin (plein à partir de RareHelpers cartes).
            var helpers = ResistanceHelpers(kb, s);
            var w = 0.2 * Math.Min(1, helpers / (double)RareHelpers);
            if (w > 0) needs.Add(new(NeedKind.ResistanceAdverse, w, $"frappe dans un élément ; {helpers} carte(s) du jeu baissent cette résistance"));
        }
        if (s.DamageFromMissingHp) needs.Add(new(NeedKind.PvMax, 1, "ses dégâts grandissent avec ses PV manquants"));
        if (s.SpamtonDamage) needs.Add(new(NeedKind.Spamtons, 0.7, "ses dégâts dépendent des Spamtons"));
        return needs;
    }

    /// <summary>🟡 Dégâts et soins par tour selon les niveaux pour lesquels le besoin compte pleinement (avec un seul élément).</summary>
    public const double LevelRef = 40;

    /// <summary>🟡 Tour moyen d'une partie de 10 tours (même horizon que l'idée de victoire) pour compter une croissance.</summary>
    public const double MeanTurn = 5;

    /// <summary>
    /// Dégâts de base gagnés à chaque attaque (🔒 EffectAddStat 92 sur elle-même, ex. une carte qui frappe plus fort à chaque coup) :
    /// en moyenne sur la partie, dégâts par tour en plus (croissance × tour moyen, × cibles pour une attaque sur tout le plateau).
    /// </summary>
    public static double GrowthBonus(CardSheet s) => s.Hits ? s.SelfDamageGrowth * MeanTurn * (s.HitsAll ? CardSheet.BoardTargets : 1) : 0;

    /// <summary>Part de ses dégâts moyens qui vient de sa croissance (0 à 1).</summary>
    internal static double GrowthShare(CardSheet s) => GrowthBonus(s) is var g && g > 0 ? g / (s.DamagePerTurn + g) : 0;

    /// <summary>Dégâts et soins par tour qui dépendent des niveaux, par élément (sans « * », élément tiré au hasard) ; la croissance
    /// à chaque attaque est multipliée par les niveaux comme le reste, répartie selon les éléments de ses attaques.</summary>
    internal static IEnumerable<(string El, double Amount)> ScaledByElement(CardSheet s)
    {
        var crit = CritFactor(s);
        var parts = s.LevelWeight.Where(kv => kv.Key != "*").Select(kv => (El: kv.Key, Amount: kv.Value * crit * (s.HitsAll ? CardSheet.BoardTargets : 1))).ToList();
        var total = parts.Sum(p => p.Amount);
        var g = GrowthBonus(s);
        return total <= 0 || g <= 0 ? parts : parts.Select(p => (p.El, p.Amount + g * p.Amount / total));
    }

    /// <summary>
    /// Multiplicateur moyen de ses coups dû à son propre critique (🔒 les niveaux multiplient la valeur avant le critique : un coup
    /// critique profite aussi des niveaux ; toute attaque peut être critique, « canCrit » n'est pas lu). 06/12/2026 : Loutre
    /// Intrépide, 6 dégâts, 50 % de critique ×6 ≈ 21 par coup, comptait pour 6 dans son besoin de niveaux d'eau.
    /// </summary>
    public static double CritFactor(CardSheet s) => 1 + Math.Max(0, s.CritRatio - 1) * Math.Clamp(s.CritChance, 0, 100) / 100;

    private static double ScaledPerTurn(CardSheet s) => ScaledByElement(s).Sum(x => x.Amount);

    /// <summary>Besoins après correction (poids remplacés, besoins retirés ou ajoutés).</summary>
    public static IReadOnlyList<CardNeed> Of(SimKnowledge kb, string cardId, string? talentId, IReadOnlyDictionary<string, NeedCorrection>? corrections)
    {
        var needs = Computed(kb, cardId, talentId).ToList();
        if (corrections is null || !corrections.TryGetValue(cardId, out var c)) return needs;
        foreach (var (kind, w) in c.Poids)
        {
            var i = needs.FindIndex(n => n.Kind == kind);
            if (i >= 0) needs[i] = needs[i] with { Weight = w, Why = needs[i].Why + " (corrigé)" };
            else if (w > 0) needs.Add(new(kind, w, "ajouté par correction"));
        }
        foreach (var kind in c.Aides.Keys.Where(k => needs.All(n => n.Kind != k))) needs.Add(new(kind, 0.7, "ajouté par correction (aides)"));
        return needs.Where(n => n.Weight > 0).ToList();
    }

    /// <summary>Part (0 à 1) du besoin de la carte <paramref name="i"/> couverte par le deck.</summary>
    public static double Satisfied(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, int i, NeedKind kind,
        IReadOnlyDictionary<string, NeedCorrection>? corrections = null) =>
        Satisfied(deck, i, kind, corrections, CookPriorities.Analyse(kb, deck, CookFocus.All, null));

    internal static double Satisfied(IReadOnlyList<DuelSlot> deck, int i, NeedKind kind,
        IReadOnlyDictionary<string, NeedCorrection>? corrections, CookPriorities.Analysis a)
    {
        var s = a.Sh[i];
        var byData = kind switch
        {
            NeedKind.Precision => s.MissChance <= 0 ? 1 : Math.Min(1, (a.Prec[i] + 0.5 * s.SelfAccuracyGiven) / s.MissChance),
            NeedKind.Critique => CookPriorities.Sat(a.Crit[i] + 0.5 * s.SelfCritGiven, 15),
            // 🔒 Berserk d'une alliée : dégâts et soins × (1 + X %), comme des niveaux en plus.
            NeedKind.NiveauxDegats => Math.Max(LevelsCover(a, i), CookPriorities.Sat(a.PowerIn[i], 20)),
            NeedKind.PvMax => CookPriorities.Sat(a.Sh.Where((_, j) => j != i).Sum(h => Math.Max(0, h.GivesHpMax - Math.Max(0, h.SelfHpGrowth))) + Math.Max(0, s.SelfHpGrowth), 50),
            NeedKind.DegatsCritiques => CookPriorities.Sat(a.Sh.Where((_, j) => j != i).Sum(h => h.GivesCritRatio), 1),
            NeedKind.Rythme => Rhythm(deck, a, i),
            NeedKind.DegatsBase => Math.Max(CookPriorities.Sat(CookPriorities.BaseValue(a.BaseAmt[i], s), 1), CookPriorities.Sat(a.PowerIn[i], 20)),
            NeedKind.Acceleration or NeedKind.Immunite => CookPriorities.Sat(a.TempoIn[i], 0.5),
            NeedKind.Protection => Enumerable.Range(0, deck.Count).Where(j => j != i).Select(j => CookPriorities.TeamCare(a.Sh[j])).DefaultIfEmpty(0).Max() is var c ? CookPriorities.Sat(c, 1) : 0,
            NeedKind.Spamtons => CookPriorities.Sat(a.Sh.Where((_, j) => j != i).Sum(h => h.ExtraSpamtons), 2),
            // Une alliée qui en détruit une autre (avaler) : rentable surtout si la carte avalée revient (Phénix) ou tient (Ténacité).
            NeedKind.ComboMort => !a.Destroys.Where((_, j) => j != i).Any(v => v) ? 0
                : a.Sh.Where((_, j) => j != i).Any(h => h.OwnTox.ContainsKey("Phoenix") || h.OwnTox.ContainsKey("Tenacite")) ? 1 : 0.4,
            NeedKind.ResistanceAdverse => CookPriorities.Sat(a.ResIn[i], 10),
            _ => 0,
        };
        if (corrections is not null && corrections.TryGetValue(deck[i].CardId, out var corr) && corr.Aides.TryGetValue(kind, out var helpers))
            byData = Math.Max(byData, deck.Where((_, j) => j != i).Select(d => helpers.GetValueOrDefault(d.CardId)).DefaultIfEmpty(0).Max());
        return Math.Clamp(byData, 0, 1);
    }


    /// <summary>
    /// Rythme : pour chaque élément dépensé, production par tour du deck (elle comprise) ÷ dépense par tour ; le besoin est couvert
    /// par l'élément <b>le moins</b> couvert (une carte qui coûte Feu, Ombre et Nature n'avance pas avec du Feu seulement).
    /// </summary>
    private static double Rhythm(IReadOnlyList<DuelSlot> deck, CookPriorities.Analysis a, int i)
    {
        var s = a.Sh[i];
        if (s.LevelCost.Count == 0) return 1;
        var worst = 1.0;
        foreach (var (el, cost) in s.LevelCost)
        {
            // Amorçage : les niveaux partent de 0 ; ce qu'elle produit en lançant ne sert qu'après le premier lancer. Il faut donc que
            // les autres cartes (ou ses Cœurs et Sac de frappe) apportent le coût d'un lancer, en 🟡 3 tours ou moins pour tout compter.
            var others = a.Sh.Where((_, j) => j != i).Sum(h => Prod(h, el)) + s.HeartLevels.GetValueOrDefault(el) + (el == s.Element ? s.BagLevels : 0);
            var turns = s.LevelCostPerCast.GetValueOrDefault(el, 1) / Math.Max(1e-9, others);
            var start = Math.Min(1, 3 / turns);
            // Régime : ensuite, toute la production (la sienne comprise) contre la dépense par tour.
            var steady = Math.Min(1, a.Sh.Sum(h => Prod(h, el)) / Math.Max(1e-9, cost));
            worst = Math.Min(worst, Math.Min(start, steady));
        }
        return worst;
    }

    /// <summary>
    /// Niveaux pour ses dégâts : couverture élément par élément (production du deck par tour, la sienne comprise ; 🟡 1 niveau par
    /// tour = moitié couvert), moyenne pondérée par les dégâts de chaque élément : un élément sans producteur tire la note vers le bas.
    /// </summary>
    private static double LevelsCover(CookPriorities.Analysis a, int i)
    {
        var parts = ScaledByElement(a.Sh[i]).ToList();
        var total = parts.Sum(p => p.Amount);
        if (total <= 0) return 1;
        return parts.Sum(p => p.Amount * CookPriorities.Sat(a.Sh.Sum(h => Prod(h, p.El) + h.GenerationGrowth.GetValueOrDefault(p.El) * 5), 1)) / total;
    }

    internal static double Prod(CardSheet h, string el) => h.ProducedLevels(el) + h.Generates.GetValueOrDefault("*") / 6;

    /// <summary>Détail du rythme d'une carte dans un deck : par élément dépensé, production du deck / dépense, et qui produit.</summary>
    public static string RhythmDetail(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, int i)
    {
        var sh = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        return string.Join(" | ", sh[i].LevelCost.Select(kv => $"{kv.Key} {sh[i].LevelCostPerCast.GetValueOrDefault(kv.Key):0.##} par lancer, {kv.Value:0.##}/tour ← " + string.Join(", ",
            sh.Select((h, j) => (j, v: h.ProducedLevels(kv.Key) + h.Generates.GetValueOrDefault("*") / 6)).Where(x => x.v > 0)
              .Select(x => $"{kb.CardName(kb.Card(deck[x.j].CardId))} {x.v:0.##}"))));
    }

    /// <summary>
    /// Note des besoins d'un deck (0 à 1) : moyenne pondérée de la part couverte de chaque besoin ; les besoins d'une carte
    /// imposée comptent <see cref="CookPriorities.SelectedWeight"/> fois plus. 1 si aucune carte n'a de besoin.
    /// </summary>
    /// <summary>
    /// Liens des cartes imposées avec le reste du deck (04/12/2026, demande de l'utilisateur : une carte « sert » si elle échange
    /// avec les autres, pas seulement si elle frappe fort). Somme, pour chaque carte imposée, de :
    /// <list type="bullet">
    /// <item>ce qu'elle <b>reçoit</b> : ses besoins couverts (poids du besoin × part couverte) ;</item>
    /// <item>ce qu'elle <b>donne</b> : ce que sa présence ajoute à la couverture des besoins des autres cartes (deck avec elle
    /// moins le même deck sans elle) : niveaux d'éléments, soins et protection, critique, dégâts de base, précision, accélération,
    /// baisse de résistance, combo de mort.</item>
    /// </list>
    /// Calculé depuis les données (aucun duel) : sert à comparer des decks qui contiennent la même carte imposée.
    /// </summary>
    public static double Links(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string> selected,
        IReadOnlyDictionary<string, NeedCorrection>? corrections = null) => LinkParts(kb, deck, selected, corrections).Sum(p => p.Value);

    /// <summary>
    /// Liens de <b>chaque</b> carte du deck (ce qu'elle reçoit + ce qu'elle donne), comptés comme <see cref="Links"/> mais avec
    /// une seule analyse du deck entier pour toutes les cartes (les cartes de <paramref name="selected"/> gardent leur poids de
    /// carte imposée). Pour une carte imposée seule, la valeur est exactement celle de <see cref="Links"/>.
    /// </summary>
    public static double[] LinksEach(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string> selected,
        IReadOnlyDictionary<string, NeedCorrection>? corrections = null)
    {
        var res = new double[deck.Count];
        if (deck.Count < 2) return res;
        var a = CookPriorities.Analyse(kb, deck, CookFocus.All, selected);
        var needs = deck.Select(d => Of(kb, d.CardId, d.TalentId, corrections)).ToList();
        for (var i = 0; i < deck.Count; i++)
        {
            foreach (var n in needs[i]) res[i] += n.Weight * Satisfied(deck, i, n.Kind, corrections, a);
            var without = deck.Where((_, k) => k != i).ToList();
            var b = CookPriorities.Analyse(kb, without, CookFocus.All, selected);
            for (var k = 0; k < deck.Count; k++)
            {
                if (k == i) continue;
                var kk = k < i ? k : k - 1;
                foreach (var n in needs[k])
                    res[i] += n.Weight * Math.Max(0, Satisfied(deck, k, n.Kind, corrections, a) - Satisfied(without, kk, n.Kind, corrections, b));
            }
        }
        return res;
    }

    /// <summary>Le détail des liens : (carte qui donne, carte qui reçoit, besoin, valeur), pour expliquer un deck.</summary>
    public static List<(int From, int To, NeedKind Kind, double Value)> LinkParts(SimKnowledge kb, IReadOnlyList<DuelSlot> deck,
        IReadOnlyCollection<string> selected, IReadOnlyDictionary<string, NeedCorrection>? corrections = null)
    {
        var parts = new List<(int, int, NeedKind, double)>();
        if (deck.Count < 2) return parts;
        var a = CookPriorities.Analyse(kb, deck, CookFocus.All, selected);
        var needs = deck.Select(d => Of(kb, d.CardId, d.TalentId, corrections)).ToList();
        for (var i = 0; i < deck.Count; i++)
        {
            if (!selected.Contains(deck[i].CardId)) continue;
            // Reçu : ses besoins couverts par le deck (−1 = « les autres cartes », sans préciser laquelle).
            foreach (var n in needs[i])
            {
                var v = n.Weight * Satisfied(deck, i, n.Kind, corrections, a);
                if (v > 1e-9) parts.Add((-1, i, n.Kind, v));
            }
            // Donné : couverture des besoins des autres, avec elle moins sans elle.
            var without = deck.Where((_, k) => k != i).ToList();
            var b = CookPriorities.Analyse(kb, without, CookFocus.All, selected);
            for (var k = 0; k < deck.Count; k++)
            {
                if (k == i) continue;
                var kk = k < i ? k : k - 1;
                foreach (var n in needs[k])
                {
                    var v = n.Weight * Math.Max(0, Satisfied(deck, k, n.Kind, corrections, a) - Satisfied(without, kk, n.Kind, corrections, b));
                    if (v > 1e-9) parts.Add((i, k, n.Kind, v));
                }
            }
        }
        return parts;
    }

    public static double Score(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string> selected,
        IReadOnlyDictionary<string, NeedCorrection>? corrections = null)
    {
        if (deck.Count < 2) return 1;
        var a = CookPriorities.Analyse(kb, deck, CookFocus.All, selected);
        double sum = 0, weight = 0;
        for (var i = 0; i < deck.Count; i++)
        {
            var w = selected.Contains(deck[i].CardId) ? CookPriorities.SelectedWeight : 1;
            foreach (var n in Of(kb, deck[i].CardId, deck[i].TalentId, corrections))
            {
                sum += w * n.Weight * Satisfied(deck, i, n.Kind, corrections, a);
                weight += w * n.Weight;
            }
        }
        return weight == 0 ? 1 : sum / weight;
    }
}
