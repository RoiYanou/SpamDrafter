using System.Globalization;
using System.Text;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;

namespace SpamDrafter.Engines.Analysis;

/// <summary>
/// Fiche joueur (phase 8, lot E, D-050) : l'essentiel du rapport de l'Analyseur pour un joueur qui veut jouer le deck,
/// en une quinzaine de lignes. Règles : un conseil n'apparaît que si la mesure est nette (la marge d'erreur n'atteint
/// pas 0) ; chaque conseil garde son chiffre ; rien n'est inventé. Le détail reste dans <see cref="ReportWriter"/>.
/// </summary>
public static class SheetWriter
{
    /// <summary>Version du contenu des fiches : à augmenter quand une fiche calculée aujourd'hui diffère d'avant (texte ou calcul).
    /// Une fiche gardée en mémoire avec une version plus ancienne est affichée avec une proposition de mise à jour.</summary>
    public const int Version = 1;

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static string ToText(SimKnowledge kb, AnalysisReport r)
    {
        var sb = new StringBuilder();
        string Card(int i) => ReportWriter.CardName(kb, r.Deck[i].CardId);
        string Pct(double v) => (100 * v).ToString("0", Fr) + " %";
        string Pts(double v) => (v >= 0 ? "+" : "−") + Math.Abs(100 * v).ToString("0", Fr) + " pts";

        // Verdict
        sb.AppendLine("VERDICT");
        if (r.UsesMeta)
        {
            // Note sur 100 (D-072) : le pourcentage de duels simulés gagnés contre la méta ; 50 = au niveau de la méta.
            var m = r.ForNote;
            var note = DeckNote.From(m.Value, m.Margin95);
            sb.AppendLine($"Note : {note.Text} — {note.Label}" + (note.NeedsConfirmation ? " (à confirmer : peu de duels)" : ""));
            sb.AppendLine($"Le deck gagne {Pct(m.Value)} de ses duels simulés contre les {r.Matchups.Count} {r.Settings.MetaPlural} " +
                          $"(la note va de 0 à 100 : 100 = au niveau d'un deck de la méta) " +
                          $"et se classe devant {Pct(r.Percentile)} d'entre eux.");
        }
        else
        {
            // Données sans méta (développement) : la note existe aussi, contre des decks tirés au hasard.
            var m = r.ForNote;
            var note = DeckNote.From(m.Value, m.Margin95);
            sb.AppendLine($"Note : {note.Text} — {note.Label}" + (note.NeedsConfirmation ? " (à confirmer : peu de duels)" : ""));
            sb.AppendLine($"{Level(r.Percentile)} : meilleur que {Pct(r.Percentile)} des decks tirés au hasard " +
                          $"(il gagne {Pct(m.Value)} de ses duels contre eux).");
        }
        sb.AppendLine();

        // Description (02/12/2026, demande de l'utilisateur) : comment le deck fonctionne, en quelques phrases.
        var description = Cooking.CookPriorities.Describe(kb, r.Deck);
        if (description.Count > 0)
        {
            sb.AppendLine("DESCRIPTION");
            foreach (var line in description)
                sb.AppendLine(line.StartsWith("À savoir : ", StringComparison.Ordinal)
                    ? "[orange]**À savoir :**[/] //" + Names(kb, r.Deck, line["À savoir : ".Length..]) + "//"
                    : Names(kb, r.Deck, line));
            sb.AppendLine();
        }

        // Liens entre les cartes (02/12/2026, demande de l'utilisateur ; remplace « pourquoi ça marche », « les cartes » et
        // « talents ») : ce dont chaque carte a besoin, ce qu'elle reçoit et de qui, ce qu'elle donne et à qui, ce qui ne sert à personne.
        sb.AppendLine("LIENS ENTRE LES CARTES");
        var links = Cooking.CookPriorities.Links(kb, r.Deck);
        foreach (var l in links)
        {
            // Mise en forme (02/12/2026) : nom en gras et en couleur, talent en italique, besoins en gris, reçoit en vert, donne en
            // cyan, ce qui ne sert à personne en rouge.
            var talent = r.Deck[l.Index].TalentId is { } tid ? $" //talent {Talent(kb, tid)}//" : "";
            sb.AppendLine($"• [jaune]**{l.Name}**[/]{talent}" + (l.Needs.Count > 0 ? " — [gris]" + string.Join(", ", l.Needs) + "[/]" : ""));
            if (l.Receives.Count == 0) sb.AppendLine("   [gris]//← ne reçoit l'aide d'aucune carte//[/]");
            foreach (var g in l.Receives)
                sb.AppendLine(g.From == g.To ? $"   [vert]← {g.Text}[/]" : $"   [vert]← reçoit de[/] **{links[g.From].Name}** : {g.Rich ?? g.Text}");
            foreach (var g in l.Gives) sb.AppendLine($"   [cyan]→ donne à[/] **{links[g.To].Name}** : {g.Rich ?? g.Text}");
            if (l.Unused.Count > 0) sb.AppendLine($"   [rouge]✗ ne sert à personne :[/] //{string.Join(", ", l.Unused)}//");
        }
        sb.AppendLine();

        // Tox conseillés (02/12/2026, remplace « Tox à acheter ») : selon les besoins du deck lus dans les fiches (à quoi sert
        // chaque Tox de la boutique sur chaque carte), le meilleur porteur pour chaque sorte de Tox.
        sb.AppendLine("TOX CONSEILLÉS");
        foreach (var line in ToxAdvice(kb, r.Deck)) sb.AppendLine("• " + line);
        sb.AppendLine();

        // Adversaires : avec la méta, rien n'est dit des decks qui la composent (ni leur nom, ni leurs cartes) ;
        // sans méta (données de développement), les cartes adverses dangereuses des decks tirés au hasard.
        if (!r.UsesMeta)
        {
            sb.AppendLine("À CRAINDRE");
            var dangers = r.Dangers.Where(d => d.Score.Value + d.Score.Margin95 < r.DangerOverall.Value).Take(3).ToList();
            if (dangers.Count == 0) sb.AppendLine("• Aucune carte adverse nettement plus dangereuse que les autres.");
            foreach (var d in dangers)
                sb.AppendLine($"• {ReportWriter.CardName(kb, d.CardId)} : le deck ne gagne que {Pct(d.Score.Value)} contre elle " +
                              $"({Pct(r.DangerOverall.Value)} en moyenne).");
            sb.AppendLine();
        }

        sb.AppendLine($"Duels de {r.AverageRounds.ToString("0", Fr)} rounds en moyenne. Mesures : {r.Duels.ToString("N0", Fr)} duels simulés" +
                      (r.Errors > 0 ? $", {r.Errors} erreur(s)" : "") + ".");
        return sb.ToString();
    }

    /// <summary>
    /// Au plus 3 constats chiffrés : l'élément le plus monté (🔒 +10 % de dégâts par niveau, §5.2), la part des critiques
    /// dans les dégâts d'une carte, et les aides entre cartes repérées dans leurs profils (🃏).
    /// </summary>
    internal static List<string> Why(SimKnowledge kb, AnalysisReport r)
    {
        var lines = new List<string>();
        string Card(int i) => ReportWriter.CardName(kb, r.Deck[i].CardId);
        // Élément : le plus haut niveau atteint en moyenne, et la carte qui en apporte le plus.
        if (r.PeakLevels.Where(kv => kv.Value >= 3).OrderByDescending(kv => kv.Value).FirstOrDefault() is { Key: not null } top)
        {
            var giver = r.Roles.OrderByDescending(x => x.Averages.ElementGiven).First();
            lines.Add($"Niveau {ReportWriter.ElementName(kb, top.Key).ToLowerInvariant()} : {top.Value.ToString("0.#", Fr)} en moyenne au plus haut, " +
                      $"soit +{(10 * top.Value).ToString("0", Fr)} % de dégâts dans cet élément" +
                      (giver.Averages.ElementGiven >= 1 ? $". {Card(giver.Index)} apporte le plus de niveaux : {giver.Averages.ElementGiven.ToString("0", Fr)} par duel, tous éléments confondus." : "."));
        }
        // Critiques : la carte dont les critiques comptent le plus dans ses dégâts.
        var crit = r.Roles.Where(x => x.Averages.DamageDone + x.Averages.HealingDone > 0)
            .Select(x => (x, Share: Math.Min(1, x.Averages.CritBonus / (x.Averages.DamageDone + x.Averages.HealingDone))))
            .OrderByDescending(t => t.Share).FirstOrDefault();
        if (crit.x is not null && crit.Share >= 0.15)
            lines.Add($"Critiques : environ {(100 * crit.Share).ToString("0", Fr)} % des dégâts de {Card(crit.x.Index)} viennent de coups critiques " +
                      $"({crit.x.Averages.CritHits.ToString("0.#", Fr)} par duel).");
        // Aides entre cartes (profils).
        var profiles = CardProfiles.For(kb);
        var best = (from i in Enumerable.Range(0, r.Deck.Count) from j in Enumerable.Range(0, r.Deck.Count) where i != j
                    let h = profiles.Helps(r.Deck[i].CardId, r.Deck[j].CardId, r.Deck[i].TalentId)
                    where h >= 0.3 orderby h descending, i, j select ((int I, int J)?)(i, j)).FirstOrDefault();
        if (best is { } b)
        {
            var helper = profiles.Card(r.Deck[b.I].CardId);
            var talent = profiles.Talent(r.Deck[b.I].TalentId);
            var user = profiles.Card(r.Deck[b.J].CardId);
            bool Exact(string e) => helper.Generates.ContainsKey(e) || talent?.Generates.ContainsKey(e) == true;
            var any = helper.Generates.ContainsKey("*") || talent?.Generates.ContainsKey("*") == true;
            var shared = user.Uses.Keys.Where(e => Exact(e) || any).OrderByDescending(e => Exact(e)).ThenByDescending(e => user.Uses[e]).FirstOrDefault();
            if (shared is not null)
                lines.Add(Exact(shared)
                    ? $"{Card(b.I)} fait monter le niveau {ReportWriter.ElementName(kb, shared).ToLowerInvariant()}, que {Card(b.J)} utilise pour attaquer."
                    : $"{Card(b.I)} fait monter des niveaux d'élément (au hasard ou tous), dont l'élément {ReportWriter.ElementName(kb, shared)} que {Card(b.J)} utilise pour attaquer.");
            else if (helper.GivesCrit + (talent?.GivesCrit ?? 0) > 0 || helper.GivesCritRatio + (talent?.GivesCritRatio ?? 0) > 0)
                lines.Add($"{Card(b.I)} donne du critique à {Card(b.J)}, dont les critiques sont ×{user.CritRatio.ToString("0.#", Fr)}.");
        }
        return lines;
    }

    /// <summary>
    /// Au plus 3 Tox conseillés selon les besoins du deck : pour chaque Tox vendu en boutique et chaque carte, son utilité lue
    /// dans les fiches (<see cref="ToxProfiles.Fit"/>) ; le meilleur porteur de chaque sorte de Tox, sans Tox nuisible.
    /// </summary>
    public static List<string> ToxAdvice(SimKnowledge kb, IReadOnlyList<Simulator.Engine.DuelSlot> deck)
    {
        var team = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        string Name(CardSheet s) => ReportWriter.CardName(kb, s.CardId);
        string El(string e) => ReportWriter.ElementName(kb, e).ToLowerInvariant();
        var best = kb.AllTox.Where(t => t.ShopPool is not null)
            .SelectMany(t => team.Select(h => (t, h, fit: ToxProfiles.Fit(team, h, t, Name, El))))
            .Where(x => x.fit.Useful == true && !x.fit.Harmful && x.fit.Score >= 0.4)
            .GroupBy(x => x.t.StatusType + "|" + x.t.Element)
            .Select(g => g.OrderByDescending(x => x.fit.Score).ThenBy(x => x.t.Cost).First())
            .OrderByDescending(x => x.fit.Score).ThenBy(x => x.t.Cost)
            .ToList();
        var lines = new List<string>();
        var holders = new HashSet<string>();
        // Variété : d'abord un Tox par carte, puis les suivants.
        foreach (var x in best.Where(x => holders.Add(x.h.CardId)).Concat(best).Distinct().Take(3))
            lines.Add($"[cyan]**{ToxProfiles.Name(kb, x.t)}**[/] sur **{Name(x.h)}** : //{x.fit.Reason}//");
        if (lines.Count == 0) lines.Add("Aucun Tox ne répond nettement à un besoin du deck : achète selon la partie.");
        return lines;
    }

    /// <summary>Met en gras les noms des cartes du deck dans une phrase (les plus longs d'abord : « Keria l'ensorcelée » avant « Keria »).</summary>
    private static string Names(SimKnowledge kb, IReadOnlyList<Simulator.Engine.DuelSlot> deck, string text)
    {
        var names = deck.Select(d => ReportWriter.CardName(kb, d.CardId)).Distinct().OrderByDescending(n => n.Length)
            .Select(System.Text.RegularExpressions.Regex.Escape).ToList();
        if (names.Count == 0) return text;
        return System.Text.RegularExpressions.Regex.Replace(text, @"(?<![\p{L}*])(?:" + string.Join("|", names) + @")(?![\p{L}'’])", m => "**" + m.Value + "**");
    }

    /// <summary>Qualificatif selon le rang parmi des decks tirés au hasard (seuils de présentation, pas du jeu).</summary>
    public static string Level(double percentile) => percentile switch
    {
        >= 0.95 => "Deck très fort",
        >= 0.80 => "Deck fort",
        >= 0.50 => "Deck correct",
        >= 0.20 => "Deck faible",
        _ => "Deck très faible",
    };

    /// <summary>
    /// Marge d'erreur à 95 % de l'écart « score avec » − « score sans » (deux groupes de duels indépendants ;
    /// règle de Laplace pour ne pas avoir de marge nulle à 0 % ou 100 %).
    /// </summary>
    internal static double GapMargin(ToxInsight t)
    {
        static double Var(double score, int n) { var p = (score * n + 1) / (n + 2); return p * (1 - p) / Math.Max(n, 1); }
        return 1.96 * Math.Sqrt(Var(t.ScoreWith, t.GamesWith) + Var(t.ScoreWithout, t.GamesWithout));
    }

    private static string Talent(SimKnowledge kb, string? id) => id is null ? "« sans talent »" : $"« {kb.AbilityName(id)} »";
}
