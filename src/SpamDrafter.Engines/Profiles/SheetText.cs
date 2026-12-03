using System.Text;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Profiles;

/// <summary>Fiches lisibles (phase R2, D-112) : une carte, ou le tableau des Tox. Textes en français, sans référence interne.</summary>
public static class SheetText
{
    public static string Element(SimKnowledge kb, string el) => el == "*" ? "tous les éléments / au hasard" : kb.Text("Element.Name." + el) ?? el;

    private static string Num(double v) => v >= 10 ? v.ToString("0") : v.ToString("0.#");

    /// <summary>Fiche d'une carte (avec son talent), en lignes de texte.</summary>
    public static string Card(SimKnowledge kb, string cardId, string? talentId)
    {
        var def = kb.Card(cardId);
        var s = CardSheet.Of(kb, cardId, talentId);
        var roles = CardRoles.For(kb);
        var sb = new StringBuilder();
        var talent = talentId is null ? "" : " · talent « " + kb.AbilityName(talentId) + " »";
        sb.AppendLine($"{kb.CardName(def)} — {Element(kb, def.Element)}, {def.Hp} PV, revenu {def.GoldIncome}{talent}");
        var rs = roles.Of(s);
        sb.AppendLine("Rôles : " + (rs.Count == 0 ? "aucun rôle marqué"
            : string.Join(", ", rs.Select(r => $"{CardRoles.Label(r)} (au-dessus de {roles.Rank(s, r):P0} des cartes)"))));
        if (s.Hits)
        {
            var els = string.Join(", ", s.Damage.OrderByDescending(kv => kv.Value).Select(kv => $"{Element(kb, kv.Key)} {Num(kv.Value)}"));
            var crit = s.CritChance > 0 && s.CritRatio > 1 ? $" ; critique {s.CritChance:0} % ×{s.CritRatio:0.#}" : "";
            sb.AppendLine($"Frappe : ≈ {Num(s.DamagePerTurn)} dégâts par tour, toutes cibles ({els}){(s.HitsAll ? " ; touche toutes les cartes adverses" : "")}{crit}.");
        }
        else sb.AppendLine("Frappe : ne frappe pas.");
        if (s.DestroysPerTurn > 0) sb.AppendLine($"Détruit directement une carte adverse (une fois tous les {1 / s.DestroysPerTurn:0} tours).");
        if (s.HpCutPerTurn > 0) sb.AppendLine($"Réduit d'un coup les PV d'une carte adverse (≈ {s.HpCutPerTurn:P0} de ses PV max par tour).");
        if (s.SelfHpGain) sb.AppendLine("Prend les PV max d'une carte visée.");
        if (s.HealPerTurn > 0) sb.AppendLine($"Soigne : ≈ {Num(s.HealPerTurn)} PV par tour.");
        if (s.LevelsUsed.Count > 0)
            sb.AppendLine("Utilise les niveaux de : " + string.Join(", ", s.LevelsUsed.OrderByDescending(e => s.LevelWeight.GetValueOrDefault(e)).Select(e => Element(kb, e))) + ".");
        var gives = new List<string>();
        foreach (var (el, v) in s.Generates.OrderByDescending(kv => kv.Value)) gives.Add($"+{Num(v)} niveau(x) {Element(kb, el)} par tour");
        if (s.SpamtonsPerTurn > 0) gives.Add($"{Num(s.SpamtonsPerTurn)} Spamtons par tour");
        if (s.GivesCrit > 0) gives.Add($"+{Num(s.GivesCrit)} % de critique aux alliées");
        if (s.GivesCritRatio > 0) gives.Add($"+{Num(s.GivesCritRatio)} de puissance critique");
        if (s.GivesBaseDamage > 0) gives.Add($"+{Num(s.GivesBaseDamage)} dégâts de base par tour");
        if (s.GivesHpMax > 0) gives.Add($"+{Num(s.GivesHpMax)} PV max par tour");
        if (s.GivesResistance > 0) gives.Add($"+{Num(s.GivesResistance)} de résistance");
        if (s.GivesAccuracy > 0) gives.Add($"−{Num(s.GivesAccuracy)} % de ratés aux alliées");
        if (s.Taunts) gives.Add("provocation (attire les coups)");
        if (s.Shields) gives.Add("bouclier");
        if (gives.Count > 0) sb.AppendLine("Donne : " + string.Join(" ; ", gives) + ".");
        var hurts = new List<string>();
        if (s.EnemyMiss > 0) hurts.Add($"+{Num(s.EnemyMiss)} % de ratés");
        if (s.EnemyCooldown > 0) hurts.Add($"+{Num(s.EnemyCooldown)} tour(s) de recharge par tour");
        if (s.EnemyResistanceDown > 0) hurts.Add($"−{Num(s.EnemyResistanceDown)} de résistance");
        if (s.EnemyLevelsDrain > 0) hurts.Add($"−{Num(s.EnemyLevelsDrain)} niveau(x) d'élément par tour");
        if (hurts.Count > 0) sb.AppendLine("Gêne l'adversaire : " + string.Join(" ; ", hurts) + ".");
        var onHit = s.OnHit.Select(t => ToxName(kb, t)).ToList();
        if (onHit.Count > 0) sb.AppendLine("Ses capacités posent : " + string.Join(", ", onHit) + ".");
        if (s.Innate.Count > 0) sb.AppendLine("Tox de départ : " + string.Join(", ", s.Innate.Select(t => ToxName(kb, t))) + ".");

        // Tox conseillés / inutiles pour cette carte seule (dans un deck, l'équipe compte aussi).
        var shop = kb.AllTox.Where(t => t.ShopPool is not null && t.Cost > 0).GroupBy(t => (t.StatusType, t.Element)).Select(g => g.OrderBy(t => t.Cost).First()).ToList();
        var fits = shop.Select(t => (Tox: t, Fit: ToxProfiles.Fit([s], s, t, x => kb.CardName(kb.Card(x.CardId)), e => Element(kb, e)))).ToList();
        var good = fits.Where(f => f.Fit.Useful == true).OrderByDescending(f => f.Fit.Score).Take(6).Select(f => ToxLabel(kb, f.Tox));
        var useless = fits.Where(f => f.Fit.Useful == false).Select(f => ToxLabel(kb, f.Tox) + (f.Fit.Harmful ? " (nuisible)" : "")).Distinct();
        sb.AppendLine("Tox qui lui servent le plus (seule) : " + string.Join(", ", good) + ".");
        sb.AppendLine("Tox sans effet pour elle (seule) : " + string.Join(", ", useless) + ".");
        return sb.ToString().TrimEnd();
    }

    private static string ToxName(SimKnowledge kb, string type) =>
        kb.AllTox.FirstOrDefault(t => t.StatusType == type) is { } t ? ToxProfiles.Name(kb, t) : type;

    private static string ToxLabel(SimKnowledge kb, ToxDef t) =>
        ToxProfiles.Name(kb, t) + (t.StatusType == "CoeurElement" && t.Element is { } e && !ToxProfiles.Name(kb, t).Contains(Element(kb, e), StringComparison.OrdinalIgnoreCase) ? $" ({Element(kb, e)})" : "");

    /// <summary>
    /// Tox pour un deck : pour chaque Tox vendu en boutique (le moins cher de chaque sorte), la carte qui en profite le plus et
    /// pourquoi ; puis les Tox sans effet possible pour ce deck.
    /// </summary>
    public static string Deck(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        var team = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        string N(CardSheet x) => kb.CardName(kb.Card(x.CardId));
        var sb = new StringBuilder();
        var roles = CardRoles.For(kb);
        sb.AppendLine("Deck : " + string.Join(" · ", team.Select(x => $"{N(x)} ({string.Join(", ", roles.Of(x).Select(CardRoles.Label))})")));
        var shop = kb.AllTox.Where(t => t.ShopPool is not null && t.Cost > 0).GroupBy(t => (t.StatusType, t.Element)).Select(g => g.OrderBy(t => t.Cost).First());
        var rows = shop.Select(t =>
        {
            var best = team.Select(h => (Holder: h, Fit: ToxProfiles.Fit(team, h, t, N, e => Element(kb, e)))).OrderByDescending(x => x.Fit.Score).First();
            return (Tox: t, best.Holder, best.Fit);
        }).ToList();
        sb.AppendLine();
        sb.AppendLine("Tox qui conviennent à ce deck, du mieux adapté au moins adapté (sur la carte qui en profite le plus) :");
        sb.AppendLine("(La note dit si le Tox convient à la carte et au deck, pas encore ce qu'il rapporte en partie.)");
        foreach (var r in rows.Where(r => r.Fit.Useful != false).OrderByDescending(r => r.Fit.Score))
            sb.AppendLine($"• {ToxLabel(kb, r.Tox)} → {N(r.Holder)} ({r.Fit.Score:0.00}) : {r.Fit.Reason}");
        sb.AppendLine();
        sb.AppendLine("Tox sans effet possible pour ce deck :");
        foreach (var r in rows.Where(r => r.Fit.Useful == false).OrderBy(r => ToxProfiles.Name(kb, r.Tox)))
            sb.AppendLine($"• {ToxLabel(kb, r.Tox)}{(r.Fit.Harmful ? " (nuisible)" : "")} : {r.Fit.Reason}");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Tableau des sortes de Tox vendues ou portées : famille, effet, ce dont elles ont besoin.</summary>
    public static string ToxTable(SimKnowledge kb)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| Tox | Famille | Ce qu'il fait | Il sert si… |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var g in kb.AllTox.GroupBy(t => t.StatusType).OrderBy(g => ToxProfiles.Info(g.Key).Family).ThenBy(g => g.Key))
        {
            var info = ToxProfiles.Info(g.Key);
            var values = string.Join(" / ", g.Select(t => t.Value).Distinct().Order().Select(v => v.ToString("0.##")));
            sb.AppendLine($"| {ToxProfiles.Name(kb, g.First())} | {ToxProfiles.FamilyLabel(info.Family)} | {info.What.Replace("{v}", values)} | {info.Needs} |");
        }
        return sb.ToString();
    }
}
