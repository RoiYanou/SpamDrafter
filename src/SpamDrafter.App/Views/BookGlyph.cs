using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// L'icône de la Bibliothèque : un livre dessiné sur une grille 24 × 24, dans un état donné par un seul nombre, <see cref="Open"/> (0 fermé, 1 ouvert).
/// Tout le livre est fait d'une seule « moitié » (couverture bleue, page claire, lignes de texte) placée par la même fonction <see cref="Pt"/> :
/// la moitié droite est posée à plat (angle 0), la couverture pivote autour du dos (angle 0 → 180°). À 180°, une moitié est
/// exactement le reflet de la moitié droite : les deux pages du livre ouvert sont donc symétriques par construction (mêmes bords, mêmes lignes).
/// Ouverture : la couverture tourne ; pendant ce temps le livre se recentre sur son dos, s'élargit et ses pages se creusent au milieu.
/// La fermeture rejoue le même mouvement à l'envers.
/// </summary>
public sealed class BookGlyph : Control
{
    public static readonly StyledProperty<double> OpenProperty = AvaloniaProperty.Register<BookGlyph, double>(nameof(Open));
    static BookGlyph() => AffectsRender<BookGlyph>(OpenProperty);

    public double Open { get => GetValue(OpenProperty); set => SetValue(OpenProperty, value); }

    private static readonly IBrush CoverFill = new SolidColorBrush(Color.Parse("#4DA3FF"));
    private static readonly IBrush PageFill = new SolidColorBrush(Color.Parse("#F3F8FF"));
        private static readonly IPen CoverPen = new Pen(new SolidColorBrush(Color.Parse("#2F6FD6")), 1.4, lineJoin: PenLineJoin.Round);
    private static readonly IPen LinePen = new Pen(new SolidColorBrush(Color.Parse("#9DB9E0")), 1.1, lineCap: PenLineCap.Round);
    private static readonly IPen MarkPen = new Pen(new SolidColorBrush(Color.Parse("#E3F0FF")), 1.6, lineCap: PenLineCap.Round);
    private static readonly IBrush EdgeFill = new SolidColorBrush(Color.Parse("#D3E3F8"));
    private static readonly IPen SheetPen = new Pen(new SolidColorBrush(Color.Parse("#A9C3E6")), 0.4);
    private static readonly IBrush BandFill = new SolidColorBrush(Color.Parse("#2F6FD6"));

    // Lignes de texte d'une page, en coordonnées de page (u : du dos vers le bord, v : du haut vers le bas).
    private static readonly (double U0, double U1, double V)[] TextLines = [(0.2, 0.8, 0.24), (0.2, 0.8, 0.4), (0.2, 0.6, 0.56)];
    private const int Samples = 10;   // points par bord courbe

    // Forme du livre pour l'image en cours (recalculée dans Render).
    private double _s, _w, _t0, _t1, _b0, _b1;

    private static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>
    /// Un point d'une moitié de livre tournée de <paramref name="angle"/> autour du dos. u : 0 au dos, 1 au bord ; v : 0 en haut, 1 en bas ;
    /// <paramref name="top"/> et <paramref name="bottom"/> décalent le haut et le bas (vers le bas si positif) : une page est plus petite que la couverture.
    /// Le bord libre d'une moitié levée descend un peu (vue légèrement de dessus) : décalage nul à plat, des deux côtés, donc sans effet sur la symétrie.
    /// </summary>
    private Point Pt(double u, double v, double angle, double top, double bottom)
    {
        var g = 2 * u - u * u;                                  // bords courbes : ils montent vite depuis le dos puis s'aplatissent
        var yTop = Lerp(_t0, _t1, g) + top;
        var yBottom = Lerp(_b0, _b1, g) + bottom;
        return new Point(_s + u * _w * Math.Cos(angle), Lerp(yTop, yBottom, v) + 0.8 * u * Math.Sin(angle));
    }

    /// <summary>Un point du bas d'une moitié, décalé de <paramref name="off"/> (pour la tranche des pages).</summary>
    private Point Low(double u, double angle, double off) => Pt(u, 1, angle, 0, off);

    /// <summary>Une bande entre deux courbes : le haut et le bas d'une moitié (v = 0 et 1), ou deux niveaux du bas (tranche des pages).</summary>
    private StreamGeometry Band(double u0, double u1, Func<double, Point> upper, Func<double, Point> lower)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(upper(u0), true);
        for (var i = 1; i <= Samples; i++) c.LineTo(upper(Lerp(u0, u1, i / (double)Samples)));
        for (var i = Samples; i >= 0; i--) c.LineTo(lower(Lerp(u0, u1, i / (double)Samples)));
        c.EndFigure(true);
        return g;
    }

    /// <summary>Le contour d'une moitié (ou d'une page, avec des retraits), entre u0 et u1.</summary>
    private StreamGeometry Half(double angle, double u0, double u1, double top, double bottom) =>
        Band(u0, u1, u => Pt(u, 0, angle, top, bottom), u => Pt(u, 1, angle, top, bottom));

    private const double PageInset = 1.0;
    private const double Thickness = 2.2;   // épaisseur du paquet de pages, visible sous les pages (tranche claire)
    private double PageU => 1 - 1.0 / _w;   // la page s'arrête un peu avant le bord de la couverture

    /// <summary>
    /// Une page (fond clair et lignes de texte) tournée de <paramref name="angle"/>, avec sous elle la tranche du paquet de pages, haute de
    /// <paramref name="block"/> (deux fines lignes y marquent les feuilles).
    /// </summary>
    private void DrawPage(DrawingContext ctx, double angle, double block)
    {
        if (block > 0.05)
        {
            ctx.DrawGeometry(EdgeFill, null, Band(0, PageU, u => Low(u, angle, -PageInset), u => Low(u, angle, block - 0.85)));
            for (var n = 1; n <= 2; n++)
            {
                var off = -PageInset + (block + PageInset - 0.85) * n / 3.0;
                ctx.DrawGeometry(null, SheetPen, Band(0.04, PageU, u => Low(u, angle, off), u => Low(u, angle, off)));
            }
        }
        ctx.DrawGeometry(PageFill, null, Half(angle, 0, PageU, PageInset, -PageInset));
        // Vue par la tranche, une page est trop étroite pour ses lignes (leurs bouts arrondis dépasseraient) : elles s'effacent avant.
        var alpha = Smooth((Math.Abs(Math.Cos(angle)) - 0.2) / 0.4);
        if (alpha <= 0) return;
        using var fade = ctx.PushOpacity(alpha);
        foreach (var (u0, u1, v) in TextLines)
            ctx.DrawLine(LinePen, Pt(u0 * PageU, v, angle, PageInset, -PageInset), Pt(u1 * PageU, v, angle, PageInset, -PageInset));
    }

    public override void Render(DrawingContext ctx)
    {
        var k = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using var scale = ctx.PushTransform(Matrix.CreateScale(k, k));
        var o = Math.Clamp(Open, 0, 1);
        var cover = Math.PI * Smooth(o);                        // la couverture tourne autour du dos
        var e = Smooth(o);
        // Fermé : 13 de large, dos à gauche (x = 5,5). Ouvert : deux moitiés de 10, dos au centre (x = 12), pages creusées au milieu.
        _s = Lerp(5.5, 12, e); _w = Lerp(13, 10, e);
        _t0 = 2.1 + 1.6 * e; _t1 = 2.1;                         // haut : au dos, au bord
        _b0 = 19.1 + 0.4 * e; _b1 = 19.1 - 0.8 * e;             // bas des pages : au dos, au bord (la couverture descend d'une épaisseur en plus)

        // 1. La moitié droite, à plat : couverture arrière (plus haute d'une épaisseur), tranche des pages, page.
        ctx.DrawGeometry(CoverFill, CoverPen, Half(0, 0, 1, 0, Thickness));
        DrawPage(ctx, 0, Thickness);

        // 2. La couverture. Fermée, elle s'arrête un peu au-dessus du bas des pages (on voit l'épaisseur des pages en bas) ; ouverte, elle a la taille de la
        // couverture arrière : le livre ouvert est symétrique. Face extérieure (titre, bande du dos) avant la verticale, face intérieure (une page) après.
        var drop = Lerp(-0.6, Thickness, (1 - Math.Cos(cover)) / 2);
        ctx.DrawGeometry(CoverFill, CoverPen, Half(cover, 0, 1, 0, drop));
        if (cover < Math.PI / 2)
        {
            var alpha = Smooth((Math.Cos(cover) - 0.2) / 0.4);   // même règle que les lignes d'une page
            if (alpha > 0)
            {
                using var fade = ctx.PushOpacity(alpha);
                ctx.DrawGeometry(BandFill, null, Half(cover, 0, 0.11, 0.7, drop - 0.7));
                ctx.DrawLine(MarkPen, Pt(0.32, 0.26, cover, 0, drop), Pt(0.78, 0.26, cover, 0, drop));
                ctx.DrawLine(MarkPen, Pt(0.32, 0.4, cover, 0, drop), Pt(0.62, 0.4, cover, 0, drop));
            }
        }
        else DrawPage(ctx, cover, Math.Max(0, drop));

        // 3. Le pli au milieu du livre ouvert.
        if (cover >= Math.PI / 2 && e > 0.02)
        {
            using var fold = ctx.PushOpacity(e);
            ctx.DrawLine(LinePen, Pt(0, 0, 0, PageInset + 0.6, 0), Pt(0, 1, 0, 0, Thickness - 1.4));
        }
    }
}
