using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Cooking;

/// <summary>
/// Tenue d'un deck (refonte du Cuisinier, 05/12/2026) : notions générales tirées des decks jugés par l'utilisateur
/// (`docs/reference/LIENS_ENTRE_CARTES.md`, codes E1, C3, P4…). Tout est calculé depuis les fiches des cartes (D-108) : aucune
/// règle pour une carte. 🟡 Poids « logiques » de notre choix, à ajuster avec l'utilisateur ; chaque mesure est dans le rapport.
/// </summary>
public static class DeckBond
{
    /// <summary>🟡 Part de ce que demande une carte à partir de laquelle son élément est « exploité » par le deck.</summary>
    public const double ElementShare = 0.3;

    /// <summary>🟡 Part comptée des niveaux d'un Sac de frappe (seulement si l'adversaire frappe la carte).</summary>
    public const double BagShare = 0.5;

    private static readonly string[] Elements = ["fire", "water", "earth", "nature", "light", "shadow"];

    /// <summary>La carte se change en une autre au hasard (Tox de départ ou talent) : elle compte comme « multi-élément » (E4).</summary>
    public static bool Metamorph(CardSheet s) => s.OwnTox.Keys.Concat(s.Innate).Any(t => t.StartsWith("Metamorph", StringComparison.Ordinal));

    /// <summary>Dégâts et soins par tour liés aux niveaux, par élément ; « * » = élément au hasard (carte métamorphe : tout en « * »).</summary>
    public static List<(string El, double Amount)> Scaled(CardSheet s)
    {
        var parts = CookNeeds.ScaledByElement(s).ToList();
        if (s.LevelWeight.TryGetValue("*", out var any) && any > 0) parts.Add(("*", any * (s.HitsAll ? CardSheet.BoardTargets : 1)));
        if (Metamorph(s)) return [("*", Math.Max(parts.Sum(p => p.Amount), 10))];
        return parts;
    }

    /// <summary>La carte aide ses voisines (Tox AoE sur un soin) : elle doit être en 2ᵉ ou 3ᵉ place (K5).</summary>
    public static bool NeedsMiddle(CardSheet s) => s.OwnTox.ContainsKey("Aoe") && s.HealPerTurn > 0;

    /// <summary>Les places : une carte qui aide ses voisines passe au milieu (K5) ; sinon l'ordre ne change pas.</summary>
    public static IReadOnlyList<DuelSlot> Arrange(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        if (deck.Count < 3) return deck;
        var d = deck.ToList();
        for (var i = 0; i < d.Count; i++)
        {
            if (i != 0 && i != d.Count - 1) continue;
            if (!NeedsMiddle(CardSheet.Of(kb, d[i].CardId, d[i].TalentId))) continue;
            var j = i == 0 ? 1 : d.Count - 2;
            if (NeedsMiddle(CardSheet.Of(kb, d[j].CardId, d[j].TalentId))) continue;
            (d[i], d[j]) = (d[j], d[i]);
        }
        return d;
    }

    /// <summary>Le détail de la tenue d'un deck : chaque mesure, et la note.</summary>
    public sealed record Report(IReadOnlyDictionary<string, double> Parts, double Score);

    public static Report Of(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string>? selected = null,
        IReadOnlyDictionary<string, NeedCorrection>? corrections = null)
    {
        var sh = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        var n = deck.Count;
        var p = new Dictionary<string, double>();

        // ---------------------------------------------------------------- éléments (E1, E3, E4)
        // Éléments exploités : dégâts (tous, pas seulement ceux liés aux niveaux), niveaux et coûts. Une carte métamorphe ne
        // compte pas dans les éléments ni pour faire du deck un deck multi (c'est elle qui serait « au hasard »).
        // Un élément est exploité s'il fait au moins 30 % de ce qu'une carte demande (chaque carte compte, même petite : remarque
        // de l'utilisateur du 05/12/2026, deck à 4 éléments vu comme 2).
        var demand = new Dictionary<string, double>();
        var used = new HashSet<string>();
        var usedBy = sh.Select(_ => new HashSet<string>()).ToList();
        for (var k = 0; k < n; k++)
        {
            var s = sh[k];
            if (Metamorph(s)) continue;
            var own = new Dictionary<string, double>();
            void Add(string el, double v) { if (v > 0) own[el] = own.GetValueOrDefault(el) + v; }
            foreach (var (el, v) in s.Damage) if (Elements.Contains(el) || el == "*") Add(el, v);
            foreach (var (el, amt) in Scaled(s)) Add(el, amt);
            if (s.CostlyAttack) foreach (var (el, c) in s.LevelCost) Add(el, 10 * c);
            var sum = own.Values.Sum();
            foreach (var (el, v) in own)
            {
                demand[el] = demand.GetValueOrDefault(el) + v;
                if (el != "*" && v >= ElementShare * sum) { used.Add(el); usedBy[k].Add(el); }
            }
        }
        var total = demand.Values.Sum();
        var randomShare = total > 0 ? demand.GetValueOrDefault("*") / total : 0;
        var multi = used.Count >= 3 || randomShare >= 0.3;
        p["elements"] = used.Count;
        p["multi"] = multi ? 1 : 0;
        p["hasard"] = randomShare;
        p["metamorphes"] = sh.Count(Metamorph);
        // Deck de 4 éléments ou plus : chaque carte doit nourrir les autres. Une carte dont les bonus d'éléments ne servent qu'à
        // elle (aucune autre carte n'exploite ces éléments) ne tient pas le deck ensemble (#209, Catimimi dans un deck des 6).
        p["bonus_pour_soi"] = used.Count < 4 ? 0 : Enumerable.Range(0, n).Count(k =>
        {
            var gives = Elements.Where(e => sh[k].Generates.GetValueOrDefault(e) > 0).ToList();
            return gives.Count > 0 && gives.All(e => !Enumerable.Range(0, n).Any(j => j != k && usedBy[j].Contains(e)));
        });

        // ---------------------------------------------------------------- production des niveaux (C1, C2, E3, E8)
        // Production nette (coûts du deck retirés, E8), régularité (production tous les 3 tours pour une carte qui frappe chaque
        // tour : moins utile, C2), production au hasard comptée seulement dans un deck multi (E3).
        // Coûts retirés de la production seulement pour les attaques qui coûtent (un soin à coût attend d'avoir les niveaux).
        var cost = Elements.ToDictionary(e => e, e => sh.Where(h => h.CostlyAttack).Sum(h => h.LevelCost.GetValueOrDefault(e)));
        // constant : seulement les sources sûres et régulières (#241, #249) : Cœurs, capacités lancées au moins 1 tour sur 3 ; ni
        // hasard, ni Sac de frappe, ni capacité à longue recharge (elle n'arrive qu'au tour 4 ou 5).
        double Prod(string el, CardSheet recv, bool constant = false)
        {
            var freq = Math.Clamp(recv.HitsPerTurn > 0 ? recv.HitsPerTurn : 1, 0.25, 1);
            double One(CardSheet h, string e)
            {
                // Sac de frappe : seulement si l'adversaire la frappe, source peu sûre comptée à moitié (#228).
                var regular = h.HeartLevels.GetValueOrDefault(e) + (e == h.Element && !constant ? BagShare * h.BagLevels : 0);
                var abil = h.Generates.GetValueOrDefault(e);
                var casts = h.GenerationCasts.GetValueOrDefault(e, 1);
                if (constant) abil = casts < 0.3 ? 0 : Math.Max(0, abil - h.GenerationAtStart.GetValueOrDefault(e));
                return regular + abil * (0.5 + 0.5 * Math.Min(1, casts / freq)) + h.GenerationGrowth.GetValueOrDefault(e) * 5;
            }
            if (el == "*") return Elements.Sum(e => Math.Max(0, sh.Sum(h => One(h, e)) - cost[e])) / 6 + (constant ? 0 : sh.Sum(h => h.Generates.GetValueOrDefault("*")) / 6);
            var own = sh.Sum(h => One(h, el)) - cost.GetValueOrDefault(el);
            return Math.Max(0, own + (multi && !constant ? sh.Sum(h => h.Generates.GetValueOrDefault("*")) / 6 : 0));
        }
        double cover = 0, need = 0, worst = 1, selCover = 0, selNeed = 0;
        for (var i = 0; i < n; i++)
        {
            var parts = Scaled(sh[i]);
            var amount = parts.Sum(x => x.Amount);
            if (amount <= 0) continue;
            var c = parts.Sum(x => x.Amount * CookPriorities.Sat(Prod(x.El, sh[i]), 1)) / amount;
            var cSure = parts.Sum(x => x.Amount * CookPriorities.Sat(Prod(x.El, sh[i], constant: true), 1)) / amount;
            var w = Math.Min(1, amount / CookNeeds.LevelRef) * (selected?.Contains(deck[i].CardId) == true ? CookPriorities.SelectedWeight : 1);
            cover += w * c; need += w;
            if (selected?.Contains(deck[i].CardId) == true) { selCover += cSure; selNeed += 1; }
            if (amount >= 15) worst = Math.Min(worst, 0.5 * c + 0.5 * cSure);
        }
        p["niveaux"] = need > 0 ? cover / need : 1;
        p["niveaux_pire"] = worst;
        // Carte imposée : ses niveaux passent un peu avant ceux des autres (#207 : Blaze Feu/Eau dans un deck tout Eau).
        p["imposee_niveaux"] = selNeed > 0 ? selCover / selNeed : 1;
        // Production gaspillée (E5) : niveaux produits dans des éléments que personne n'exploite (au hasard compris hors deck multi).
        var produced = Elements.ToDictionary(e => e, e => sh.Sum(h => h.ProducedLevels(e)));
        var randomProd = sh.Sum(h => h.Generates.GetValueOrDefault("*"));
        var allProd = produced.Values.Sum() + randomProd;
        var wasted = produced.Where(kv => !used.Contains(kv.Key)).Sum(kv => kv.Value) + (multi ? randomProd * (6 - used.Count) / 6.0 : randomProd);
        p["gaspillage"] = allProd > 0 ? wasted / allProd : 0;
        // Bonus de plusieurs éléments à la fois (#198, #205) : sa valeur suit le nombre d'éléments exploités ; part perdue, carte
        // par carte (une carte de multi-bonus dans un deck à un ou deux éléments perd l'essentiel de ce qu'elle donne).
        p["multibonus_perdu"] = sh.Where(h => Elements.Count(e => h.Generates.GetValueOrDefault(e) > 0) >= 3)
            .Sum(h => Elements.Where(e => !used.Contains(e)).Sum(e => h.Generates.GetValueOrDefault(e)) / Math.Max(1e-9, Elements.Sum(e => h.Generates.GetValueOrDefault(e))));
        // Production au hasard (bonus dans un élément aléatoire) : utile seulement quand le hasard tombe bien, deck irrégulier
        // (#203, #218, #229).
        p["production_hasard"] = allProd > 0 ? randomProd / allProd : 0;
        // Carte imposée changée au hasard au début de la partie (Imprudent) : le deck n'est plus construit autour d'elle (#218).
        // Carte imposée multi-élément (bonus dans 3 éléments ou plus, ou au hasard) : les autres cartes doivent profiter de plusieurs
        // éléments (#250) ; part des autres cartes qui n'en exploitent qu'un.
        var selMulti = Enumerable.Range(0, n).Where(i => selected?.Contains(deck[i].CardId) == true
            && (Elements.Count(e => sh[i].Generates.GetValueOrDefault(e) > 0) >= 3 || sh[i].Generates.GetValueOrDefault("*") > 0)).ToList();
        p["imposee_multi_seule"] = selMulti.Count == 0 ? 0 : Enumerable.Range(0, n).Where(j => !selMulti.Contains(j))
            .Count(j => usedBy[j].Count < 2 && !Scaled(sh[j]).Any(x => x.El == "*")) / (double)Math.Max(1, n - selMulti.Count);
        // … et elle doit être accompagnée de sources constantes dans plusieurs éléments (#254) : part des 3 éléments attendus
        // qui manquent (bonus de départ d'un talent exclu).
        double Sure(CardSheet h, string e) => h.HeartLevels.GetValueOrDefault(e)
            + (h.GenerationCasts.GetValueOrDefault(e, 1) >= 0.3 ? Math.Max(0, h.Generates.GetValueOrDefault(e) - h.GenerationAtStart.GetValueOrDefault(e)) : 0);
        p["imposee_multi_sources"] = selMulti.Count == 0 ? 0 : 1 - Math.Min(3, Elements.Count(e => Enumerable.Range(0, n)
            .Where(j => !selMulti.Contains(j)).Sum(j => Sure(sh[j], e)) >= 0.5)) / 3.0;
        p["imposee_changee"] = Enumerable.Range(0, n).Count(i => selected?.Contains(deck[i].CardId) == true && Metamorph(sh[i]));

        var a = CookPriorities.Analyse(kb, deck, CookFocus.All, selected);

        // ---------------------------------------------------------------- rythme et vitesse (C3, C4, C7)
        // Une carte qui dépense des niveaux doit pouvoir lancer tôt et au moins 1 tour sur 2 (rythme de CookNeeds : amorçage et
        // régime, l'élément le moins produit décide).
        // Seulement si la capacité qui coûte est une attaque (un soin à coût, utilisé quand on peut, ne compte pas).
        var rhythms = Enumerable.Range(0, n).Where(i => sh[i].LevelCost.Count > 0 && sh[i].CostlyAttack)
            .Select(i => CookNeeds.Satisfied(deck, i, NeedKind.Rythme, corrections, a)).ToList();
        p["rythme_pire"] = rhythms.DefaultIfEmpty(1).Min();
        // Deck lent : part de la force qui vient de longues recharges ou d'une croissance lente, sur les cartes qui frappent.
        var longCd = sh.Select(s => s.PowerByCooldown.Where(kv => kv.Key >= 4).Sum(kv => kv.Value) / Math.Max(1e-9, s.PowerByCooldown.Values.Sum())).ToList();
        var hitters = Enumerable.Range(0, n).Where(i => sh[i].DamagePerTurn > 0).ToList();
        p["lenteur"] = hitters.Count == 0 ? 0 : hitters.Average(i => Math.Max(longCd[i], CookNeeds.GrowthShare(sh[i])));

        // ---------------------------------------------------------------- précision (P4)
        // Précision reçue en milieu de partie (dons × lancers × chance de toucher, tour 5) contre sa chance de rater. Dons à toute
        // l'équipe (elle comprise) pour chacune ; dons à une seule alliée visée : à la carte qui rate le plus. Sous 35 % du manque
        // couvert, la carte ne compte presque pas (ex. 10 % de précision au départ : Incisif seul, +2 par tour, ne suffit pas ;
        // Fleurmarine Incisif, ≈ 8 par tour, suffit ; remarque de l'utilisateur du 05/12/2026).
        var precMissing = 0.0;
        var team = sh.Sum(h => h.TeamAccuracyGiven);
        var neediest = Enumerable.Range(0, n).Where(i => sh[i].Hits).OrderByDescending(i => sh[i].MissChance).DefaultIfEmpty(-1).First();
        for (var i = 0; i < n; i++)
        {
            var s = sh[i];
            // Une carte qui compte sur le critique (besoin ou chance reçue) perd aussi ses critiques quand elle rate : seuil 20 % (#223).
            var critUser = s.CritChance >= 30 || s.CritRatio >= 2 || a.Crit[i] > 0;
            if (s.MissChance < (critUser ? 20 : 30) || !s.Hits) continue;
            var targeted = i != neediest ? 0 : Enumerable.Range(0, n).Where(j => j != i)
                .Sum(j => Math.Max(0, sh[j].GivesAccuracy - sh[j].TeamAccuracyGiven - sh[j].SelfAccuracyGiven));
            var cov = Math.Min(1, (team + targeted + s.SelfAccuracyGiven) / s.MissChance);
            if (cov < 0.35) precMissing += (1 - cov / 0.35) * s.MissChance / 90;
        }
        p["precision_manque"] = precMissing;

        // ---------------------------------------------------------------- dons d'équipe gâchés (#171)
        // Précision donnée à toute l'équipe : utile si au moins deux alliées en profitent.
        // Gâché : précision donnée aux alliées qui ne ratent pas ; compte selon la quantité (30 en milieu de partie = un don plein),
        // un petit don qui accompagne une attaque compte peu.
        var wastedGifts = 0.0;
        for (var j = 0; j < n; j++)
        {
            var others = Enumerable.Range(0, n).Where(i => i != j).ToList();
            var users = others.Count(i => sh[i].MissChance > 0 && sh[i].Hits);
            if (sh[j].TeamAccuracyGiven > 0 && users < 2) wastedGifts += Math.Min(1, sh[j].TeamAccuracyGiven / 30) * (others.Count - users) / others.Count;
        }
        p["dons_gaches"] = wastedGifts;

        // ---------------------------------------------------------------- temps (T1 à T5)
        var slow = Enumerable.Range(0, n).Where(i => longCd[i] >= 0.5 && !sh[i].OwnTox.ContainsKey("Reset")).ToList();
        var accel = Enumerable.Range(0, n).Where(i => sh[i].GivesTempo > 0 || sh[i].GivesTempoTox).ToList();
        p["lentes"] = slow.Count;
        p["accelerateurs"] = accel.Count;
        // Un accélérateur n'aide qu'une carte à la fois (T1) : sans autre carte lente à aider, il ne sert pas.
        p["acc_inutiles"] = accel.Count(j => !slow.Any(i => i != j));
        // Trop de longues recharges : deck passif, fragile à l'Éternité (T2), sauf une remise de toute l'équipe.
        var teamTempo = sh.Any(s => s.TeamTempo);
        p["lentes_seules"] = Math.Max(0, slow.Count - accel.Count - 1 - (teamTempo ? 1 : 0));
        p["immunite"] = slow.Count >= 2 && sh.Any(s => s.GivesImmunity) ? 1 : 0;
        // Recharge de 7 avec un accélérateur : accélérée deux fois avant son lancer (T3).
        p["recharge7"] = accel.Count > 0 && slow.Any(i => sh[i].PowerByCooldown.ContainsKey(7)) ? 1 : 0;
        // Remise de toute l'équipe : profite aux recharges de 3 (T5).
        p["recharge3"] = teamTempo ? sh.Count(s => s.PowerByCooldown.ContainsKey(3)) : 0;

        // ---------------------------------------------------------------- défense (T6, T7)
        // Plusieurs cartes qu'on ne veut pas taper (elles produisent ou renvoient quand on les frappe) et une carte fragile qui
        // menace : la cible évidente (T6).
        var punish = sh.Count(s => s.BagLevels > 0 || s.OwnTox.Keys.Any(t => t is "ContreCoup" or "Renvoie" or "Revanche"));
        p["cible_evidente"] = punish >= 2 && sh.Any(s => s.Hp < 600 && s.Kills && s.SelfCare < 0.5) ? 1 : 0;
        // Deux provocations en même temps : l'attaquant choisit parmi elles (T7).
        p["provocations"] = Math.Max(0, sh.Count(s => s.Taunts || s.OwnTox.ContainsKey("Protection")) - 1);

        // ---------------------------------------------------------------- besoins des cartes (P1, P2, P5, K1 à K4)
        // Dégâts de base pour plusieurs coups par tour, critique (dans les deux sens), Berserk, PV max, Spamtons, combos de mort,
        // protection : part des besoins couverte par le deck (poids des besoins des cartes).
        double got = 0, want = 0;
        for (var i = 0; i < n; i++)
            foreach (var nd in CookNeeds.Of(kb, deck[i].CardId, deck[i].TalentId, corrections))
            {
                if (nd.Kind is NeedKind.Precision or NeedKind.NiveauxDegats or NeedKind.Rythme or NeedKind.ResistanceAdverse) continue;
                var w = nd.Weight * (selected?.Contains(deck[i].CardId) == true ? CookPriorities.SelectedWeight : 1);
                got += w * CookNeeds.Satisfied(deck, i, nd.Kind, corrections, a);
                want += w;
            }
        p["besoins"] = want > 0 ? got / want : 1;
        // Effet sur coup critique sans gain de critique dans le deck (#194) : l'effet ne sortira presque jamais.
        p["effet_critique_seul"] = Enumerable.Range(0, n).Count(i => sh[i].EffectOnCrit && !sh[i].CritEffectBothSides
            && CookNeeds.Satisfied(deck, i, NeedKind.Critique, corrections, a) < 0.3);

        // ---------------------------------------------------------------- signature de la carte imposée (05/12/2026)
        // Ce que la carte imposée a de particulier (critique donné, Immunité, plusieurs éléments…) et la part des autres cartes qui
        // en profitent (CardGifts) ; et, pour les autres cartes qui donnent quelque chose, la part de leurs alliées servies.
        var prof = deck.Select(d => CardGifts.Of(kb, d.CardId, d.TalentId, corrections)).ToList();
        bool Sel(int i) => selected?.Contains(deck[i].CardId) == true;
        var sig = Enumerable.Range(0, n).Where(Sel).Select(i => CardGifts.Signature(kb, prof, i)).OfType<double>().ToList();
        p["signature"] = sig.Count == 0 ? 0 : sig.Average();
        // Don de la carte imposée à une alliée tirée au hasard (Catixy, 06/12/2026) : une alliée qui ne peut pas s'en servir le
        // gâche (le joueur ne choisit pas qui le reçoit) ; part des alliées qui n'en tirent rien.
        p["don_hasard_perdu"] = Enumerable.Range(0, n).Where(i => Sel(i) && prof[i].RandomGift && prof[i].Gifts.Count > 0)
            .Select(i => Enumerable.Range(0, n).Where(k => k != i)
                .Count(k => prof[i].Gifts.Max(g => CardGifts.Benefit(g, prof[i], prof[k], CardGifts.Levels(prof, k))) < 0.1) / (double)Math.Max(1, n - 1))
            .DefaultIfEmpty(0).Max();
        var served = Enumerable.Range(0, n).Where(i => !Sel(i)).Select(i => CardGifts.Signature(kb, prof, i)).OfType<double>().ToList();
        p["dons_servis"] = served.Count == 0 ? 0 : served.Average();
        // Pénalités qui dépendent de la carte imposée : une carte imposée à plusieurs éléments ou au hasard veut un deck à
        // plusieurs éléments (les pénalités d'éléments ne comptent plus) ; hasard + hasard reste mauvais.
        p["imposee_multi"] = Enumerable.Range(0, n).Any(i => Sel(i) && (prof[i].Multi || prof[i].Random)) ? 1 : 0;
        p["cartes_hasard"] = prof.Count(x => x.Random);
        // Une carte imposée qui donne l'Immunité ou protège : les cartes lentes sont la cible de son don, plus une faiblesse.
        p["imposee_protege"] = Enumerable.Range(0, n).Any(i => Sel(i) && (prof[i].Gifts.Contains(Gift.Immunite) || prof[i].Gifts.Contains(Gift.Protection))) ? 1 : 0;

        p["sans_talent"] = deck.Count(d => d.TalentId is null && kb.Card(d.CardId).Talents.Count > 0);
        p["place"] = Enumerable.Range(0, n).Count(i => (i == 0 || i == n - 1) && NeedsMiddle(sh[i]));
        return new Report(p, Score(p));
    }

    /// <summary>
    /// 🟡 Note de tenue (environ 0 à 1, peut être négative). Poids « logiques » (05/12/2026), à ajuster avec l'utilisateur :
    /// base = production des niveaux (moyenne ½, carte la moins servie ½) ; éléments : 4 ou 5 (hors deck des 6) −0,3, hasard hors deck multi −part, métamorphe −0,2, deck multi −0,2, gaspillage −0,3 × part ; rythme −0,3 × manque ;
    /// lenteur −0,4 au-delà de la moitié ; précision −0,4 par carte qui rate sans gain ; don d'équipe gâché −0,1 ; accélérateur
    /// inutile −0,1 ; carte lente en trop −0,15 ; Immunité +0,05 ; recharge 7 accélérée +0,05 ; recharges de 3 avec remise
    /// d'équipe +0,03 chacune ; cible évidente −0,15 ; provocation en trop −0,05 ; carte au mauvais bout −0,1 ; besoins couverts
    /// +0,2 × part.
    /// </summary>
    public static double Score(IReadOnlyDictionary<string, double> p)
    {
        var v = 0.5 * p["niveaux"] + 0.5 * p["niveaux_pire"];
        var single = p["multi"] == 0;
        // Carte imposée à plusieurs éléments ou au hasard (05/12/2026) : le deck à plusieurs éléments est le but, pas un défaut.
        var multiWanted = p.GetValueOrDefault("imposee_multi") > 0;
        var protectedSlow = p.GetValueOrDefault("imposee_protege") > 0;
        // Au plus 3 éléments, sauf un deck des 6 éléments (beaucoup de hasard) : 4 ou 5 éléments −0,3 (E1).
        if (!multiWanted && p["elements"] > 3 && p["elements"] < 6 && p["hasard"] < 0.3) v -= 0.3;
        if (single) v -= p["hasard"];
        else if (!multiWanted) v -= 0.2;
        v -= 0.2 * p["metamorphes"];
        if (!multiWanted) v -= 0.3 * p["gaspillage"];
        v -= 0.3 * (1 - p["rythme_pire"]);
        v -= (protectedSlow ? 0.2 : 0.4) * Math.Max(0, p["lenteur"] - 0.5);
        v -= 0.4 * p["precision_manque"];
        v -= 0.1 * p["dons_gaches"];
        v -= 0.1 * p["acc_inutiles"];
        v -= 0.15 * Math.Max(0, p["lentes_seules"] - (protectedSlow ? 1 : 0));
        v += 0.05 * p["immunite"] + 0.05 * p["recharge7"] + 0.03 * p["recharge3"];
        v -= 0.15 * p["cible_evidente"] + 0.05 * p["provocations"] + 0.1 * p["place"];
        // Besoins couverts (critique, précision, protection…) : 0,2 → 0,4 le 06/12/2026 (remarque de l'utilisateur : l'orientation
        // élémentaire ne doit pas faire oublier ces liens ; accord avec les 295 avis inchangé).
        v += 0.4 * p["besoins"];
        // Ajustements des decks 192 à 231 (05/12/2026).
        if (!multiWanted) v -= 0.25 * p["multibonus_perdu"];
        // Hasard + hasard = mauvais (remarque de l'utilisateur du 05/12/2026) : avec une carte imposée à plusieurs éléments, la
        // production au hasard ne coûte que s'il y a au moins deux cartes au hasard.
        if (!multiWanted || p.GetValueOrDefault("cartes_hasard") >= 2) v -= 0.3 * p["production_hasard"];
        v -= 0.5 * p["imposee_changee"];
        v -= 0.1 * p["effet_critique_seul"];
        v -= 0.15 * p["bonus_pour_soi"];
        v += 0.2 * p["imposee_niveaux"];
        v -= 0.15 * p["imposee_multi_seule"];
        v -= 0.15 * p["imposee_multi_sources"];
        // Signature de la carte imposée (05/12/2026) : +0,5 × part (poids 1 essayé : l'accord avec les 295 avis tombait de 0,86 à
        // 0,80 ; à 0,5 il reste à 0,85) ; dons des autres cartes servis : un peu.
        v += 0.5 * p.GetValueOrDefault("signature");
        v += 0.2 * p.GetValueOrDefault("dons_servis");
        // Don au hasard gâché (06/12/2026) : −0,3 × part des alliées qui n'en tirent rien.
        v -= 0.3 * p.GetValueOrDefault("don_hasard_perdu");
        return v;
    }

    /// <summary>Note utilisée par le Cuisinier : moitié tenue, moitié cohérence jugée (<see cref="IdeaCook.JudgedCoherence"/>).</summary>
    public static double Bond(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string>? selected = null,
        IReadOnlyDictionary<string, NeedCorrection>? corrections = null) =>
        0.5 * Of(kb, deck, selected, corrections).Score + 0.5 * IdeaCook.JudgedCoherence(kb, deck);
}
