using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>
/// Petite scène de cuisine animée de la fenêtre de progression, dans le style des icônes de la barre latérale (formes plates, mêmes couleurs que
/// l'icône « Cuisine »). Une des quatre scènes est tirée au hasard à chaque cuisine (jamais deux fois la même d'affilée) : la marmite qui mijote,
/// la poêle qui fait sauter une crêpe qui se retourne, le couteau qui coupe une carotte. Dessinée à la main (un seul minuteur, 30 images/s),
/// donc légère ; avec « Désactiver les animations » la scène reste immobile.
/// </summary>
public sealed class CookScene : Control
{
    private static Geometry G(string d) => Geometry.Parse(d);
    private static readonly Geometry PotBody = G("M4.5 11.5 H19.5 V15 a6 6 0 0 1 -6 6 H10.5 a6 6 0 0 1 -6 -6 Z");
    private static readonly Geometry PotShine = G("M7 14.2 V15 a3.6 3.6 0 0 0 1.6 2.9");
    private static readonly Geometry Lid = G("M3.6 11 a1.1 1.1 0 0 1 1.1 -1.1 H19.3 a1.1 1.1 0 0 1 1.1 1.1 a1.1 1.1 0 0 1 -1.1 1.1 H4.7 a1.1 1.1 0 0 1 -1.1 -1.1 Z");
    private static readonly Geometry PotHandles = G("M4.6 13.6 H2.2 V15.8 H4.6 M19.4 13.6 H21.8 V15.8 H19.4");
    private static readonly Geometry Wisp = G("M0 0 C-1.2 -1.4 1.2 -2.6 0 -4.4");
    private static readonly Geometry PanBody = G("M3.5 13 H16.5 V14.2 a4.2 4.2 0 0 1 -4.2 4.2 H7.7 a4.2 4.2 0 0 1 -4.2 -4.2 Z");

    private static readonly IBrush Steel = new SolidColorBrush(Color.Parse("#8E9AB5")), Rim = new SolidColorBrush(Color.Parse("#B7C2DA")),
        Wood = new SolidColorBrush(Color.Parse("#C98A4B")), WoodLight = new SolidColorBrush(Color.Parse("#E3A15C")), Board = new SolidColorBrush(Color.Parse("#B07A45")),
        Carrot = new SolidColorBrush(Color.Parse("#F08A3C")), Green = new SolidColorBrush(Color.Parse("#7FBF7A")), Red = new SolidColorBrush(Color.Parse("#E36A5C")),
        Soup = new SolidColorBrush(Color.Parse("#E8A24E")), Blade = new SolidColorBrush(Color.Parse("#DCE5F7")), Dark = new SolidColorBrush(Color.Parse("#4A3A2E"));
    private static readonly Color SteamColor = Color.Parse("#DCE5F7");
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.Parse("#5D6B8A")), 1.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen EdgeBrown = new Pen(new SolidColorBrush(Color.Parse("#7A5430")), 1.1, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen SpoonPen = new Pen(Wood, 2.1, lineCap: PenLineCap.Round);
    private static readonly IPen ShinePen = new Pen(new SolidColorBrush(Color.Parse("#C9D3E8")), 1.2, lineCap: PenLineCap.Round);

    private const int Scenes = 3;
    private static int _last = -1;
    private int _scene;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private DateTime _start;
    private double _t = 1.3;

    public CookScene()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => { _t = (DateTime.UtcNow - _start).TotalSeconds; InvalidateVisual(); };
    }

    /// <summary>Tire une scène au hasard (différente de la précédente) et la lance.</summary>
    public void Play()
    {
        int s;
        do s = Random.Shared.Next(Scenes); while (s == _last);
        if (int.TryParse(Environment.GetEnvironmentVariable("SPAMDRAFTER_COOKSCENE"), out var forced)) s = forced % Scenes;   // essai (développement)
        _scene = _last = s;
        _start = DateTime.UtcNow; _t = 1.3;
        if (Motion.Reduce) { InvalidateVisual(); return; }
        _timer.Start();
        InvalidateVisual();
    }

    public void Stop() => _timer.Stop();

    public override void Render(DrawingContext ctx)
    {
        var k = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using var _ = ctx.PushTransform(Matrix.CreateScale(k, k));
        switch (_scene)
        {
            case 0: Simmer(ctx, _t); break;
            case 1: Toss(ctx, _t); break;
            default: Chop(ctx, _t); break;
        }
    }

    private static void Line(DrawingContext ctx, IPen pen, double x1, double y1, double x2, double y2) => ctx.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
    private static double Ease(double x) => 1 - Math.Pow(1 - Math.Clamp(x, 0, 1), 3);

    private static void Pot(DrawingContext ctx, bool withLid, double lidY = 0)
    {
        ctx.DrawGeometry(Steel, Edge, PotBody);
        ctx.DrawGeometry(null, ShinePen, PotShine);
        ctx.DrawGeometry(null, Edge, PotHandles);
        if (withLid) { using var _ = ctx.PushTransform(Matrix.CreateTranslation(0, lidY)); ctx.DrawGeometry(Rim, Edge, Lid); }
    }

    /// <summary>La marmite qui mijote : le couvercle sautille, trois volutes de vapeur montent.</summary>
    private static void Simmer(DrawingContext ctx, double t)
    {
        for (var i = 0; i < 3; i++)
        {
            var p = (t * 0.55 + i / 3.0) % 1;
            var x = 7.5 + i * 4.5 + Math.Sin((t + i) * 2.2) * 0.5;
            using var o = ctx.PushOpacity(Math.Sin(Math.PI * p) * 0.8);
            using var m = ctx.PushTransform(Matrix.CreateTranslation(x, 8.6 - p * 6));
            ctx.DrawGeometry(null, new Pen(new SolidColorBrush(SteamColor), 1.3, lineCap: PenLineCap.Round), Wisp);
        }
        var hop = Math.Pow(Math.Max(0, Math.Sin(t * 8.5)), 3) * 0.9;
        Pot(ctx, true, -hop);
    }

    /// <summary>
    /// La poêle qui fait sauter une crêpe, vue de profil : la poêle s'abaisse, remonte d'un coup de poignet et la crêpe part à cet instant ; elle monte en
    /// tournant dans le plan de l'image (un disque vu de la tranche, une barre qui pivote), se retourne d'un demi-tour et retombe dans la poêle, face dorée dessus.
    /// </summary>
    private static void Toss(DrawingContext ctx, double t)
    {
        const double period = 2.0, launch = 0.17, land = 0.76;
        var n = (int)(t / period);
        var p = (t % period) / period;
        // Poêle : (rotation positive = côté de la poêle qui monte) abaissée, coup de poignet vers le haut, retour, amorti à la retombée.
        double tilt;
        if (p < 0.10) tilt = -6 * Ease(p / 0.10);
        else if (p < 0.20) tilt = -6 + 15 * Ease((p - 0.10) / 0.10);
        else if (p < 0.34) tilt = 9 * (1 - Ease((p - 0.20) / 0.14));
        else if (p >= land && p < land + 0.14) tilt = -4 * Math.Sin(Math.PI * (p - land) / 0.14);
        else tilt = 0;
        var panMatrix = Matrix.CreateTranslation(-21, -14.8) * Matrix.CreateRotation(tilt * Math.PI / 180) * Matrix.CreateTranslation(21, 14.8);
        var pale = Color.Parse("#F3C879"); var golden = Color.Parse("#D4903E");
        var topColor = n % 2 == 0 ? pale : golden; var bottomColor = n % 2 == 0 ? golden : pale;
        var outline = new Pen(new SolidColorBrush(Color.Parse("#A8651F")), 0.7);
        void Crepe(double cx, double cy, double angle, double squash)
        {
            using var m = ctx.PushTransform(Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateScale(1, squash) * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(cx, cy));
            ctx.DrawGeometry(new SolidColorBrush(topColor), outline, new RectangleGeometry(new Rect(cx - 4.5, cy - 0.85, 9, 0.85), 0.4, 0.4));
            ctx.DrawGeometry(new SolidColorBrush(bottomColor), outline, new RectangleGeometry(new Rect(cx - 4.5, cy, 9, 0.85), 0.4, 0.4));
        }
        var flying = p > launch && p < land;
        using (ctx.PushTransform(panMatrix))
        {
            Line(ctx, new Pen(Wood, 2.4, lineCap: PenLineCap.Round), 16.2, 14.6, 22.2, 14.6);
            ctx.DrawGeometry(Steel, Edge, PanBody);
            ctx.DrawGeometry(null, ShinePen, G("M5.8 15 a2.6 2.6 0 0 0 1.2 1.8"));
            // La crêpe suit la poêle avant le lancer et après la retombée.
            if (!flying)
            {
                var landed = p >= land;
                var squash = landed && p < land + 0.08 ? 1 - 0.35 * Math.Sin(Math.PI * (p - land) / 0.08) : 1;
                Crepe(10.1, 12.4, landed ? Math.PI : 0, squash);   // retombée : retournée (demi-tour), donc face dorée dessus
            }
        }
        if (!flying) return;
        // En vol : parabole, un tour et demi de rotation dans le plan (se retourne ; l'arrivée est à l'envers).
        var u = (p - launch) / (land - launch);
        var height = 12 * 4 * u * (1 - u);
        var angle = Math.PI * 3 * u;   // 540° : se retrouve à l'envers à l'arrivée
        Crepe(10.1 + 0.6 * Math.Sin(Math.PI * u), 12.4 - height, angle, 1);
    }

    /// <summary>Le couteau qui coupe une carotte : trois coups, les rondelles s'empilent à droite, puis tout recommence.</summary>
    private static void Chop(DrawingContext ctx, double t)
    {
        const double period = 0.8;
        var n = (int)((t % (3 * period)) / period);
        var p = (t % period) / period;
        var landed = p >= 0.38;
        var cut = n + (landed ? 1 : 0);
        var knifeY = p < 0.38 ? -6 * (1 - Math.Pow(p / 0.38, 2)) : -6 * Ease((p - 0.38) / 0.62) * 0.9;
        // Planche et carotte.
        ctx.DrawGeometry(Board, EdgeBrown, new RectangleGeometry(new Rect(2.6, 16.2, 18.8, 3.6), 1.1, 1.1));
        var end = 15.2 - 2.4 * cut;
        ctx.DrawGeometry(Carrot, new Pen(new SolidColorBrush(Color.Parse("#B85F1E")), 1, lineJoin: PenLineJoin.Round), new RectangleGeometry(new Rect(3.4, 12.8, end - 3.4, 3.4), 1.4, 1.4));
        ctx.DrawGeometry(Green, null, new RectangleGeometry(new Rect(1.6, 13.5, 2.2, 2), 0.8, 0.8));
        for (var i = 0; i < cut; i++)
            ctx.DrawGeometry(Carrot, new Pen(new SolidColorBrush(Color.Parse("#B85F1E")), 0.9), new RectangleGeometry(new Rect(16.6 + i * 1.5, 13.3, 1.2, 3), 0.6, 0.6));
        // Couteau : lame et manche, au-dessus de la coupe.
        var kx = end - 2.2 + 0.4;
        using var k = ctx.PushTransform(Matrix.CreateTranslation(kx, knifeY));
        ctx.DrawGeometry(Blade, Edge, G("M0 4.4 L3.4 4.4 L3.4 12.2 L0.7 12.2 Q-0.2 11.2 0 4.4 Z"));
        ctx.DrawGeometry(Dark, null, new RectangleGeometry(new Rect(0.5, 0.2, 2.4, 4.2), 0.8, 0.8));
    }
}
