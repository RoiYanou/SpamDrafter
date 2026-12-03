using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Planning;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Cooking;

/// <summary>Un deck construit autour d'une idée : le porteur, le deck, son score en course, sa note de cohérence.</summary>
public sealed record IdeaDeck(string CarrierId, IReadOnlyList<DuelSlot> Deck, double Score, int Games, double Coherence);

/// <summary>Résultat : le meilleur deck de chaque idée, du plus fort au moins fort ; candidats essayés, duels joués.</summary>
public sealed record IdeaCookResult(IReadOnlyList<IdeaDeck> Best, int Candidates, int Duels, TimeSpan Elapsed);

/// <summary>Réglages (de l'outil, pas du jeu).</summary>
public sealed record IdeaCookSettings
{
    /// <summary>Joueur de la course (achat des Tox clés + intuition : rapide et plus fort que l'intuition seule, étape 3).</summary>
    public required string Player { get; init; }
    /// <summary>Idées essayées (porteurs).</summary>
    public int Ideas { get; init; } = 3;
    /// <summary>Decks construits par idée (meilleures complétions selon « sert l'idée »).</summary>
    public int PerIdea { get; init; } = 6;
    /// <summary>Paires de duels par adversaire au premier tour de la course (doublées à chaque tour).</summary>
    public int FirstPairs { get; init; } = 1;
    public int Rounds { get; init; } = 3;
    public ulong Seed { get; init; } = 1;
    /// <summary>Collection du joueur (carte → niveau de talent), comme le Cuisinier actuel ; null = tout le jeu.</summary>
    public IReadOnlyDictionary<string, int>? Owned { get; init; }
}

/// <summary>
/// Étape 4 (plan P-034) : le Cuisinier <b>construit autour d'une idée de victoire</b> au lieu de muter des decks au hasard.
/// <list type="number">
/// <item><b>Idées</b> : le porteur est une carte imposée qui frappe, ou une carte que les cartes imposées servent le mieux.</item>
/// <item><b>Complétion</b> : chaque place libre reçoit une carte qui sert le porteur (niveaux qu'il utilise, dégâts de base et
/// critique selon ses coups par tour, Immunité s'il grandit par ses PV max, accélération de ses longues recharges, protection,
/// soins), puis l'équipe ; recherche en faisceau, plusieurs complétions par idée. Talent : celui qui renforce le plus le rôle.</item>
/// <item><b>Choix</b> : course éliminatoire (étape 1d) contre les decks de référence ; on garde le meilleur deck de chaque idée.</item>
/// </list>
/// Rien n'est écrit pour une carte (D-108) : seulement les fiches R2 et les notions de l'étape 2.
/// </summary>
public static class IdeaCook
{
    public static IdeaCookResult Cook(SimKnowledge kb, IReadOnlyList<FixedCard> selection, IReadOnlyList<IReadOnlyList<DuelSlot>> field,
        IdeaCookSettings s, CancellationToken cancel = default, IProgress<(string Stage, double Fraction)>? progress = null)
    {
        var size = kb.Settings.CardsPerDeck;
        GrandCuisinier.Validate(kb, selection, size);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pool = kb.Cards.Select(c => c.Id).Where(id => s.Owned is null || s.Owned.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        string? TalentFor(string id, bool carrier, FixedCard? f) =>
            f?.TalentId ?? GrandCuisinier.Allowed(kb, id, s.Owned).Prepend(null).OrderByDescending(t => RoleValue(kb, id, t, carrier)).First();
        progress?.Report(("Recherche des idées de victoire…", 0));

        // 1. Idées : porteurs possibles.
        var fixedIds = selection.Select(f => f.CardId).ToList();
        var carriers = new List<string>();
        foreach (var id in fixedIds.OrderByDescending(id => Power(CardSheet.Of(kb, id, null))))
            if (CardSheet.Of(kb, id, null).Kills) carriers.Add(id);
        var served = pool.Where(id => !fixedIds.Contains(id) && CardSheet.Of(kb, id, null).Kills)
            .OrderByDescending(id => fixedIds.Sum(f => Serve(kb, CardSheet.Of(kb, f, null), CardSheet.Of(kb, id, null))) * Math.Sqrt(Power(CardSheet.Of(kb, id, null))))
            .Take(s.Ideas);
        carriers = carriers.Take(Math.Max(1, s.Ideas - 1)).Concat(served).Distinct().Take(s.Ideas).ToList();

        // 2. Complétion en faisceau pour chaque idée.
        var candidates = new List<(string Carrier, IReadOnlyList<DuelSlot> Deck)>();
        foreach (var carrier in carriers)
        {
            var start = fixedIds.Contains(carrier) ? fixedIds : fixedIds.Append(carrier).ToList();
            if (start.Count > size) continue;
            var beam = new List<List<string>> { start.ToList() };
            while (beam[0].Count < size)
            {
                var next = new List<(List<string> Deck, double Value)>();
                foreach (var d in beam)
                    foreach (var id in pool.Where(x => !d.Contains(x)))
                    {
                        var nd = d.Append(id).ToList();
                        next.Add((nd, DeckValue(kb, carrier, nd)));
                    }
                beam = next.OrderByDescending(x => x.Value).Select(x => x.Deck)
                    .DistinctBy(x => string.Join("|", x.Order(StringComparer.Ordinal))).Take(s.PerIdea).ToList();
            }
            foreach (var d in beam)
                candidates.Add((carrier, d.Select(id => new DuelSlot(id, TalentFor(id, id == carrier, selection.FirstOrDefault(f => f.CardId == id)))).ToList()));
        }

        // 3. Course éliminatoire contre les decks de référence.
        progress?.Report(("Course entre les decks construits…", 0.1));
        var refField = ReferenceField.Of(field);
        var alive = Enumerable.Range(0, candidates.Count).ToList();
        var sum = new double[candidates.Count];
        var games = new int[candidates.Count];
        var duels = 0;
        var pairs = s.FirstPairs;
        for (var round = 0; round < s.Rounds && alive.Count > 0; round++)
        {
            var settings = new EvaluationSettings { Player = s.Player, PairsPerOpponent = pairs, Seed = s.Seed * 977 + (ulong)round, CollectStats = false };
            var ev = DeckEvaluator.EvaluateMany(kb, alive.Select(k => candidates[k].Deck).ToList(), refField, settings, cancel);
            for (var i = 0; i < alive.Count; i++) { sum[alive[i]] += ev[i].Score * ev[i].Counted; games[alive[i]] += ev[i].Counted; duels += ev[i].Counted; }
            progress?.Report(("Course entre les decks construits…", 0.1 + 0.9 * (round + 1) / s.Rounds));
            if (round == s.Rounds - 1) break;
            // On garde la moitié, mais toujours le meilleur de chaque idée (variété).
            var ordered = alive.OrderByDescending(k => sum[k] / Math.Max(1, games[k])).ToList();
            var keep = ordered.Take((ordered.Count + 1) / 2).ToHashSet();
            foreach (var g in ordered.GroupBy(k => candidates[k].Carrier)) keep.Add(g.First());
            alive = ordered.Where(keep.Contains).ToList();
            pairs *= 2;
        }
        var best = alive.GroupBy(k => candidates[k].Carrier)
            .Select(g => g.OrderByDescending(k => sum[k] / Math.Max(1, games[k])).First())
            .Select(k => new IdeaDeck(candidates[k].Carrier, candidates[k].Deck, sum[k] / Math.Max(1, games[k]), games[k], Coherence(kb, candidates[k].Deck)))
            .OrderByDescending(x => x.Score).ToList();
        return new IdeaCookResult(best, candidates.Count, duels, watch.Elapsed);
    }

    private static double Power(CardSheet s) => s.DamagePerTurn + CardSheet.TypicalHp * (s.DestroysPerTurn + s.HpCutPerTurn);

    private static double Sat(double x, double half) => x <= 0 ? 0 : x / (x + half);

    /// <summary>
    /// Ce que <paramref name="h"/> apporte au porteur <paramref name="c"/> (0 à ≈ 5) : niveaux qu'il utilise, dégâts de base selon
    /// ses coups, critique s'il en vit, Immunité s'il grandit par ses PV max, accélération de ses longues recharges, protection, soins.
    /// </summary>
    public static double Serve(SimKnowledge kb, CardSheet h, CardSheet c) => Serve(kb, h, c, true);

    /// <summary><paramref name="care"/> = false : sans la part « protection, soins » qui sert n'importe quelle carte.</summary>
    public static double Serve(SimKnowledge kb, CardSheet h, CardSheet c, bool care)
    {
        var dmg = Math.Max(1, c.DamagePerTurn);
        var levels = 0.0;
        foreach (var (el, w) in c.LevelWeight)
            levels += w / dmg * (el == "*" ? h.Generates.Values.Sum() / 6 : h.Generates.GetValueOrDefault(el) + h.Generates.GetValueOrDefault("*") / 6
                                  + h.GenerationGrowth.GetValueOrDefault(el) * 5);
        var v = 2 * Sat(levels, 1);
        v += Sat(h.GivesBaseDamage - h.SelfBaseGiven, 3) * Math.Min(2, Math.Max(0.3, c.HitsPerTurn));
        if (c.CritRatio > 1) v += Sat(h.GivesCrit + 5 * h.TeamCritPerTurn, 15) * (c.CritChance >= 20 ? 1 : 0.5);
        if (c.SelfHpGain || c.SelfHpGrowth >= 15) v += h.GivesImmunity ? 1 : 0;
        var longCd = c.PowerByCooldown.Where(kv => kv.Key >= 4).Sum(kv => kv.Value) / Math.Max(1, c.PowerByCooldown.Values.Sum());
        v += Sat(h.GivesTempo + (h.Innate.Contains("Temporality") && h.HealPerTurn > 0 ? 0.25 : 0), 0.3) * (0.3 + longCd);
        if (care) v += 0.4 * ((h.Taunts ? 1 : 0) + (h.Shields ? 0.5 : 0) + Sat(h.HealPerTurn, 25) + Sat(h.GivesResistance, 15));
        return v;
    }

    /// <summary>
    /// Valeur d'un deck pour une idée : les dégâts projetés sur 10 tours de l'idée de victoire (étape 2 : niveaux produits par
    /// l'équipe, bonus qui grandissent, accélération, critique donné), en milliers, + la survie (protection, soins, Immunité d'un
    /// porteur qui grandit par ses PV max). Le porteur compte double : l'idée tourne autour de lui.
    /// </summary>
    private static double DeckValue(SimKnowledge kb, string carrier, IReadOnlyList<string> deck)
    {
        var idea = VictoryIdea.Of(kb, deck.Select(id => new DuelSlot(id, null)).ToList());
        var v = idea.Cards.Sum(c => c.Total * (c.Sheet.CardId == carrier ? 2 : 1)) / 1000.0;
        var c0 = idea.Cards.First(c => c.Sheet.CardId == carrier).Sheet;
        foreach (var h in idea.Cards.Where(c => c.Sheet.CardId != carrier).Select(c => c.Sheet))
        {
            v += 0.4 * ((h.Taunts ? 1 : 0) + (h.Shields ? 0.5 : 0) + Sat(h.HealPerTurn, 25) + Sat(h.GivesResistance, 15));
            if ((c0.SelfHpGain || c0.SelfHpGrowth >= 15) && h.GivesImmunity) v += 1;
        }
        return v;
    }

    /// <summary>🟡 Talent : celui qui renforce le plus son rôle (frapper pour le porteur, servir pour les autres).</summary>
    private static double RoleValue(SimKnowledge kb, string id, string? talent, bool carrier)
    {
        var s = CardSheet.Of(kb, id, talent);
        // Un talent qui change la carte en une autre (Métamorphe) casse l'idée : jamais choisi.
        if (s.GivesTox.Any(t => t.StartsWith("Metamorph", StringComparison.Ordinal))) return double.MinValue;
        return carrier ? s.RoleRaw[CardRole.Finisher] + 50 * (s.SelfHpGrowth > 0 ? 1 : 0)
            : s.RoleRaw[CardRole.Engine] + s.RoleRaw[CardRole.Support] + s.RoleRaw[CardRole.Protector] + 0.002 * s.RoleRaw[CardRole.Finisher];
    }

    /// <summary>
    /// Étape 6 B (D-118) : note de cohérence par les <b>liens entre cartes</b> (0 à 1) : part des cartes liées à au moins une autre
    /// carte du deck. Lien : l'une sert l'autre (niveaux, bonus, accélération, protection : <see cref="Serve"/> ≥ 0,5, dans un sens ou
    /// dans l'autre, la carte servie devant frapper), ou un combo de mort (carnet J1) : une capacité qui détruit une carte visée et une
    /// carte qui réagit à une mort (Tox de départ Vengeur ou Cimetière, talent déclenché par une mort). Ne dépend pas du porteur
    /// désigné : l'ancienne note (<see cref="Coherence"/>) donnait 0 à des combos jugés cohérents par l'utilisateur.
    /// </summary>
    public static double LinkCoherence(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        if (deck.Count < 2) return 1;
        var sheets = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        var destroys = deck.Select(d => kb.Card(d.CardId).Abilities.Where(kb.HasAbility).Any(a => Planning.TipSchemas.DestroysTarget(kb, kb.Ability(a)))).ToList();
        var onDeath = deck.Select((d, i) => sheets[i].Innate.Any(t => t is "Vengeur" or "Cimetierre")
            || (d.TalentId is { } t && kb.Talent(t) is { Trigger: "OnDeath" or "OnDeathOther" })).ToList();
        var linked = 0;
        for (var i = 0; i < deck.Count; i++)
        {
            var ok = false;
            for (var j = 0; j < deck.Count && !ok; j++)
            {
                if (i == j) continue;
                ok = (sheets[j].Hits && Serve(kb, sheets[i], sheets[j]) >= 0.5) || (sheets[i].Hits && Serve(kb, sheets[j], sheets[i]) >= 0.5)
                     || (destroys[i] && onDeath[j]) || (destroys[j] && onDeath[i]);
            }
            if (ok) linked++;
        }
        return linked / (double)deck.Count;
    }

    /// <summary>
    /// Version 2 (avis de l'utilisateur, 01/12/2026 : « personne ne profite de son gain d'élément… sa Temporalité n'accélère pas de
    /// condition de victoire ») : une carte doit servir le <b>plan de victoire</b>. Une carte qui n'est pas porteuse est liée si elle
    /// sert un porteur de l'idée calculée (<see cref="Serve"/> ≥ 0,5) ou fait partie d'un combo de mort ; un porteur est lié si une
    /// autre carte le sert ou s'il fait partie d'un combo de mort.
    /// </summary>
    public static double PlanCoherence(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        if (deck.Count < 2) return 1;
        var idea = VictoryIdea.Of(kb, deck);
        var carriers = idea.Carriers.Select(c => c.Index).ToHashSet();
        var sheets = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        var destroys = deck.Select(d => kb.Card(d.CardId).Abilities.Where(kb.HasAbility).Any(a => Planning.TipSchemas.DestroysTarget(kb, kb.Ability(a)))).ToList();
        var onDeath = deck.Select((d, i) => sheets[i].Innate.Any(t => t is "Vengeur" or "Cimetierre")
            || (d.TalentId is { } t && kb.Talent(t) is { Trigger: "OnDeath" or "OnDeathOther" })).ToList();
        bool Combo(int i) => (destroys[i] && onDeath.Where((_, j) => j != i).Any(x => x)) || (onDeath[i] && destroys.Where((_, j) => j != i).Any(x => x));
        var linked = 0;
        for (var i = 0; i < deck.Count; i++)
        {
            var ok = Combo(i);
            if (!ok && carriers.Contains(i))
                ok = Enumerable.Range(0, deck.Count).Any(j => j != i && Serve(kb, sheets[j], sheets[i]) >= 0.5);
            else if (!ok)
                ok = carriers.Any(c => c != i && sheets[c].Hits && Serve(kb, sheets[i], sheets[c]) >= 0.5);
            if (ok) linked++;
        }
        return linked / (double)deck.Count;
    }

    /// <summary>
    /// Étape 6 B (D-118) : note de cohérence (0 à 1) réglée sur 130 decks jugés par l'utilisateur (01/12/2026) : chance qu'il juge
    /// le deck « cohérent ». Trois notions générales : <see cref="PlanCoherence"/> (chaque carte sert le plan), la force de ce
    /// service sans la part « protection, soins » qui sert n'importe quelle carte (somme, pour chaque carte non porteuse, de son
    /// meilleur <see cref="Serve"/> envers un porteur, plafonné à 3), et le nombre de cartes du même élément (les niveaux d'un
    /// élément servent toutes les cartes de cet élément). 🟡 Validation croisée : 0,83 de bon classement cohérent / sans idée
    /// (0,73 pour la note « plan » seule).
    /// </summary>
    public static double JudgedCoherence(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        if (deck.Count < 2) return 1;
        var idea = VictoryIdea.Of(kb, deck);
        var sh = idea.Cards.Select(c => c.Sheet).ToList();
        var car = idea.Carriers.Select(c => c.Index).ToHashSet();
        var serve = 0.0;
        for (var i = 0; i < deck.Count; i++)
        {
            if (car.Contains(i)) continue;
            var best = car.Where(c => c != i && sh[c].Hits).Select(c => Serve(kb, sh[i], sh[c], false)).DefaultIfEmpty(0).Max();
            serve += Math.Min(3, best);
        }
        // Éléments des capacités (utilisés ou produits), pas l'élément de la carte (demande du 02/12/2026).
        var elem = sh.SelectMany(s => s.AbilityElements).Distinct().Select(e => sh.Count(s => s.AbilityElements.Contains(e))).DefaultIfEmpty(1).Max();
        // Réglée de nouveau le 02/12/2026 sur 224 decks jugés, avec les éléments des capacités : validation croisée 0,88 (0,84 avec
        // l'élément des cartes ; l'ancienne note ne faisait que 0,67 sur les 94 decks jugés après son réglage).
        var x = -4.21 + 0.65 * PlanCoherence(kb, deck) + 0.16 * serve + 1.23 * elem;
        return 1 / (1 + Math.Exp(-x));
    }

    /// <summary>Note de cohérence (0 à 1) : part des cartes, porteurs exceptés, qui servent les porteurs selon l'idée calculée.</summary>
    public static double Coherence(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        var idea = VictoryIdea.Of(kb, deck);
        var others = idea.Cards.Where(c => !idea.Carriers.Contains(c)).ToList();
        if (others.Count == 0) return 1;
        var carriers = idea.Carriers.Select(c => c.Sheet).ToList();
        return others.Count(o => carriers.Any(c => Serve(kb, o.Sheet, c) >= 0.5)) / (double)others.Count;
    }
}
