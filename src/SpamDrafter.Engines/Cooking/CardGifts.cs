using System.Collections.Concurrent;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Cooking;

/// <summary>Ce qu'une carte peut donner à ses alliées (calculé depuis sa fiche).</summary>
public enum Gift
{
    Critique, DegatsCritiques, Precision, Acceleration, Immunite, Protection, DegatsBase, PvMax, Resistance, Spamtons,
    /// <summary>Elle produit ou utilise plusieurs éléments, ou un élément au hasard.</summary>
    Elements,
}

/// <summary>
/// Signature d'une carte (demande de l'utilisateur du 05/12/2026) : ce qu'elle apporte de particulier (critique donné à une
/// alliée, Immunité, plusieurs éléments…) et la part de ses alliées qui en profitent. Le deck doit exploiter ce que la carte
/// imposée a d'unique. Tout est calculé depuis les fiches des cartes (D-108) : aucune règle pour une carte.
/// 🟡 Seuils et poids de notre choix, à régler avec l'utilisateur.
/// </summary>
public static class CardGifts
{
    private static readonly string[] Elements = ["fire", "water", "earth", "nature", "light", "shadow"];

    /// <summary>Profil d'une carte pour les dons : ce qu'elle donne et ce dont elle profite.</summary>
    /// <param name="CritPower">Dégâts par tour gagnés en plus si tous ses coups devenaient critiques ((multiplicateur − 1) × dégâts).</param>
    /// <param name="CritEffect">Elle a un effet lors d'un coup critique (il compte même si ses dégâts sont faibles).</param>
    /// <param name="Scaled">Dégâts et soins par tour qui dépendent des niveaux, par élément.</param>
    /// <param name="Produces">Niveaux qu'elle produit par tour, par élément (Cœurs, capacités, croissance ; « * » au hasard).</param>
    /// <param name="RandomGift">Elle donne ses bonus à une alliée tirée au hasard (pas choisie).</param>
    public sealed record Profile(IReadOnlyList<Gift> Gifts, IReadOnlyDictionary<NeedKind, double> Needs, bool Multi, bool Random,
        bool Slow, bool Hits, double MissChance, IReadOnlySet<string> HitElements, IReadOnlySet<string> LowersResistance,
        double CritPower = 0, bool CritEffect = false, IReadOnlyDictionary<string, double>? Scaled = null,
        IReadOnlyDictionary<string, double>? Produces = null, bool RandomGift = false, IReadOnlyDictionary<string, double>? HitDamage = null);

    private static readonly ConcurrentDictionary<(SimKnowledge, string, string?, object?), Profile> Cache = new();

    /// <summary>Elle produit (capacités, Cœurs) ou utilise (niveaux, coûts) au moins 3 éléments.</summary>
    public static bool MultiElement(CardSheet s) =>
        Elements.Count(e => s.Generates.GetValueOrDefault(e) > 0 || s.HeartLevels.GetValueOrDefault(e) > 0) >= 3
        || s.LevelWeight.Keys.Concat(s.LevelCost.Keys).Concat(s.LevelsUsed).Where(Elements.Contains).Distinct().Count() >= 3;

    /// <summary>Elle produit dans un élément au hasard, ou frappe (ou se sert des niveaux) d'un élément au hasard.</summary>
    public static bool RandomElement(CardSheet s) =>
        s.Generates.GetValueOrDefault("*") > 0 || s.LevelWeight.GetValueOrDefault("*") > 0
        || s.Damage.GetValueOrDefault("*") >= 0.3 * Math.Max(1e-9, s.DamagePerTurn) && s.DamagePerTurn > 0;

    public static Profile Of(SimKnowledge kb, string cardId, string? talentId, IReadOnlyDictionary<string, NeedCorrection>? corrections) =>
        Cache.GetOrAdd((kb, cardId, talentId, corrections), _ =>
        {
            var s = CardSheet.Of(kb, cardId, talentId);
            var g = new List<Gift>();
            // Carte qui se change en une autre au hasard (Imprudent…) : rien de particulier à exploiter (elle ne sera pas jouée).
            if (DeckBond.Metamorph(s))
                return new Profile(g, new Dictionary<NeedKind, double>(), false, false, false, false, 0, new HashSet<string>(), new HashSet<string>());
            if (s.GivesCrit - s.SelfCritGiven > 0 || s.TeamCritGiven > 0 || s.TeamCritPerTurn > 0) g.Add(Gift.Critique);
            if (s.GivesCritRatio > 0) g.Add(Gift.DegatsCritiques);
            if (s.GivesAccuracy - s.SelfAccuracyGiven > 0) g.Add(Gift.Precision);
            if (s.GivesTempo > 0 || s.GivesTempoTox || s.TeamTempo) g.Add(Gift.Acceleration);
            if (s.GivesImmunity) g.Add(Gift.Immunite);
            if (CookPriorities.TeamCare(s) >= 0.5) g.Add(Gift.Protection);
            if (s.GivesBaseDamage - s.SelfBaseGiven > 0) g.Add(Gift.DegatsBase);
            if (s.GivesHpMax - Math.Max(0, s.SelfHpGrowth) > 0) g.Add(Gift.PvMax);
            if (s.EnemyResistanceDownBy.Values.Any(v => v > 0)) g.Add(Gift.Resistance);
            if (s.ExtraSpamtons > 0) g.Add(Gift.Spamtons);
            var multi = MultiElement(s);
            var random = RandomElement(s);
            if (multi || random) g.Add(Gift.Elements);
            var needs = new Dictionary<NeedKind, double>();
            foreach (var n in CookNeeds.Of(kb, cardId, talentId, corrections)) needs[n.Kind] = Math.Max(needs.GetValueOrDefault(n.Kind), n.Weight);
            var power = Math.Max(1e-9, s.PowerByCooldown.Values.Sum());
            var slow = s.PowerByCooldown.Where(kv => kv.Key >= 4).Sum(kv => kv.Value) / power >= 0.5 && !s.OwnTox.ContainsKey("Reset");
            // 🔒 Dégâts = (valeur + bonus) × (1 + 0,1 × niveau) × multiplicateur critique : un gain de chance de critique rapporte
            // (multiplicateur − 1) × dégâts (sans le poison, qui n'est pas un coup).
            var hitDamage = s.Damage.Where(kv => kv.Key != "poison").Sum(kv => Math.Max(0, kv.Value));
            var critPower = s.Hits ? Math.Max(0, s.CritRatio - 1) * hitDamage : 0;
            var scaled = CookNeeds.ScaledByElement(s).GroupBy(x => x.El).ToDictionary(x => x.Key, x => x.Sum(y => y.Amount));
            var produces = new Dictionary<string, double>();
            foreach (var e in Elements.Append("*"))
            {
                var v = s.HeartLevels.GetValueOrDefault(e) + s.Generates.GetValueOrDefault(e) + 5 * s.GenerationGrowth.GetValueOrDefault(e)
                        + (e == s.Element ? DeckBond.BagShare * s.BagLevels : 0);
                if (v > 0) produces[e] = v;
            }
            return new Profile(g, needs, multi, random, slow, s.Hits, s.MissChance,
                s.Damage.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToHashSet(),
                s.EnemyResistanceDownBy.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToHashSet(),
                critPower, s.EffectOnCrit && !s.CritEffectBothSides, scaled, produces, s.TargetedGifts.Any(t => t.Random),
                s.Damage.Where(kv => kv.Key != "poison" && kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value * CookNeeds.CritFactor(s)));
        });

    /// <summary>
    /// Ce que la carte <paramref name="k"/> tire du don <paramref name="g"/> de la carte <paramref name="giver"/> (−1 à 1).
    /// Plusieurs éléments (remarque de l'utilisateur du 05/12/2026) : multi + multi = bien, multi + hasard = bien,
    /// hasard + hasard = mauvais.
    /// </summary>
    public static double Benefit(Gift g, Profile giver, Profile k, double levels = 1)
    {
        double N(NeedKind kind) => k.Needs.GetValueOrDefault(kind);
        // Un bonus de dégâts vaut selon la force de la carte qui le reçoit (remarque de l'utilisateur du 06/12/2026) : ses dégâts
        // et les niveaux de ses éléments que le deck lui fournit (levels : 0,5 sans niveaux, 1 bien servie).
        return g switch
        {
            Gift.Critique => Math.Max(k.CritEffect ? 1 : 0, Math.Min(1, k.CritPower * levels / CritRef)),
            Gift.DegatsCritiques => Math.Min(1, 2 * N(NeedKind.DegatsCritiques)) * levels,
            Gift.Precision => k.Hits && k.MissChance > 0 ? Math.Min(1, k.MissChance / 30) * levels : 0,
            Gift.Acceleration => N(NeedKind.Acceleration),
            // Immunité : protège une carte qui grossit, une carte fragile qui frappe fort, ou une carte lente (elle doit tenir
            // jusqu'à son lancer).
            Gift.Immunite => Math.Max(Math.Max(Math.Min(1, 2 * N(NeedKind.Immunite)), N(NeedKind.Protection)), k.Slow ? 1 : 0),
            Gift.Protection => N(NeedKind.Protection),
            Gift.DegatsBase => N(NeedKind.DegatsBase) * levels,
            Gift.PvMax => Math.Max(N(NeedKind.PvMax), Math.Min(1, 2 * N(NeedKind.Immunite))),
            // Baisse de résistance ennemie : elle vaut selon les dégâts de la carte dans ces éléments (06/12/2026 : une carte qui frappe
            // peu dans l'élément n'en tire presque rien ; avant, toute carte qui frappait dans l'élément comptait 1).
            Gift.Resistance => k.Hits ? Math.Min(1, (k.HitDamage ?? new Dictionary<string, double>())
                .Where(kv => giver.LowersResistance.Contains("*") || giver.LowersResistance.Contains(kv.Key)).Sum(kv => kv.Value) * levels / ResistanceRef) : 0,
            Gift.Spamtons => N(NeedKind.Spamtons),
            Gift.Elements => giver.Multi ? (k.Multi || k.Random ? 1 : 0)
                : k.Multi ? 1 : k.Random ? -0.5 : 0,
            _ => 0,
        };
    }

    /// <summary>
    /// 🟡 Gain de dégâts par tour (si tous ses coups devenaient critiques, niveaux compris) à partir duquel une carte profite
    /// pleinement d'un don de critique.
    /// </summary>
    public const double CritRef = 30;

    /// <summary>🟡 Dégâts par tour dans un élément (critique moyen compris) à partir desquels une carte profite pleinement d'une
    /// baisse de résistance ennemie dans cet élément.</summary>
    public const double ResistanceRef = 40;

    /// <summary>
    /// Niveaux que le deck fournit à la carte <paramref name="k"/> : 0,5 si aucun de ses éléments n'est produit, 1 si tous le
    /// sont bien (même mesure que la tenue : production par tour, saturée). Une carte dont les coups ne dépendent pas des niveaux : 1.
    /// </summary>
    public static double Levels(IReadOnlyList<Profile> deck, int k)
    {
        var sc = deck[k].Scaled;
        if (sc is null || sc.Count == 0) return 1;
        var total = sc.Values.Sum();
        if (total <= 0) return 1;
        double Prod(string el) => deck.Sum(p => (p.Produces?.GetValueOrDefault(el) ?? 0) + (p.Produces?.GetValueOrDefault("*") ?? 0) / 6);
        var cover = sc.Sum(kv => kv.Value * CookPriorities.Sat(Prod(kv.Key), 1)) / total;
        return 0.5 + 0.5 * cover;
    }

    /// <summary>🟡 Part des cartes du jeu qui ont un don à partir de laquelle il n'est plus « particulier » (poids réduit).</summary>
    public const double RareShare = 0.1;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SimKnowledge, Dictionary<Gift, double>> Rarity = new();

    /// <summary>Poids d'un don selon sa rareté (1 si au plus 10 % des cartes du jeu l'ont ; un don courant pèse moins).</summary>
    public static double RarityWeight(SimKnowledge kb, Gift g)
    {
        var r = Rarity.GetValue(kb, k =>
        {
            var all = k.Cards.Select(c => Of(k, c.Id, null, null)).ToList();
            return Enum.GetValues<Gift>().ToDictionary(x => x, x => Math.Min(1, RareShare / Math.Max(1e-9, all.Count(p => p.Gifts.Contains(x)) / (double)Math.Max(1, all.Count))));
        });
        return r.GetValueOrDefault(g, 1);
    }

    /// <summary>
    /// Signature de la carte <paramref name="i"/> dans le deck : pour chacun de ses dons, part de ses alliées qui en profitent ;
    /// moitié le don le mieux exploité, moitié la moyenne de ses dons. Null si la carte ne donne rien de particulier.
    /// </summary>
    public static double? Signature(SimKnowledge kb, IReadOnlyList<Profile> deck, int i)
    {
        var giver = deck[i];
        if (giver.Gifts.Count == 0 || deck.Count < 2) return null;
        var shares = giver.Gifts.Select(g => RarityWeight(kb, g) * Math.Clamp(Enumerable.Range(0, deck.Count).Where(k => k != i)
            .Sum(k => Benefit(g, giver, deck[k], Levels(deck, k))) / (deck.Count - 1), -1, 1)).ToList();
        return 0.5 * shares.Max() + 0.5 * shares.Average();
    }

    /// <summary>Signature moyenne des cartes imposées (0 si aucune ne donne rien de particulier).</summary>
    public static double ImposedSignature(SimKnowledge kb, IReadOnlyList<DuelSlot> deck, IReadOnlyCollection<string> selected,
        IReadOnlyDictionary<string, NeedCorrection>? corrections)
    {
        var prof = deck.Select(d => Of(kb, d.CardId, d.TalentId, corrections)).ToList();
        var v = Enumerable.Range(0, deck.Count).Where(i => selected.Contains(deck[i].CardId))
            .Select(i => Signature(kb, prof, i)).OfType<double>().ToList();
        return v.Count == 0 ? 0 : v.Average();
    }
}
