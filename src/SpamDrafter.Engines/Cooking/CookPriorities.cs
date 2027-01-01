using System.Globalization;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Cooking;

/// <summary>
/// Orientation du Cuisinier (levier du Générateur, demande de l'utilisateur du 02/12/2026).
/// <list type="bullet">
/// <item><b>Tout</b> : des decks des trois orientations suivantes, comparés ensemble (victoires + cohérence + priorités).</item>
/// <item><b>Précision</b> : une carte choisie qui peut rater est obligatoirement entourée de cartes qui augmentent sa précision ;
/// puis le critique, puis les éléments. Sans carte choisie qui rate : comme Tout.</item>
/// <item><b>Critique</b> : d'abord la chance de critique (même pour un critique de ×2), puis la précision, puis les éléments.</item>
/// <item><b>Autre</b> : ni précision ni critique en particulier ; éléments (utilisés et produits) et autres apports.</item>
/// </list>
/// </summary>
public enum CookFocus { All, Precision, Crit, Other }

/// <summary>Ce qu'une carte apporte à une autre (pour l'affichage des liens).</summary>
public sealed record CardGift(int From, int To, string Text, string? Rich = null);

/// <summary>
/// Les liens d'une carte du deck : ce dont elle a besoin, ce qu'elle reçoit (de qui), ce qu'elle donne (à qui), et ce qu'elle
/// donne sans que personne n'en profite.
/// </summary>
public sealed record CardLinks(int Index, string Name, IReadOnlyList<string> Needs, IReadOnlyList<CardGift> Receives,
    IReadOnlyList<CardGift> Gives, IReadOnlyList<string> Unused);

/// <summary>
/// Priorités de construction (02/12/2026, demandes de l'utilisateur). Pour chaque carte du deck :
/// <list type="number">
/// <item><b>Besoins</b> : précision (carte qui peut rater 🔒), critique (multiplicateur de plus de ×2, ou effet lors d'un coup
/// critique 🔒), éléments de ses capacités (dégâts, soins, coûts), autres aides (dégâts de base selon ses coups, accélération,
/// Immunité), combo de mort.</item>
/// <item><b>Dons</b> : ce qu'elle donne doit servir à une autre carte (précision → une carte qui rate, critique → un gros
/// critique, dégâts de base → des cartes qui frappent beaucoup, niveaux produits → une carte qui les utilise…).</item>
/// </list>
/// Une aide <b>visée</b> va à la carte qui en profite le plus ; une aide donnée <b>à toute l'équipe</b> profite à toutes, un bonus
/// par coup selon les coups par tour. Les besoins et les dons d'une carte imposée comptent trois fois plus. L'élément d'une carte
/// ne compte pas : seulement ceux de ses capacités. Notions générales lues dans les fiches (D-108).
/// </summary>
public static class CookPriorities
{
    /// <summary>Les besoins et les dons d'une carte imposée comptent trois fois plus que ceux d'une carte ajoutée.</summary>
    public const double SelectedWeight = 3;

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    internal static double Sat(double x, double half) => x <= 0 ? 0 : x / (x + half);
    private static string F(double x) => x.ToString("0.#", Fr);

    // ------------------------------------------------------------------ ce qu'une carte donne
    /// <summary>Précision (ratés retirés) donnée aux alliées : à une carte visée, et à toute l'équipe.</summary>
    public static double AccuracyToAllies(CardSheet h) => Math.Max(0, h.GivesAccuracy - h.SelfAccuracyGiven);
    private static double AccTeam(CardSheet h) => Math.Min(AccuracyToAllies(h), h.TeamAccuracyGiven);
    /// <summary>Chance de critique donnée aux alliées (pas à elle-même).</summary>
    public static double CritToAllies(CardSheet h) => Math.Max(0, h.GivesCrit - h.SelfCritGiven - h.TeamCritFirstCast) + 5 * h.TeamCritPerTurn;
    private static double CritTeam(CardSheet h) => Math.Max(0, Math.Min(Math.Max(0, h.GivesCrit - h.SelfCritGiven), h.TeamCritGiven) - h.TeamCritFirstCast) + 5 * h.TeamCritPerTurn;
    private static double BaseToAllies(CardSheet h) => Math.Max(0, h.GivesBaseDamage - h.SelfBaseGiven);
    private static double BaseTeam(CardSheet h) => Math.Min(BaseToAllies(h), h.TeamBaseDamageGiven);
    private static IEnumerable<string> Produced(CardSheet s) => s.Generates.Where(g => g.Value > 0).Select(g => g.Key)
        .Concat(s.HeartLevels.Keys).Concat(s.BagLevels > 0 ? [s.Element] : []).Concat(s.ExtraLevelsAll > 0 ? ["*"] : []).Distinct();

    /// <summary>0,25 à 1 : une carte qui frappe deux fois par tour ou plus profite pleinement d'un bonus par coup donné à toute l'équipe.</summary>
    public static double HitFactor(CardSheet c) => Math.Clamp(c.HitsPerTurn / 2, 0.25, 1);

    // ------------------------------------------------------------------ ce dont une carte a besoin
    /// <summary>
    /// Le critique de la carte compte : plus de ×2, ou un effet lors d'un coup critique (comme un gros multiplicateur), ou ×2 et plus
    /// en orientation Critique.
    /// </summary>
    public static bool NeedsCrit(CardSheet c, CookFocus focus) =>
        c.Hits && (c.CritRatio > 2 || c.EffectOnCrit || (focus == CookFocus.Crit && c.CritRatio >= 2));

    /// <summary>
    /// Niveaux d'élément que <paramref name="h"/> produit pour ce que <paramref name="c"/> utilise : dégâts et soins (poids de
    /// chaque élément), et coûts en niveaux (rythme : une carte qui dépense un élément avec une carte qui le produit).
    /// </summary>
    private static double Levels(CardSheet h, CardSheet c)
    {
        var dmg = Math.Max(1, c.DamagePerTurn);
        var levels = 0.0;
        // Mimétisme, Cimetière : des niveaux dans tous les éléments à la fois.
        foreach (var (el, w) in c.LevelWeight)
            levels += w / dmg * (el == "*" ? (h.Generates.Values.Sum() + h.HeartLevels.Values.Sum() + h.BagLevels) / 6 + h.ExtraLevelsAll
                : h.ProducedLevels(el) + h.Generates.GetValueOrDefault("*") / 6 + h.GenerationGrowth.GetValueOrDefault(el) * 5 + h.ExtraLevelsAll);
        foreach (var el in c.LevelsUsed.Where(e => !c.LevelWeight.ContainsKey(e) && e != "*"))
            levels += 0.3 * (h.ProducedLevels(el) + h.Generates.GetValueOrDefault("*") / 6 + h.ExtraLevelsAll);
        return levels;
    }

    private static bool UsesLevels(CardSheet c) => c.LevelWeight.Count > 0 || c.LevelsUsed.Count > 0;
    private static bool Uses(CardSheet c, string el) => el == "*" ? UsesLevels(c) : c.LevelWeight.ContainsKey(el) || c.LevelsUsed.Contains(el) || c.LevelWeight.ContainsKey("*");

    /// <summary>Accélération et Immunité (les dégâts de base sont comptés à part).</summary>
    private static double TempoHelp(CardSheet h, CardSheet c)
    {
        var longCd = c.PowerByCooldown.Where(kv => kv.Key >= 4).Sum(kv => kv.Value) / Math.Max(1, c.PowerByCooldown.Values.Sum());
        var v = Sat(h.AllyTempo, 0.3) * (0.3 + longCd);
        if ((c.SelfHpGain || c.SelfHpGrowth >= 15) && h.GivesImmunity) v += 1;
        return v;
    }

    internal static double BaseValue(double amount, CardSheet c) => Sat(amount, 3) * Math.Min(2, Math.Max(0.3, c.HitsPerTurn));

    /// <summary>Une carte du jeu (ou de la collection) peut-elle donner de la précision à une alliée ? Sinon, on passe à la priorité suivante.</summary>
    public static bool PrecisionAvailable(SimKnowledge kb, IReadOnlyDictionary<string, int>? owned) =>
        kb.Cards.Any(c => (owned is null || owned.ContainsKey(c.Id))
            && GrandCuisinier.Allowed(kb, c.Id, owned).Prepend(null).Any(t => AccuracyToAllies(CardSheet.Of(kb, c.Id, t)) > 0));

    // ------------------------------------------------------------------ le calcul commun (note et liens)
    /// <summary>La carte a une capacité qui détruit une carte visée d'un coup (gardé en mémoire : vitesse).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SimKnowledge, System.Collections.Concurrent.ConcurrentDictionary<string, bool>> DestroyMemo = new();
    private static bool Destroys(SimKnowledge kb, string cardId) => DestroyMemo.GetValue(kb, _ => new()).GetOrAdd(cardId,
        id => kb.Card(id).Abilities.Where(kb.HasAbility).Any(a => Planning.TipSchemas.DestroysTarget(kb, kb.Ability(a))));

    internal sealed class Analysis
    {
        public required List<CardSheet> Sh;
        public required double[] Prec, Crit, BaseAmt, LevelsIn, TempoIn, ResIn, CareIn;
        /// <summary>🔒 Berserk des alliées : % de dégâts et de soins en plus reçus par chaque carte.</summary>
        public double[] PowerIn = [];
        public required bool[] Destroys, OnDeath;
        public required double[] Weight;
        /// <summary>Carte clé (celle qui frappe le plus, une carte imposée d'abord), ou −1.</summary>
        public int Key = -1;
        public readonly List<(int From, int To, string Kind, double Amount)> Edges = new();
        /// <summary>Affichage des bonus de critique, précision et dégâts de base : montant ajouté par tour, montant donné une seule
        /// fois (début de partie) et explication au survol. {de} et {vers} sont remplacés par les noms des cartes.</summary>
        public readonly Dictionary<(int From, int To, string Kind), List<(double Rate, double Once, string Why)>> Shown = new();
        public void Note(int from, int to, string kind, double rate, double once, string why)
        {
            if (!Shown.TryGetValue((from, to, kind), out var l)) Shown[(from, to, kind)] = l = new();
            l.Add((rate, once, why));
        }
        /// <summary>Par carte : ses dons et à quel point ils servent (0 à 1) ; PrecCrit : précision ou critique.</summary>
        public readonly List<(int Card, string Kind, double Usage, bool PrecCrit)> Gifts = new();
    }

    /// <summary>
    /// Protection donnée aux <b>alliées</b> : provocation, bouclier posé sur une alliée, soins qui peuvent aller à une alliée,
    /// résistance donnée à l'équipe (Cœur de résistance compris), Fumée. Ce qu'une carte se donne à elle seule (Blindage, soin
    /// sur soi, bouclier de départ…) ne compte pas (remarque de l'utilisateur du 04/12/2026).
    /// </summary>
    internal static double TeamCare(CardSheet h) => (h.Taunts ? Math.Min(1, 2 * h.TauntUptime) : 0) + (h.AllyShields ? 0.5 : 0) + (h.HidesTeam ? 0.5 : 0)
        + Sat(h.AllyHealUseful * (1 + h.TeamPowerBoost / 100), 25) + Sat(h.TeamResistanceGiven, 15);
    private static double Care(CardSheet h) => TeamCare(h);

    internal static Analysis Analyse(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, CookFocus focus, IReadOnlyCollection<string>? selected)
    {
        var n = deck.Count;
        var sh = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        var destroys = deck.Select(d => Destroys(kb, d.CardId)).ToArray();
        var onDeath = deck.Select((d, i) => sh[i].Innate.Any(t => t is "Vengeur" or "Cimetierre")
            || (d.TalentId is { } t && kb.Talent(t) is { Trigger: "OnDeath" or "OnDeathOther" })).ToArray();
        var x = new Analysis
        {
            Sh = sh, Prec = new double[n], Crit = new double[n], BaseAmt = new double[n], LevelsIn = new double[n], TempoIn = new double[n],
            ResIn = new double[n], CareIn = new double[n], PowerIn = new double[n], Destroys = destroys, OnDeath = onDeath,
            Weight = deck.Select(d => selected is not null && selected.Contains(d.CardId) ? SelectedWeight : 1).ToArray(),
        };
        bool Sel(int i) => x.Weight[i] > 1;
        // Carte clé : la plus grosse frappeuse (une carte imposée qui frappe d'abord).
        var hittersAll = Enumerable.Range(0, n).Where(i => sh[i].Hits).ToList();
        if (hittersAll.Count > 0) x.Key = hittersAll.OrderByDescending(i => (Sel(i) ? 1e9 : 0) + sh[i].DamagePerTurn).First();
        var others = (int j) => Enumerable.Range(0, n).Where(i => i != j).ToList();

        for (var j = 0; j < n; j++)
        {
            var h = sh[j];
            var rs = others(j);
            var missers = rs.Where(i => sh[i].MissChance > 0).ToList();
            var critters = rs.Where(i => sh[i].Hits && sh[i].CritRatio > 1).ToList();
            var hitters = rs.Where(i => sh[i].Hits).ToList();
            double Want(int i) => NeedsCrit(sh[i], focus) ? 1 : 0.4;
            var (wp, wc, _, wo, _, _) = Weights(focus);

            // Aides visées : les bonus d'une même capacité (précision, critique, dégâts de base) vont ENSEMBLE à une seule carte,
            // celle qui profite le plus du tout (selon l'orientation ; une carte imposée compte trois fois plus).
            double precUse = -1, critUse = -1, baseUse = -1;
            double BenefitOf(CardSheet.TargetedGift g, int i) => x.Weight[i] * (
                (g.Accuracy > 0 && sh[i].MissChance > 0 ? Math.Max(0.3, wp) * Math.Min(1, g.Accuracy / sh[i].MissChance) : 0)
                + (g.Crit > 0 && sh[i].Hits && sh[i].CritRatio > 1 ? Math.Max(0.3, wc) * Sat(g.Crit, 15) * Want(i) : 0)
                + (g.BaseDamage > 0 && sh[i].Hits ? Math.Max(0.3, wo) * BaseValue(g.BaseDamage, sh[i]) : 0));
            foreach (var pkg in h.TargetedGifts.Where(g => g.Accuracy > 0 || g.Crit > 0 || g.BaseDamage > 0))
            {
                // Capacité à choix (Mascarade cosmique : précision OU critique) : le joueur choisit à chaque lancer. Les lancers vont aux
                // options qui servent à ce deck, à parts égales ; une option inutile n'en reçoit aucun. (Avant : une part égale pour
                // chaque option, utile ou non, donc un bonus utile affiché deux fois trop faible.)
                var castShare = 1.0;
                if (pkg.Group is not null && pkg.Options > 1)
                {
                    var useful = h.TargetedGifts.Where(g => g.Group == pkg.Group).Count(g => rs.Any(i => BenefitOf(g, i) > 0));
                    castShare = BenefitUseful(pkg) ? pkg.Options / (double)Math.Max(1, useful) : 1;
                }
                bool BenefitUseful(CardSheet.TargetedGift g) => rs.Any(i => BenefitOf(g, i) > 0);
                var perTurnPkg = pkg.PerTurn * castShare;
                // Affichage : ce que ce don apporte par tour (précision cumulée sur 5 tours ramenée à un tour ; critique : valeur × lancers
                // par tour ; dégâts de base : déjà par tour). Talent de début de partie : donné une seule fois.
                void NoteGift(int to, string kind, double v, int among)
                {
                    var once = pkg.PerTurn <= 0 && kind != "base";
                    var rate = once ? 0 : kind == "crit" ? v * perTurnPkg : kind == "prec" ? v / CookNeeds.MeanTurn : v;
                    var who = among > 1 ? $"à une carte tirée au hasard parmi {among} ({{vers}} en reçoit donc 1 sur {among} en moyenne)" : "à {vers}";
                    var unit = kind == "crit" ? "% de critique" : kind == "prec" ? "% de précision" : "dégât(s) de base";
                    x.Note(j, to, kind, rate / among, once ? v / among : 0,
                        once ? $"{{de}} donne {F(v)} {unit} {who} au début de la partie."
                             : $"{{de}} donne {F(rate)} {unit} par tour en moyenne {who}.");
                }
                double Benefit(int i) => BenefitOf(pkg, i);
                if (rs.Count == 0) continue;
                // Don à une alliée tirée au hasard (🔒 filtre « au hasard », 06/12/2026) : chaque carte de l'équipe (elle comprise) le
                // reçoit une fois sur n ; une alliée qui n'en profite pas le gâche. 🔒 Le bonus reste et s'accumule : compté sur les
                // lancers faits jusqu'au milieu de la partie (tour 5), au moins un.
                if (pkg.Random)
                {
                    var casts = Math.Max(1, perTurnPkg * CookNeeds.MeanTurn);
                    var share = casts / (rs.Count + 1);
                    var anyUse = false;
                    foreach (var i in rs)
                    {
                        if (pkg.Accuracy > 0 && sh[i].MissChance > 0) { x.Prec[i] += share * pkg.Accuracy; x.Edges.Add((j, i, "prec", share * pkg.Accuracy)); NoteGift(i, "prec", pkg.Accuracy, rs.Count + 1); }
                        if (pkg.Crit > 0 && sh[i].Hits && sh[i].CritRatio > 1) { x.Crit[i] += share * pkg.Crit; x.Edges.Add((j, i, "crit", share * pkg.Crit)); NoteGift(i, "crit", pkg.Crit, rs.Count + 1); }
                        if (pkg.BaseDamage > 0 && sh[i].Hits) { x.BaseAmt[i] += share * pkg.BaseDamage; x.Edges.Add((j, i, "base", share * pkg.BaseDamage)); NoteGift(i, "base", pkg.BaseDamage, rs.Count + 1); }
                        anyUse |= Benefit(i) > 0;
                    }
                    var use = rs.Count(i => Benefit(i) > 0) / (double)rs.Count;
                    if (pkg.Accuracy > 0) precUse = Math.Max(precUse, use);
                    if (pkg.Crit > 0) critUse = Math.Max(critUse, anyUse ? use : 0);
                    if (pkg.BaseDamage > 0) baseUse = Math.Max(baseUse, use);
                    continue;
                }
                var best = rs.OrderByDescending(Benefit).ThenBy(i => i).First();
                if (Benefit(best) <= 0) { if (pkg.Accuracy > 0) precUse = Math.Max(precUse, 0); if (pkg.Crit > 0) critUse = Math.Max(critUse, 0); if (pkg.BaseDamage > 0) baseUse = Math.Max(baseUse, 0); continue; }
                if (pkg.Accuracy > 0)
                {
                    var ok = sh[best].MissChance > 0;
                    if (ok) { x.Prec[best] += pkg.Accuracy; x.Edges.Add((j, best, "prec", pkg.Accuracy)); NoteGift(best, "prec", pkg.Accuracy, 1); }
                    precUse = Math.Max(precUse, ok ? 1 : 0);
                }
                if (pkg.Crit > 0)
                {
                    var ok = sh[best].Hits && sh[best].CritRatio > 1;
                    if (ok) { x.Crit[best] += pkg.Crit; x.Edges.Add((j, best, "crit", pkg.Crit)); NoteGift(best, "crit", pkg.Crit, 1); }
                    critUse = Math.Max(critUse, ok ? Want(best) : 0);
                }
                if (pkg.BaseDamage > 0)
                {
                    var ok = sh[best].Hits;
                    if (ok) { x.BaseAmt[best] += pkg.BaseDamage; x.Edges.Add((j, best, "base", pkg.BaseDamage)); NoteGift(best, "base", pkg.BaseDamage, 1); }
                    baseUse = Math.Max(baseUse, ok ? Math.Min(1, Sat(sh[best].HitsPerTurn, 0.5) * 1.5) : 0);
                }
            }

            // Aides à toute l'équipe : toutes les cartes concernées en profitent (un bonus par coup selon les coups par tour).
            if (AccTeam(h) > 0)
            {
                var accOnce = Math.Min(AccTeam(h), h.TeamAccuracyAtStart);
                foreach (var i in missers) { x.Note(j, i, "prec", (AccTeam(h) - accOnce) / CookNeeds.MeanTurn, accOnce, accOnce >= AccTeam(h) ? $"{{de}} donne {F(accOnce)} % de précision à toute l'équipe au début de la partie." : $"{{de}} donne {F((AccTeam(h) - accOnce) / CookNeeds.MeanTurn)} % de précision par tour en moyenne à toute l'équipe."); x.Prec[i] += AccTeam(h); x.Edges.Add((j, i, "prec", AccTeam(h))); }
                precUse = Math.Max(precUse, missers.Count > 0 ? 1 : 0);
            }
            if (CritTeam(h) > 0)
            {
                foreach (var i in critters) { var a = CritTeam(h) * HitFactor(sh[i]); x.Crit[i] += a; x.Edges.Add((j, i, "crit", a));
                    var once = h.TeamCritRate > 0 ? 0 : CritTeam(h);
                    x.Note(j, i, "crit", h.TeamCritRate, once, h.TeamCritRate > 0
                        ? $"{{de}} donne {F(h.TeamCritRate)} % de chance de critique par tour en moyenne à toute l'équipe. Le bonus reste et s'additionne d'un tour à l'autre."
                        : $"{{de}} donne {F(once)} % de chance de critique à toute l'équipe."); }
                critUse = Math.Max(critUse, critters.Count == 0 ? 0 : Math.Min(1, Sat(critters.Sum(i => Want(i) * HitFactor(sh[i])), 1) * 2));
            }
            if (BaseTeam(h) > 0)
            {
                var baseOnce = Math.Min(BaseTeam(h), h.TeamBaseDamageAtStart);
                foreach (var i in hitters) { x.Note(j, i, "base", BaseTeam(h) - baseOnce, baseOnce, baseOnce >= BaseTeam(h) ? $"{{de}} donne {F(baseOnce)} dégât(s) de base à toute l'équipe au début de la partie." : $"{{de}} donne {F(BaseTeam(h) - baseOnce)} dégât(s) de base par tour en moyenne à toute l'équipe."); x.BaseAmt[i] += BaseTeam(h); x.Edges.Add((j, i, "base", BaseTeam(h))); }
                baseUse = Math.Max(baseUse, Math.Min(1, Sat(hitters.Sum(i => sh[i].HitsPerTurn), 1.5) * 1.6));
            }
            if (precUse >= 0) x.Gifts.Add((j, "précision", precUse, true));
            if (critUse >= 0) x.Gifts.Add((j, "critique", critUse, true));
            if (baseUse >= 0) x.Gifts.Add((j, "dégâts de base", baseUse, false));

            // Résistance retirée à l'adversaire dans un élément : profite aux alliées qui frappent dans cet élément.
            foreach (var (el, amt) in h.EnemyResistanceDownBy.Where(kv => kv.Value > 0))
            {
                var users = rs.Where(i => sh[i].Hits && (el == "*" || sh[i].Damage.GetValueOrDefault(el) > 0)).ToList();
                foreach (var i in users)
                {
                    var share = el == "*" ? 1 : sh[i].Damage.GetValueOrDefault(el) / Math.Max(1, sh[i].DamagePerTurn);
                    x.ResIn[i] += amt * share; x.Edges.Add((j, i, "res:" + el, amt));
                }
                x.Gifts.Add((j, "baisse de résistance " + el, users.Count > 0 ? 1 : 0, false));
            }

            // Protection : pour la carte clé (provocation, bouclier, soins, résistance).
            if (x.Key >= 0 && x.Key != j && Care(h) > 0.2) { x.CareIn[x.Key] += Care(h); x.Edges.Add((j, x.Key, "care", Care(h))); }

            // Niveaux d'élément produits : ils vont au joueur, donc à toutes les cartes qui les utilisent.
            foreach (var i in rs)
            {
                var lv = Levels(h, sh[i]);
                if (lv > 0.05) { x.LevelsIn[i] += lv; x.Edges.Add((j, i, "elem", lv)); }
                var tp = TempoHelp(h, sh[i]);
                if (tp > 0.05) { x.TempoIn[i] += tp; x.Edges.Add((j, i, "tempo", tp)); }
            }
            foreach (var el in Produced(h))
                x.Gifts.Add((j, "niveaux " + el, rs.Any(i => Uses(sh[i], el)) ? 1 : Uses(h, el) ? 0.5 : 0, false));
            if (h.AllyTempo > 0)
                x.Gifts.Add((j, "accélération", rs.Any(i => TempoHelp(h, sh[i]) > 0.1) ? 1 : 0, false));
            // 🔒 Berserk : dégâts et soins de toutes les cartes de son joueur.
            if (h.TeamPowerBoost > 0)
            {
                var users = rs.Where(i => sh[i].Hits || sh[i].AllyHealPerTurn > 0).ToList();
                foreach (var i in users) { x.PowerIn[i] += h.TeamPowerBoost; x.Edges.Add((j, i, "power", h.TeamPowerBoost)); }
                x.Gifts.Add((j, "dégâts et soins (Berserk)", users.Count > 0 ? 1 : 0, false));
            }
        }
        return x;
    }

    /// <summary>Poids (précision, critique, éléments, autres, combo de mort, dons) selon l'orientation.</summary>
    private static (double P, double C, double E, double O, double K, double D) Weights(CookFocus focus) => focus switch
    {
        // Éléments à 0,5 : une aide d'un autre élément ne passe pas devant une aide du bon élément sans raison.
        CookFocus.Crit => (0.3, 1, 0.5, 0.15, 0.3, 0.6),
        CookFocus.Other => (0, 0, 1, 0.5, 0.3, 0.6),
        _ => (1, 0.3, 0.5, 0.15, 0.3, 0.6),
    };

    /// <summary>
    /// Note des priorités (0 à 1) : pour chaque priorité, moyenne de ce que reçoivent les cartes qui en ont besoin (une carte
    /// imposée pèse trois fois plus), plus la part des dons qui servent ; pondérée selon l'orientation. Une priorité dont aucune
    /// carte n'a besoin ne compte pas.
    /// </summary>
    /// <param name="exploit">Levier « meilleur deck » (0) ↔ « exploiter les ingrédients imposés » (1) : poids de la part des dons
    /// des cartes imposées qui servent (tous leurs dons, précision et critique compris).</param>
    public static double Score(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, CookFocus focus, bool precisionAvailable = true,
        IReadOnlyCollection<string>? selected = null, double exploit = 0)
    {
        if (deck.Count < 2) return 0.5;
        var a = Analyse(kb, deck, focus, selected);
        var sh = a.Sh;
        var (wp, wc, we, wo, wk, wd) = Weights(focus);
        double sum = 0, weight = 0;
        void Tier(double w, Func<int, double?> value)
        {
            if (w == 0) return;
            double s = 0, ws = 0;
            for (var i = 0; i < sh.Count; i++)
                if (value(i) is { } v) { s += a.Weight[i] * v; ws += a.Weight[i]; }
            if (ws == 0) return;
            sum += w * s / ws; weight += w;
        }
        Tier(wp, i => sh[i].MissChance > 0 && precisionAvailable ? Math.Min(1, (a.Prec[i] + 0.5 * sh[i].SelfAccuracyGiven) / sh[i].MissChance) : null);
        Tier(wc, i => NeedsCrit(sh[i], focus) ? Sat(a.Crit[i] + 0.5 * sh[i].SelfCritGiven, 15) : null);
        Tier(we, i => UsesLevels(sh[i]) ? Sat(a.LevelsIn[i], 1) : null);
        Tier(wo, i => sh[i].Hits ? Sat(BaseValue(a.BaseAmt[i], sh[i]) + a.TempoIn[i] + Sat(a.ResIn[i], 10), 1.5) : null);
        // Protection de la carte clé, d'autant plus utile qu'elle a peu de PV (🟡 600 PV : protection à moitié utile).
        if (a.Key >= 0) Tier(0.25 * Math.Clamp((900 - sh[a.Key].Hp) / 600.0, 0.2, 1), i => i == a.Key ? Sat(a.CareIn[i], 1) : null);
        Tier(wk, i => a.Destroys[i] || a.OnDeath[i]
            ? (a.Destroys[i] && a.OnDeath.Where((_, j) => j != i).Any(v => v)) || (a.OnDeath[i] && a.Destroys.Where((_, j) => j != i).Any(v => v)) ? 1 : 0
            : null);
        // Dons : moyenne, par carte, de la part de ses dons qui servent.
        // (Plat neutre : la précision et le critique donnés ne comptent pas en particulier.)
        var gifts = a.Gifts.Where(g => focus != CookFocus.Other || !g.PrecCrit).ToList();
        if (wd > 0 && gifts.Count > 0)
        {
            double s = 0, ws = 0;
            foreach (var g in gifts.GroupBy(g => g.Card)) { s += a.Weight[g.Key] * g.Average(x => x.Usage); ws += a.Weight[g.Key]; }
            sum += wd * s / ws; weight += wd;
        }
        // Exploiter les ingrédients imposés : tous les dons des cartes imposées doivent servir.
        if (exploit > 0 && ImposedUsage(a) is { } used) { sum += 3 * exploit * used; weight += 3 * exploit; }
        return weight == 0 ? 0.5 : sum / weight;
    }

    /// <summary>Part des dons des cartes imposées qui servent (null : aucune carte imposée ne donne quoi que ce soit).</summary>
    private static double? ImposedUsage(Analysis a)
    {
        var g = a.Gifts.Where(x => a.Weight[x.Card] > 1).ToList();
        return g.Count == 0 ? null : g.Average(x => x.Usage);
    }

    /// <summary>Part (0 à 1) des dons des cartes imposées qui servent à une autre carte du deck ; 1 s'il n'y en a pas.</summary>
    public static double ImposedGiftsUsed(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string> selected) =>
        deck.Count < 2 ? 1 : ImposedUsage(Analyse(kb, deck, CookFocus.All, selected)) ?? 1;

    /// <summary>
    /// Orientation Précision : chaque carte choisie qui peut rater reçoit de la précision d'au moins une alliée (si une carte
    /// disponible peut en donner).
    /// </summary>
    public static bool PrecisionMet(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string> selected, bool precisionAvailable)
    {
        if (!precisionAvailable) return true;
        for (var i = 0; i < deck.Count; i++)
        {
            if (!selected.Contains(deck[i].CardId) || CardSheet.Of(kb, deck[i].CardId, deck[i].TalentId).MissChance <= 0) continue;
            if (!deck.Where((_, j) => j != i).Any(d => AccuracyToAllies(CardSheet.Of(kb, d.CardId, d.TalentId)) > 0)) return false;
        }
        return true;
    }

    /// <summary>Une carte choisie peut-elle rater ses attaques (précision sous 100 %) ?</summary>
    public static bool SelectionMisses(SimKnowledge kb, IReadOnlyList<FixedCard> selection) =>
        selection.Any(f => f.TalentId is { } t ? CardSheet.Of(kb, f.CardId, t).MissChance > 0
            : GrandCuisinier.Allowed(kb, f.CardId, null).Prepend(null).Any(x => CardSheet.Of(kb, f.CardId, x).MissChance > 0));

    // ------------------------------------------------------------------ affichage
    /// <summary>Nom d'un élément en français (minuscules).</summary>
    public static string ElementName(SimKnowledge kb, string el) => el == "*" ? "tous éléments"
        : SpamDrafter.Engines.Analysis.ReportWriter.ElementName(kb, el).ToLowerInvariant();

    /// <summary>Les liens de chaque carte du deck (pour la fiche de Tester et l'outil).</summary>
    public static IReadOnlyList<CardLinks> Links(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, CookFocus focus = CookFocus.Precision)
    {
        var a = Analyse(kb, deck, focus, null);
        var sh = a.Sh;
        string N(int i) => kb.CardName(kb.Card(deck[i].CardId));
        string E(IEnumerable<string> els) => string.Join(", ", els.Distinct().Select(e => ElementName(kb, e)));
        string? richOut = null;
        string Text(IGrouping<(int From, int To), (int From, int To, string Kind, double Amount)> g)
        {
            var parts = new List<string>();
            var rich = new List<string>();
            var c = sh[g.Key.To]; var h = sh[g.Key.From];
            foreach (var k in g.GroupBy(e => e.Kind))
            {
                var amt = k.Sum(e => e.Amount);
                if (k.Key is "crit" or "prec" or "base" && a.Shown.TryGetValue((g.Key.From, g.Key.To, k.Key), out var notes))
                {
                    // Bonus affichés PAR TOUR. Dégâts de base : le bonus s'ajoute à chaque dégât infligé, donc il est multiplié par
                    // le nombre de dégâts que la carte qui reçoit inflige par tour.
                    var hits = k.Key == "base" ? c.DamageLinesPerTurn : 0;
                    var times = hits > 0 ? hits : 1;
                    var rate = notes.Sum(n => n.Rate); var once = notes.Sum(n => n.Once);
                    var sign = k.Key == "prec" ? "−" : "+";
                    var (pct, what) = k.Key switch { "crit" => (" %", " de critique"), "prec" => (" %", " de ratés"), _ => ("", " dégâts de base") };
                    var perTurn = rate > 0 || hits > 0;
                    var total = k.Key == "base" ? (rate + once) * times : rate > 0 ? rate : once;
                    var number = $"{sign}{F(total)}{pct}";
                    var rest = what + (perTurn ? " par tour" : "");
                    var why = string.Join("¶", notes.Select(n => n.Why).Distinct());
                    if (hits > 0) why += $"¶{{vers}} inflige {F(hits)} dégât(s) par tour, et le bonus s'ajoute à chacun : {F(rate + once)} × {F(hits)} = {F(total)}." + (rate > 0 ? "¶Le bonus s'additionne d'un tour à l'autre." : "");
                    why = why.Replace("{de}", N(g.Key.From)).Replace("{vers}", N(g.Key.To)).Replace("|", "/").Replace("⟧", ")");
                    parts.Add(number + rest);
                    rich.Add($"⟦{why}|{number}⟧{rest}");
                    continue;
                }
                rich.Add("");
                parts.Add(k.Key switch
                {
                    "prec" => $"−{F(amt)} % de ratés",
                    "crit" => $"+{F(amt)} % de critique",
                    "base" => $"+{F(amt)} dégâts de base",
                    "elem" => "niveaux " + E(Produced(h).Where(el => Uses(c, el))),
                    "tempo" => h.GivesImmunity && (c.SelfHpGain || c.SelfHpGrowth >= 15) ? "Immunité" : "accélération",
                    "care" => "protection (" + string.Join(", ", new[] { h.Taunts ? "provocation" : null, h.AllyShields ? "bouclier" : null,
                        h.AllyHealUseful > 0 ? "soins" : null, h.TeamResistanceGiven > 0 ? "résistance" : null, h.HidesTeam ? "Fumée" : null }.OfType<string>()) + ")",
                    "power" => $"+{F(amt)} % de dégâts et de soins (Berserk)",
                    var r when r.StartsWith("res:", StringComparison.Ordinal) => $"−{F(amt)} de résistance adverse {E([r[4..]])}",
                    _ => k.Key,
                });
            }
            richOut = string.Join(", ", rich.Select((r, ix) => r.Length > 0 ? r : parts[ix]));
            return string.Join(", ", parts);
        }
        var byPair = a.Edges.GroupBy(e => (e.From, e.To)).ToList();
        var list = new List<CardLinks>();
        for (var i = 0; i < sh.Count; i++)
        {
            var c = sh[i];
            var needs = new List<string>();
            if (c.MissChance > 0) needs.Add($"rate {F(c.MissChance)} % de ses attaques");
            if (c.Hits && c.CritRatio > 1) needs.Add($"critique ×{F(c.CritRatio)}" + (c.EffectOnCrit ? " avec un effet lors d'un coup critique" : ""));
            else if (c.EffectOnCrit) needs.Add("effet lors d'un coup critique");
            if (c.Hits && c.HitsPerTurn >= 1.5) needs.Add($"{F(c.HitsPerTurn)} coups par tour");
            var used = c.LevelWeight.Keys.Concat(c.LevelsUsed).Where(e => e != "*").ToList();
            if (used.Count > 0) needs.Add("utilise " + E(used));
            if (Produced(c).Any()) needs.Add("produit " + E(Produced(c)) + (c.HeartLevels.Count > 0 ? " (Cœur)" : "") + (c.BagLevels > 0 ? " (Sac de frappe)" : ""));
            if (a.Destroys[i]) needs.Add("détruit une carte d'un coup");
            if (a.OnDeath[i]) needs.Add("réagit à une mort");
            var receives = byPair.Where(g => g.Key.To == i).Select(g => new CardGift(g.Key.From, i, Text(g), richOut)).ToList();
            var gives = byPair.Where(g => g.Key.From == i).Select(g => new CardGift(i, g.Key.To, Text(g), richOut)).ToList();
            var unused = a.Gifts.Where(g => g.Card == i && g.Usage == 0).Select(g => GiftName(kb, g.Kind)).ToList();
            var combo = (a.Destroys[i] && a.OnDeath.Where((_, j) => j != i).Any(v => v)) || (a.OnDeath[i] && a.Destroys.Where((_, j) => j != i).Any(v => v));
            if (combo) receives.Add(new CardGift(i, i, "combo de mort avec une carte du deck"));
            list.Add(new CardLinks(i, N(i), needs, receives, gives, unused));
        }
        return list;
    }

    private static string GiftName(SimKnowledge kb, string kind) =>
        kind.StartsWith("niveaux ", StringComparison.Ordinal) ? "niveaux " + ElementName(kb, kind["niveaux ".Length..])
        : kind.StartsWith("baisse de résistance ", StringComparison.Ordinal) ? "baisse de résistance " + ElementName(kb, kind["baisse de résistance ".Length..])
        : kind;

    /// <summary>
    /// Description du deck (fiche de Tester, 02/12/2026) : quelques phrases courtes mais précises sur la façon dont il fonctionne —
    /// qui gagne la partie, qui fournit les niveaux, qui renforce qui, ce qui protège la carte clé, et ce qui manque.
    /// Tout vient des fiches des cartes (aucune phrase écrite pour une carte).
    /// </summary>
    public static IReadOnlyList<string> Describe(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        if (deck.Count < 2) return [];
        var a = Analyse(kb, deck, CookFocus.All, null);
        var sh = a.Sh;
        var links = Links(kb, deck);
        string N(int i) => links[i].Name;
        string List(IEnumerable<string> xs) { var l = xs.Distinct().ToList(); return l.Count <= 1 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " et " + l[^1]; }
        var lines = new List<string>();
        var idea = Planning.VictoryIdea.Of(kb, deck);
        var carriers = idea.Carriers.Select(c => c.Index).ToList();
        if (carriers.Count > 0)
        {
            var total = Math.Max(1, idea.Cards.Sum(c => c.Total));
            var traits = carriers.Select(i =>
            {
                var t = new List<string>();
                if (sh[i].HitsPerTurn >= 1.5) t.Add($"{F(sh[i].HitsPerTurn)} coups par tour");
                if (sh[i].CritRatio > 2 || sh[i].EffectOnCrit) t.Add($"critique ×{F(sh[i].CritRatio)}" + (sh[i].EffectOnCrit ? " avec effet" : ""));
                if (sh[i].LevelWeight.Keys.Any(e => e != "*")) t.Add("dégâts selon les niveaux " + List(sh[i].LevelWeight.Keys.Where(e => e != "*").Select(e => ElementName(kb, e))));
                return N(i) + (t.Count > 0 ? $" ({string.Join(", ", t)})" : "");
            });
            lines.Add($"Le deck gagne surtout avec {List(traits)} : {(100 * idea.Carriers.Sum(c => c.Total) / total).ToString("0", Fr)} % des dégâts prévus sur la partie.");
        }
        // Niveaux d'élément : qui les produit, pour qui.
        foreach (var g in a.Edges.Where(e => e.Kind == "elem").GroupBy(e => e.From))
        {
            var els = Produced(sh[g.Key]).Where(el => g.Any(e => Uses(sh[e.To], el))).Select(el => ElementName(kb, el));
            lines.Add($"{N(g.Key)} produit les niveaux {List(els)} pour {List(g.Select(e => N(e.To)))}.");
        }
        // Renforts : précision, critique, dégâts de base, résistance adverse.
        foreach (var g in a.Edges.Where(e => e.Kind is "prec" or "crit" or "base" || e.Kind.StartsWith("res:", StringComparison.Ordinal)).GroupBy(e => e.From))
        {
            var parts = g.GroupBy(e => e.Kind).Select(k => (k.Key switch
            {
                "prec" => "de la précision", "crit" => "du critique", "base" => "des dégâts de base",
                _ => "une baisse de résistance " + ElementName(kb, k.Key[4..]) + " chez l'adversaire",
            }) + " à " + List(k.Select(e => N(e.To))));
            lines.Add($"{N(g.Key)} donne {List(parts)}.");
        }
        if (a.Key >= 0)
        {
            var care = a.Edges.Where(e => e.Kind == "care").Select(e => N(e.From)).ToList();
            if (care.Count > 0) lines.Add($"{List(care)} protège{(care.Count > 1 ? "nt" : "")} {N(a.Key)}, la carte qui frappe le plus.");
        }
        for (var i = 0; i < sh.Count; i++)
            if (a.Destroys[i] && a.OnDeath.Where((_, j) => j != i).Any(v => v))
                lines.Add($"Combo de mort : {N(i)} détruit une carte d'un coup, ce qui déclenche {List(Enumerable.Range(0, sh.Count).Where(j => j != i && a.OnDeath[j]).Select(N))}.");
        // Ce qui manque.
        var gaps = new List<string>();
        for (var i = 0; i < sh.Count; i++)
        {
            if (sh[i].MissChance > 0 && a.Prec[i] <= 0) gaps.Add($"{N(i)} rate {F(sh[i].MissChance)} % de ses attaques sans aide de précision");
            if (NeedsCrit(sh[i], CookFocus.All) && a.Crit[i] <= 0) gaps.Add($"{N(i)} n'a aucune aide de critique");
            if (UsesLevels(sh[i]) && a.LevelsIn[i] <= 0.05) gaps.Add($"personne ne produit les niveaux dont {N(i)} a besoin");
        }
        foreach (var l in links.Where(l => l.Unused.Count > 0)) gaps.Add($"{List(l.Unused)} de {l.Name} ne sert à personne");
        if (gaps.Count > 0) lines.Add("À savoir : " + string.Join(" ; ", gaps) + ".");
        return lines;
    }

    /// <summary>Les liens du deck en lignes de texte (outil).</summary>
    public static IReadOnlyList<string> Explain(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        var links = Links(kb, deck);
        var lines = new List<string>();
        foreach (var l in links)
        {
            lines.Add($"{l.Name} ({(l.Needs.Count == 0 ? "aucun besoin" : string.Join(", ", l.Needs))})");
            lines.Add("   reçoit : " + (l.Receives.Count == 0 ? "rien" : string.Join(" ; ", l.Receives.Select(g => g.From == g.To ? g.Text : $"{links[g.From].Name} ({g.Text})"))));
            if (l.Gives.Count > 0) lines.Add("   donne : " + string.Join(" ; ", l.Gives.Select(g => $"{links[g.To].Name} ({g.Text})")));
            if (l.Unused.Count > 0) lines.Add("   ne sert à personne : " + string.Join(", ", l.Unused));
        }
        return lines;
    }
}
