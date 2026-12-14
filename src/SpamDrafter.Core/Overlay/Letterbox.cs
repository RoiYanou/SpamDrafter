namespace SpamDrafter.Core.Overlay;

/// <summary>
/// La zone où le jeu dessine vraiment dans sa fenêtre. Selon la résolution choisie, il peut laisser des bandes noires autour de l'image
/// (en haut et en bas, ou sur les côtés, ou tout autour) ; toutes les mesures du cadre se font dans la zone dessinée, jamais dans les bandes.
/// 🔒 Vérifié sur deux captures : 1919 × 1000 sans bande, et 1919 × 1079 avec une zone dessinée de 1727 × 973 au centre ; dans les deux,
/// l'image de l'adversaire est au même endroit en fractions de la hauteur dessinée.
/// </summary>
public static class Letterbox
{
    /// <summary>Un pixel dont aucune couleur ne dépasse cette valeur fait partie d'une bande noire.</summary>
    public const int Black = 10;

    /// <summary>Premier et dernier pixel non noirs d'une ligne (octets bleu, vert, rouge, alpha ; un pixel tous les <paramref name="stride"/>).</summary>
    public static (int First, int Last)? Span(ReadOnlySpan<byte> bgra, int count, int stride = 1)
    {
        int first = -1, last = -1;
        for (var p = 0; p < count; p++)
        {
            var i = p * stride * 4;
            if (bgra[i] <= Black && bgra[i + 1] <= Black && bgra[i + 2] <= Black) continue;
            if (first < 0) first = p;
            last = p;
        }
        return first < 0 ? null : (first, last);
    }

    /// <summary>
    /// La zone dessinée, à partir de plusieurs lignes et colonnes lues au milieu de la fenêtre (médiane : une ligne où quelque chose
    /// d'autre est posé ne compte pas). Null si on ne peut pas conclure (écran noir, bandes non centrées) : garder la mesure précédente.
    /// </summary>
    public static ScreenRect? Content(ScreenRect client, IReadOnlyList<(int First, int Last)?> rows, IReadOnlyList<(int First, int Last)?> cols)
    {
        var r = rows.Where(s => s is not null).Select(s => s!.Value).ToList();
        var c = cols.Where(s => s is not null).Select(s => s!.Value).ToList();
        if (r.Count * 2 <= rows.Count || c.Count * 2 <= cols.Count) return null;
        int left = Median(r.Select(s => s.First)), right = Median(r.Select(s => s.Last));
        int top = Median(c.Select(s => s.First)), bottom = Median(c.Select(s => s.Last));
        // Le jeu centre toujours son image : des bandes inégales veulent dire qu'une partie sombre de l'image a trompé la mesure.
        if (Math.Abs(left - (client.Width - 1 - right)) > 4 || Math.Abs(top - (client.Height - 1 - bottom)) > 4) return null;
        if (right - left < client.Width / 3 || bottom - top < client.Height / 3) return null;
        return new ScreenRect(client.X + left, client.Y + top, right - left + 1, bottom - top + 1);
    }

    private static int Median(IEnumerable<int> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v[v.Count / 2];
    }
}
