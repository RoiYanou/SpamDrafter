using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.Views;

/// <summary>
/// Une carte dans son contour de maîtrise, inspiré des icônes de rang : bronze (niveau 5), argent (10), or (15), cristal (20),
/// céleste (25) et légende (30). Le niveau est écrit dans le médaillon. Tout est dessiné : la taille est libre.
/// </summary>
public sealed class MasteryFrame : Control
{
    public static readonly StyledProperty<Bitmap?> PictureProperty = AvaloniaProperty.Register<MasteryFrame, Bitmap?>(nameof(Picture));
    public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<MasteryFrame, int>(nameof(Level));

    static MasteryFrame() => AffectsRender<MasteryFrame>(PictureProperty, LevelProperty);

    public Bitmap? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public int Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    // Métal du contour (clair, foncé) et gemme du médaillon, repris des icônes de rang.
    private static readonly (string Light, string Dark, string Gem)[] Looks =
    [
        ("#33FFFFFF", "#22FFFFFF", "#00000000"),   // pas encore de contour
        ("#E89A63", "#7A3F1E", "#5A2E14"),         // bronze
        ("#F1FAFA", "#7D969E", "#4A6B78"),         // argent
        ("#FFF08A", "#C9820F", "#6E8F14"),         // or
        ("#F6EEFF", "#A58BC0", "#B02CC4"),         // cristal
        ("#FFFFFF", "#C4D8E8", "#C2506A"),         // céleste
        ("#FFE07A", "#B06D12", "#2F55D8"),         // légende
    ];

    private static IBrush Gradient(string from, string to) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse(from), 0), new GradientStop(Color.Parse(to), 0.55), new GradientStop(Color.Parse(from), 1) },
    };

    private static StreamGeometry Shape(params Point[] points)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(points[0], true);
        foreach (var p in points.Skip(1)) c.LineTo(p);
        c.EndFigure(true);
        return g;
    }

    public override void Render(DrawingContext context)
    {
        var tier = Mastery.Frame(Level);
        var (light, dark, gem) = Looks[tier];
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 4 || h < 4) return;   // pas encore de place : rien à dessiner
        // La carte occupe le centre ; le pourtour est réservé aux ornements.
        var card = new Rect(w * 0.14, h * 0.09, w * 0.72, h * 0.80);
        var metal = Gradient(light, dark);
        var edge = new Pen(new SolidColorBrush(Color.Parse("#66000000")), 1);
        var unit = card.Width / 100;
        Point P(double x, double y) => new(card.X + x * unit, card.Y + y * unit);
        var height = card.Height / unit;
        // Chaque ornement est dessiné à gauche puis reflété à droite.
        void Both(IBrush brush, params (double X, double Y)[] points)
        {
            context.DrawGeometry(brush, edge, Shape(points.Select(p => P(p.X, p.Y)).ToArray()));
            context.DrawGeometry(brush, edge, Shape(points.Select(p => P(100 - p.X, p.Y)).ToArray()));
        }

        switch (tier)
        {
            case 2: // argent : deux pointes au sommet
                Both(metal, (4, 10), (10, -12), (24, 2));
                break;
            case 3: // or : des flammes au sommet et aux pieds
                Both(metal, (2, 16), (6, -14), (17, -2), (28, -10), (36, 3));
                Both(metal, (0, height - 30), (-13, height - 8), (8, height - 10));
                break;
            case 4: // cristal : des éclats violets de chaque côté
                var shard = Gradient("#F7A8FF", "#8E1FA8");
                Both(shard, (2, 26), (-19, 8), (-4, 32));
                Both(shard, (1, 44), (-20, 40), (1, 54));
                Both(shard, (2, 62), (-16, 72), (3, 70));
                Both(metal, (6, 8), (14, -13), (24, 2));
                break;
            case 5: // céleste : des ailes blanches irisées
                var wing = Gradient("#FFFFFF", "#C9B8FF");
                var rose = Gradient("#FFFFFF", "#A8F0D0");
                Both(wing, (3, 34), (-19, 2), (-6, 4), (6, 20));
                Both(rose, (2, 48), (-20, 24), (-6, 28), (4, 40));
                Both(wing, (2, 62), (-19, 46), (-5, 48), (4, 54));
                Both(rose, (3, 74), (-15, 68), (-4, 68), (4, 68));
                Both(metal, (30, 0), (42, -18), (48, 0));
                break;
            case 6: // légende : des lames dorées et des éclats bleus
                Both(metal, (4, 46), (-19, 24), (-16, -12), (-6, 10), (10, 24));
                Both(Gradient("#9BEBFF", "#2074B8"), (2, height - 24), (-18, height - 4), (10, height - 6));
                Both(Gradient("#D8DEE8", "#616B7D"), (1, 62), (-14, 82), (-2, 98), (-4, 80), (4, 72));
                context.DrawGeometry(metal, edge, Shape(P(50, -19), P(60, -6), P(54, -4), P(54, 4), P(46, 4), P(46, -4), P(40, -6)));
                break;
        }

        var outer = card.Inflate(tier == 0 ? 1.5 : 5 * unit);
        context.DrawRectangle(metal, edge, new RoundedRect(outer, 8 * unit));
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#2A1E4F")), edge, new RoundedRect(card, 5 * unit));
        if (Picture is { } picture)
        {
            var scale = Math.Max(card.Width / picture.Size.Width, card.Height / picture.Size.Height);
            var crop = new Size(card.Width / scale, card.Height / scale);
            var source = new Rect((picture.Size.Width - crop.Width) / 2, (picture.Size.Height - crop.Height) / 2, crop.Width, crop.Height);
            using (context.PushClip(new RoundedRect(card.Deflate(1), 4 * unit))) context.DrawImage(picture, source, card.Deflate(1));
        }
        if (tier >= 2) context.DrawRectangle(null, new Pen(metal, Math.Max(1, 1.5 * unit)), new RoundedRect(card.Deflate(3 * unit), 4 * unit));
        if (tier == 0) return;

        // Le médaillon : une gemme en goutte, comme au cœur des icônes de rang.
        const double size = 1.35;
        Point M(double x, double y) => P(50 + x * size, height + y * size);
        context.DrawGeometry(metal, edge, Shape(M(0, -20), M(17, -4), M(14, 12), M(0, 19), M(-14, 12), M(-17, -4)));
        context.DrawGeometry(new SolidColorBrush(Color.Parse(gem)), edge, Shape(M(0, -13), M(11, -2), M(9, 8), M(0, 12), M(-9, 8), M(-11, -2)));
        var text = new FormattedText(Level.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Black), Math.Max(7, 15 * unit), Brushes.White);
        var middle = M(0, 0);
        var at = new Point(middle.X - text.Width / 2, middle.Y - text.Height / 2);
        // Liseré sombre : le nombre reste lisible sur les gemmes claires.
        if (text.BuildGeometry(at) is { } shape) context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.Parse("#AA000000")), 2.5, lineJoin: PenLineJoin.Round), shape);
        context.DrawText(text, at);
    }
}
