using System.Text;

namespace SpamDrafter.Core.Text;

/// <summary>
/// Recherche avancée, la même dans tout SpamDrafter. Syntaxe :
/// <list type="bullet">
/// <item><c>mot1 mot2</c> : les deux mots doivent y être ;</item>
/// <item><c>"deux mots"</c> : l'expression exacte ;</item>
/// <item><c>-mot</c> ou <c>-"expression"</c> : ne doit PAS y être ;</item>
/// <item><c>a | b</c> (ou <c>a OU b</c>) : l'un ou l'autre ;</item>
/// <item><c>champ:valeur</c> (ou <c>champ&gt;=valeur</c>…) : cherche seulement dans ce champ, quand l'écran le connaît.</item>
/// </list>
/// Sans guillemets ni opérateur, c'est la recherche d'avant (tous les mots, sans accents ni majuscules).
/// </summary>
public sealed class SearchQuery
{
    /// <summary>Un critère : texte libre, ou champ + opérateur + valeur ; peut être exclu.</summary>
    public sealed record Term(string? Field, string Op, string Value, bool Negated, bool Phrase);

    public IReadOnlyList<IReadOnlyList<Term>> Groups { get; }
    public bool IsEmpty => Groups.Count == 0;

    private SearchQuery(IReadOnlyList<IReadOnlyList<Term>> groups) { Groups = groups; }

    private static readonly string[] Ops = [">=", "<=", ">", "<", "=", ":"];

    public static SearchQuery Parse(string? text)
    {
        var groups = new List<IReadOnlyList<Term>>();
        var current = new List<Term>();
        void EndGroup() { if (current.Count > 0) groups.Add(current); current = new List<Term>(); }
        if (!string.IsNullOrWhiteSpace(text))
        {
            var i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                var negated = false;
                if (text[i] == '-' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1])) { negated = true; i++; }
                string? field = null; var op = "";
                string raw;
                var phrase = false;
                if (text[i] == '"') { (raw, i) = ReadQuoted(text, i); phrase = true; }
                else
                {
                    var start = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '"') i++;
                    raw = text[start..i];
                    // champ:valeur, champ>=valeur, champ:"deux mots"
                    var cut = FieldCut(raw);
                    if (cut is { } c)
                    {
                        field = TextSearch.Normalize(raw[..c.Index]); op = c.Op;
                        var rest = raw[(c.Index + c.Op.Length)..];
                        if (rest.Length == 0 && i < text.Length && text[i] == '"') { (rest, i) = ReadQuoted(text, i); phrase = true; }
                        raw = rest;
                    }
                    else if (raw is "|" or "OU" or "OR") { EndGroup(); continue; }
                }
                if (raw.Length > 0 && TextSearch.Normalize(raw).Length + (field?.Length ?? 0) > 0) current.Add(new Term(field, op, raw, negated, phrase));
            }
            EndGroup();
        }
        return new SearchQuery(groups);
    }

    private static (string Text, int Next) ReadQuoted(string text, int at)
    {
        var end = text.IndexOf('"', at + 1);
        return end < 0 ? (text[(at + 1)..], text.Length) : (text[(at + 1)..end], end + 1);
    }

    private static (int Index, string Op)? FieldCut(string raw)
    {
        // Le nom du champ ne contient que des lettres (au moins 2) : « 3:30 » ou « -- » ne sont pas des champs.
        var n = 0;
        while (n < raw.Length && char.IsLetter(raw[n])) n++;
        if (n < 2 || n >= raw.Length) return null;
        foreach (var op in Ops) if (string.CompareOrdinal(raw, n, op, 0, op.Length) == 0) return (n, op);
        return null;
    }

    /// <summary>
    /// Vrai si le texte (déjà normalisé) répond à la recherche. <paramref name="field"/> répond pour un critère à champ :
    /// vrai / faux, ou null si le champ est inconnu (le critère est alors cherché comme du texte libre).
    /// </summary>
    public bool Matches(string normalizedHaystack, Func<string, string, string, bool?>? field = null)
    {
        if (IsEmpty) return true;
        foreach (var group in Groups)
            if (group.All(t => TermOk(t, normalizedHaystack, field))) return true;
        return false;
    }

    private static bool TermOk(Term t, string haystack, Func<string, string, string, bool?>? field)
    {
        bool found;
        if (t.Field is not null && field?.Invoke(t.Field, t.Op, t.Value) is { } known) found = known;
        else
        {
            var text = t.Field is null ? t.Value : t.Field + " " + t.Value;
            found = Free(TextSearch.Normalize(text), haystack, t.Phrase);
        }
        return found != t.Negated;
    }

    private static bool Free(string needle, string haystack, bool phrase)
    {
        if (needle.Length == 0) return true;
        if (phrase) return haystack.Contains(needle, StringComparison.Ordinal);
        foreach (var w in needle.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!haystack.Contains(w, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>Compare un nombre trouvé à la valeur demandée selon l'opérateur (« &gt; », « &lt;= », « = », « : »).</summary>
    public static bool? Compare(double actual, string op, string value)
    {
        if (!double.TryParse(value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
        return op switch { ">" => actual > v, ">=" => actual >= v, "<" => actual < v, "<=" => actual <= v, _ => Math.Abs(actual - v) < 1e-9 };
    }

    /// <summary>Texte du bouton d'aide : la syntaxe, avec des exemples. <paramref name="fields"/> : les champs de cet écran (peut être vide).</summary>
    public static string Help(string fields)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Recherche avancée");
        sb.AppendLine("• mot1 mot2 : les deux mots doivent y être (accents et majuscules ignorés).");
        sb.AppendLine("• \"deux mots\" : l'expression exacte.");
        sb.AppendLine("• -mot : ne doit pas y être.  Exemple : feu -eau");
        sb.AppendLine("• a | b : l'un ou l'autre.  Exemple : drake | dragon");
        if (fields.Length > 0)
        {
            sb.AppendLine("• champ:valeur : cherche dans un seul champ.");
            sb.AppendLine("• champ>=nombre, champ<nombre… : pour les nombres.");
            sb.AppendLine();
            sb.Append(fields);
        }
        return sb.ToString().TrimEnd();
    }
}
