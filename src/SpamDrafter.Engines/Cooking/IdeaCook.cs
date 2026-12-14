using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Planning;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Cooking;

/// <summary>
/// Notions de « service » entre cartes : ce qu'une carte apporte à un porteur, et les notes de cohérence d'un deck
/// (liens entre cartes, plan, note réglée sur les decks jugés). (L'ancien essai « Cuisinier par idée » a été retiré : voir
/// <c>docs/rapports/ETAPE4_CUISINIER.md</c>.)
/// </summary>
public static class IdeaCook
{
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
        if (c.CritRatio > 1) v += Sat(h.GivesCrit - h.TeamCritFirstCast + 5 * h.TeamCritPerTurn, 15) * (c.CritChance >= 20 ? 1 : 0.5);
        if (c.SelfHpGain || c.SelfHpGrowth >= 15) v += h.GivesImmunity ? 1 : 0;
        var longCd = c.PowerByCooldown.Where(kv => kv.Key >= 4).Sum(kv => kv.Value) / Math.Max(1, c.PowerByCooldown.Values.Sum());
        v += Sat(h.GivesTempo + (h.Innate.Contains("Temporality") && h.HealPerTurn > 0 ? 0.25 : 0), 0.3) * (0.3 + longCd);
        if (care) v += 0.4 * ((h.Taunts ? 1 : 0) + (h.Shields ? 0.5 : 0) + Sat(h.HealPerTurn, 25) + Sat(h.GivesResistance, 15));
        return v;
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
