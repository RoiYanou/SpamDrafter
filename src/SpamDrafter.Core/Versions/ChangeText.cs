using SpamDrafter.Core.Decks;
using SpamDrafter.Core.Knowledge;

namespace SpamDrafter.Core.Versions;

/// <summary>Sens d'un changement pour le joueur : buff (mieux), nerf (moins bien) ou mixte (les deux, ou impossible à dire).</summary>
public enum ChangeTone { Mixed, Buff, Nerf }

/// <summary>Ce qu'une mise à jour de SPAM change pour un deck : une ligne par différence, et si le deck n'est plus valide.</summary>
public sealed record DeckImpact(IReadOnlyList<string> Lines, bool Broken)
{
    /// <summary>Pour chaque ligne de <see cref="Lines"/> : amélioration, affaiblissement ou changement mixte (liste vide : tout est « mixte »).</summary>
    public IReadOnlyList<ChangeTone> Tones { get; init; } = Array.Empty<ChangeTone>();
    public ChangeTone ToneOf(int line) => line < Tones.Count ? Tones[line] : ChangeTone.Mixed;
    public bool IsImpacted => Lines.Count > 0;
    public static DeckImpact None { get; } = new(Array.Empty<string>(), false);
}

/// <summary>
/// Met les différences entre deux versions en phrases (phase 12, lot E) : la comparaison est faite par le Studio sur des données
/// brutes ; ici on les écrit dans la langue de l'application, à partir de la base de connaissances actuelle.
/// </summary>
public static class ChangeText
{
    /// <summary>Une différence de carte, en une ligne.</summary>
    public static string Describe(FieldChange f, ChangeSet cs, KnowledgeBase kb)
    {
        string El(string? id) => string.IsNullOrEmpty(id) ? "—" : kb.ElementName(id);
        string Plain(string? s) => string.IsNullOrEmpty(s) ? "—" : s;
        string AbilityName(string id) => cs.Ability(id)?.Name ?? kb.Text("Card.Ability." + id);
        string TalentName(string id) => cs.Talent(id)?.Name ?? kb.TalentName(id);
        switch (f.Field)
        {
            case "hp": return $"PV : {Plain(f.Before)} → {Plain(f.After)}";
            case "goldIncome": return $"Revenu : {Plain(f.Before)} → {Plain(f.After)}";
            case "element": return $"Élément : {El(f.Before)} → {El(f.After)}";
            case "rarity": return $"Rareté : {Rarity(f.Before, kb)} → {Rarity(f.After, kb)}";
            case "abilities":
            {
                var b = Split(f.Before); var a = Split(f.After);
                var added = a.Except(b).Select(AbilityName).ToList();
                var removed = b.Except(a).Select(AbilityName).ToList();
                var parts = new List<string>();
                if (added.Count > 0) parts.Add("ajoutée(s) : " + string.Join(", ", added));
                if (removed.Count > 0) parts.Add("retirée(s) : " + string.Join(", ", removed));
                return parts.Count > 0 ? "Capacités " + string.Join(" ; ", parts) : "Ordre des capacités modifié";
            }
            case "talents":
            {
                var b = Split(f.Before); var a = Split(f.After);
                var parts = new List<string>();
                for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
                {
                    var x = i < b.Count ? b[i] : null; var y = i < a.Count ? a[i] : null;
                    if (x == y) continue;
                    parts.Add($"Talent {i + 1} : {(x is null ? "—" : TalentName(x))} → {(y is null ? "—" : TalentName(y))}");
                }
                return string.Join(" ; ", parts);
            }
            case "passives":
            {
                static (string Name, string Rarity) Tox(string s) { var i = s.LastIndexOf('~'); return i < 0 ? (s, "") : (s[..i], s[(i + 1)..]); }
                string Show((string Name, string Rarity) t) => t.Rarity.Length == 0 ? t.Name : $"{t.Name} ({Rarity(t.Rarity, kb)})";
                var b = Split(f.Before).Select(Tox).ToList(); var a = Split(f.After).Select(Tox).ToList();
                var removed = b.Except(a).ToList(); var added = a.Except(b).ToList();
                // Même Tox dont seule la rareté a changé : « Poison : Commun → Rare ».
                var parts = new List<string>();
                foreach (var r in removed.ToList())
                {
                    var i = added.FindIndex(x => x.Name == r.Name);
                    if (i < 0) continue;
                    var same = added[i];
                    parts.Add($"Tox « {r.Name} » : {(r.Rarity.Length == 0 ? "—" : Rarity(r.Rarity, kb))} → {(same.Rarity.Length == 0 ? "—" : Rarity(same.Rarity, kb))}");
                    removed.Remove(r); added.RemoveAt(i);
                }
                if (added.Count > 0) parts.Add("Tox ajouté(s) : " + string.Join(", ", added.Select(Show)));
                if (removed.Count > 0) parts.Add("Tox retiré(s) : " + string.Join(", ", removed.Select(Show)));
                return parts.Count > 0 ? string.Join(" ; ", parts) : "Tox modifié(s)";
            }
            case "ability.changed":
            {
                var id = f.Before ?? "";
                var entry = cs.Ability(id);
                return $"Capacité « {AbilityName(id)} » modifiée" + Detail(entry);
            }
            default:
                if (f.Field.StartsWith("resistance.", StringComparison.Ordinal))
                    return $"Résistance {El(f.Field["resistance.".Length..])} : {Plain(f.Before)} % → {Plain(f.After)} %";
                return $"{f.Field} : {Plain(f.Before)} → {Plain(f.After)}";
        }
    }

    private static string Rarity(string? id, KnowledgeBase kb) => string.IsNullOrEmpty(id) ? "—" : kb.RarityName(id);

    private static List<string> Split(string? s) => string.IsNullOrEmpty(s) ? new() : s.Split('|').ToList();

    private static string OneLine(string? s) => (s ?? "—").Replace("\r", "").Replace("\n", " / ");

    /// <summary>« : avant → après », ou « (réglages internes, description inchangée) ».</summary>
    private static string Detail(EntryChange? e) => e switch
    {
        null => "",
        { InternalOnly: true } => " (réglages internes ; la description n'a pas changé)",
        _ => $" : {OneLine(e.DescriptionBefore)} → {OneLine(e.DescriptionAfter)}",
    };

    // ---------------------------------------------------------------- Sens d'un changement (🟡 estimation sur les chiffres)

    private static readonly System.Text.RegularExpressions.Regex Numbers = new(@"-?\d+(?:[.,]\d+)?", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// 🟡 Compare deux descriptions chiffrées nombre à nombre : tout monte (ou baisse pour un coût ou une recharge) = buff ; l'inverse = nerf ;
    /// sinon (textes différents, nombres en nombre différent, sens contraires) = mixte.
    /// </summary>
    public static ChangeTone ToneOfText(string? before, string? after)
    {
        if (before is null || after is null || before == after) return ChangeTone.Mixed;
        var b = Numbers.Matches(before); var a = Numbers.Matches(after);
        if (b.Count == 0 || b.Count != a.Count) return ChangeTone.Mixed;
        var good = 0; var bad = 0;
        for (var i = 0; i < b.Count; i++)
        {
            if (!double.TryParse(b[i].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(a[i].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) || x == y) continue;
            var lower = before[..b[i].Index];
            var tail = lower.Length > 14 ? lower[^14..] : lower;
            var cost = tail.Contains("Coût", StringComparison.OrdinalIgnoreCase) || tail.Contains("Recharge", StringComparison.OrdinalIgnoreCase)
                       || tail.Contains("Délai", StringComparison.OrdinalIgnoreCase) || tail.Contains("Attente", StringComparison.OrdinalIgnoreCase);
            if ((y > x) != cost) good++; else bad++;
        }
        return good > 0 && bad == 0 ? ChangeTone.Buff : bad > 0 && good == 0 ? ChangeTone.Nerf : ChangeTone.Mixed;
    }

    private static ChangeTone Up(string? before, string? after) =>
        double.TryParse(before, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
        && double.TryParse(after, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) && x != y
            ? (y > x ? ChangeTone.Buff : ChangeTone.Nerf) : ChangeTone.Mixed;

    /// <summary>Sens d'une différence de carte (PV, revenu, résistance : plus = mieux ; capacités ajoutées = mieux, retirées = moins bien).</summary>
    public static ChangeTone ToneOf(FieldChange f, ChangeSet cs)
    {
        switch (f.Field)
        {
            case "hp" or "goldIncome": return Up(f.Before, f.After);
            case "abilities":
            {
                var b = Split(f.Before); var a = Split(f.After);
                var added = a.Except(b).Any(); var removed = b.Except(a).Any();
                return added && !removed ? ChangeTone.Buff : removed && !added ? ChangeTone.Nerf : ChangeTone.Mixed;
            }
            case "passives":
            {
                // Rareté d'un Tox qui monte = amélioration, qui baisse = affaiblissement (demande de l'utilisateur, 06/12/2026) ; ajout / retrait : idem.
                static (string Name, int Rank) Tox(string s)
                {
                    var i = s.LastIndexOf('~'); var rarity = i < 0 ? "" : s[(i + 1)..];
                    var rank = rarity switch { "rarity-common" => 0, "rarity-rare" => 1, "rarity-epic" => 2, "rarity-legendary" => 3, "rarity-divine" => 4, _ => -1 };
                    return (i < 0 ? s : s[..i], rank);
                }
                var b = Split(f.Before).Select(Tox).ToList(); var a = Split(f.After).Select(Tox).ToList();
                var up = 0; var down = 0;
                foreach (var x in b.ToList())
                {
                    var i = a.FindIndex(y => y.Name == x.Name);
                    if (i < 0) { down++; continue; }
                    if (a[i].Rank > x.Rank) up++; else if (a[i].Rank < x.Rank) down++;
                    a.RemoveAt(i);
                }
                up += a.Count;   // Tox ajoutés
                return up > 0 && down == 0 ? ChangeTone.Buff : down > 0 && up == 0 ? ChangeTone.Nerf : ChangeTone.Mixed;
            }
            case "ability.changed": return cs.Ability(f.Before ?? "") is { InternalOnly: false } e ? ToneOfText(e.DescriptionBefore, e.DescriptionAfter) : ChangeTone.Mixed;
            default:
                return f.Field.StartsWith("resistance.", StringComparison.Ordinal) ? Up(f.Before, f.After) : ChangeTone.Mixed;
        }
    }

    /// <summary>
    /// Impact de la version actuelle sur un deck créé avec une version plus ancienne (celle de <see cref="Deck.GameVersion"/>).
    /// Aucun impact si le deck est de la version actuelle, ou si les différences ne sont pas disponibles pour sa version.
    /// </summary>
    public static DeckImpact ImpactOf(Deck deck, KnowledgeBase kb) =>
        kb.ChangesFrom(deck.GameVersion) is { } cs ? Impact(cs, deck, kb) : DeckImpact.None;

    /// <summary>Ce que la mise à jour change pour ce deck (cartes et talents choisis). Vide : le deck n'est pas touché.</summary>
    public static DeckImpact Impact(ChangeSet cs, Deck deck, KnowledgeBase kb)
    {
        var lines = new List<string>();
        var tones = new List<ChangeTone>();
        var broken = false;
        foreach (var slot in deck.Slots)
        {
            var card = cs.Card(slot.CardId);
            var name = card?.Name ?? (kb.FindCard(slot.CardId) is { } c ? kb.CardName(c) : slot.CardId);
            if (card is { Kind: ChangeKind.Removed })
            {
                lines.Add($"{name} : carte supprimée du jeu."); tones.Add(ChangeTone.Nerf);
                broken = true;
            }
            else if (card is { Kind: ChangeKind.Changed })
                foreach (var f in card.Fields) { lines.Add($"{name} — {Describe(f, cs, kb)}"); tones.Add(ToneOf(f, cs)); }
            if (slot.TalentId is { } talentId && cs.Talent(talentId) is { } t)
            {
                if (t.Kind == ChangeKind.Removed) { lines.Add($"{name} — talent « {t.Name} » supprimé du jeu."); tones.Add(ChangeTone.Nerf); broken = true; }
                else if (t.Kind == ChangeKind.Changed) { lines.Add($"{name} — talent « {t.Name} » modifié" + Detail(t)); tones.Add(t.InternalOnly ? ChangeTone.Mixed : ToneOfText(t.DescriptionBefore, t.DescriptionAfter)); }
            }
        }
        return new DeckImpact(lines, broken) { Tones = tones };
    }

    /// <summary>Toutes les nouveautés d'une version, une ligne par élément (« Quoi de neuf »).</summary>
    public static IReadOnlyList<string> Summary(ChangeSet cs, KnowledgeBase kb)
    {
        var lines = new List<string>();
        void List(string title, IEnumerable<string> names)
        {
            var l = names.ToList();
            if (l.Count > 0) lines.Add($"{title} ({l.Count}) : {string.Join(", ", l)}");
        }
        List("Cartes ajoutées", cs.Cards.Where(c => c.Kind == ChangeKind.Added).Select(c => c.Name));
        List("Cartes retirées", cs.Cards.Where(c => c.Kind == ChangeKind.Removed).Select(c => c.Name));
        foreach (var c in cs.Cards.Where(c => c.Kind == ChangeKind.Changed))
            foreach (var f in c.Fields) lines.Add($"{c.Name} — {Describe(f, cs, kb)}");
        List("Talents ajoutés", cs.Talents.Where(t => t.Kind == ChangeKind.Added).Select(t => t.Name));
        List("Talents retirés", cs.Talents.Where(t => t.Kind == ChangeKind.Removed).Select(t => t.Name));
        foreach (var t in cs.Talents.Where(t => t.Kind == ChangeKind.Changed)) lines.Add($"Talent « {t.Name} » modifié" + Detail(t));
        return lines;
    }
}
