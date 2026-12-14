using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>
/// Ambiance de l'Accueil, différente chaque mois (voir <see cref="Title"/>). Ne gêne aucun clic.
/// Coupée par « Effet du mois » ou « Désactiver les animations ».
/// </summary>
public sealed class MonthEffect : Control
{
    private static bool _enabled = true;
    private static event Action? EnabledChanged;
    public static bool Enabled { get => _enabled; set { _enabled = value; EnabledChanged?.Invoke(); } }

    /// <summary>Mois du calendrier (SPAMDRAFTER_MONTH : essayer l'ambiance d'un autre mois).</summary>
    public static int StartMonth =>
        int.TryParse(Environment.GetEnvironmentVariable("SPAMDRAFTER_MONTH"), out var m) && m is >= 1 and <= 12 ? m : DateTime.Today.Month;
    /// <summary>Mois affiché (1 à 12).</summary>
    public int Month { get; set; } = StartMonth;

    public static string Title(int month) => month switch
    {
        1 => "En janvier, des confettis tombent pour fêter le début de la nouvelle année.",
        2 => "En février, des cœurs s'envolent pour célébrer la Saint-Valentin, la fête des amoureux.",
        3 => "En mars, les papillons réapparaissent : c'est le signe que le printemps arrive.",
        4 => "En avril, farces et poissons sont à l'honneur.",
        5 => "En mai, les arbres en fleurs laissent leurs pétales s'envoler au vent.",
        6 => "En juin, les lucioles s'allument pendant les premiers soirs d'été.",
        7 => "En juillet, les feux d'artifice illuminent le ciel pour les fêtes d'été.",
        8 => "En août, admirez les étoiles filantes parcourir le ciel.",
        9 => "En septembre, les feuilles changent de couleur et tombent : l'automne commence.",
        10 => "En octobre, les citrouilles et les fantômes préparent Halloween.",
        11 => "En novembre, les oiseaux migrateurs volent en V vers le sud pour passer l'hiver au chaud.",
        _ => "En décembre, la neige et les guirlandes annoncent les fêtes de fin d'année.",
    };

    private readonly (double X, double Y, double Phase, double Size, double Speed)[] _dots;
    private readonly DispatcherTimer _timer;
    private double _time;
    private readonly SideDrift _drift = new();

    public MonthEffect()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        var rnd = new Random(2026);
        _dots = Enumerable.Range(0, 48).Select(_ => (rnd.NextDouble(), rnd.NextDouble(), rnd.NextDouble() * Math.PI * 2, 0.6 + rnd.NextDouble(), 0.5 + rnd.NextDouble())).ToArray();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) =>
        {
            if (!IsEffectivelyVisible || !Enabled || Motion.Reduce || StarField.Paused) return;
            _time += 0.04; InvalidateVisual();
        };
        EnabledChanged += () => InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _timer.Start(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _timer.Stop(); }

    private static double Frac(double v) => v - Math.Floor(v);
    private static SolidColorBrush Brush(uint rgb, double alpha) =>
        new(Color.FromArgb((byte)(Math.Clamp(alpha, 0, 1) * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    private static readonly uint[] Party = { 0xFFD24A, 0xFF6FA5, 0x6FD3FF, 0x9CF27A, 0xC49BFF };
    private static readonly Geometry Heart = Geometry.Parse("M0,3 C-6,-2 -5,-8 0,-4 C5,-8 6,-2 0,3 Z");
    private static readonly Geometry Leaf = Geometry.Parse("M-7,0 Q0,-6 7,0 Q0,6 -7,0 Z");
    private static readonly Geometry Petal = Geometry.Parse("M0,-6 C5,-4 5,3 0,6 C-5,3 -5,-4 0,-6 Z");
    private static readonly Geometry Wing = Geometry.Parse("M0,0 C3,-10 13,-9 10,-1 C12,6 4,9 0,2 Z");
    private static readonly Geometry FishBody = Geometry.Parse("M-9,0 Q-1,-8 9,0 Q-1,8 -9,0 Z M-8,0 L-15,-6 L-15,6 Z");
    private static readonly Geometry Ghost = Geometry.Parse("M-9,12 L-9,-2 C-9,-14 9,-14 9,-2 L9,12 L5,8 L2,12 L-1,8 L-5,12 L-6,9 Z");
    private static readonly Geometry PumpkinFace = Geometry.Parse("M-6,-3 L-2,-3 L-4,-6 Z M2,-3 L6,-3 L4,-6 Z M-7,2 L-3,4 L-1,2 L1,4 L3,2 L7,2 Q0,11 -7,2 Z");

    private static readonly Geometry PumpkinBody = Geometry.Parse("M0,-9 C14,-14 18,10 4,11 L-4,11 C-18,10 -14,-14 0,-9 Z");
    private static readonly Geometry PumpkinStem = Geometry.Parse("M-2,-9 L0,-15 L4,-14 L2,-9 Z");

    private static void Shape(DrawingContext ctx, Geometry g, IBrush brush, double x, double y, double angle, double sx, double sy)
    {
        using (ctx.PushTransform(Matrix.CreateScale(sx, sy) * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(x, y)))
            ctx.DrawGeometry(brush, null, g);
    }

    public override void Render(DrawingContext ctx)
    {
        if (!Enabled || Motion.Reduce) return;
        double w = Bounds.Width, h = Bounds.Height, t = _time;
        var gust = MouseWind.For(this);
        if (Month == 7) { Fireworks(ctx, w, h, t, gust); return; }
        if (Month == 11) { Migration(ctx, w, h, t, gust); return; }
        if (Month == 4) Hook(ctx, gust, w, h, t);
        for (var i = 0; i < _dots.Length; i++)
        {
            var (x0, y0, phase, size, v) = _dots[i];
            var s = size;
            var sway = Math.Sin(t * 0.9 + phase);
            var down = Frac(y0 + t * 0.045 * v) * (h + 30) - 15;
            var up = h - down;
            var x = x0 * w + sway * 18;
            switch (Month)
            {
                case 1: // confettis de nouvel an
                    var paper = _drift.Move(i, new Point(x, down), gust, 110, 60, t);
                    using (ctx.PushTransform(Matrix.CreateRotation(t * v * 2 + phase + (paper.X - x) * 0.04) * Matrix.CreateTranslation(paper.X, paper.Y)))
                        ctx.DrawRectangle(Brush(Party[i % Party.Length], 0.75), null, new Rect(-4 * s, -2, 8 * s, 4 * Math.Abs(Math.Cos(t * 3 * v + phase)) + 1));
                    break;
                case 2: // les cœurs viennent vers la souris et grossissent
                    var heart = gust.Push(new Point(x, up), 150, -55);
                    var love = 1.4 * s * (1 + gust.Near(heart, 150));
                    Shape(ctx, Heart, Brush(i % 2 == 0 ? 0xFF6F91u : 0xFF9EC4u, 0.55 + 0.4 * gust.Near(heart, 150)), heart.X, heart.Y, sway * 0.3, love, love);
                    break;
                case 3: // papillons : les ailes battent, le vol monte en zigzag
                    if (i % 2 != 0) break;
                    var wings = Brush(Party[i / 2 % Party.Length], 0.8);
                    var bx = x0 * w + Math.Sin(t * 0.7 * v + phase) * 60;
                    var by = h + 20 - Frac(y0 + t * 0.025 * v) * (h + 40) + Math.Sin(t * 3 * v + phase) * 9;
                    (bx, by) = Shy(i, new Point(bx, by), gust, h);
                    var flap = 0.25 + 0.75 * Math.Abs(Math.Sin(t * 7 * v + phase));
                    Shape(ctx, Wing, wings, bx, by, sway * 0.3, s * flap, s);
                    Shape(ctx, Wing, wings, bx, by, sway * 0.3, -s * flap, s);
                    ctx.DrawEllipse(Brush(0x2A1A40, 0.9), null, new Point(bx, by), 1.4 * s, 6 * s);
                    break;
                case 4: // poissons d'avril : ils traversent la page, le plus proche de la souris mord à l'hameçon
                    if (i % 3 != 0) break;
                    var right = i % 2 == 0;
                    var along = Frac(x0 + t * 0.045 * v) * (w + 80) - 40;
                    var fx = right ? along : w - along;
                    var fy = y0 * h + Math.Sin(t * 2 * v + phase) * 12;
                    var swim = Swim(i, new Point(fx, fy), 9 * 1.4 * s, w, ref right);
                    (fx, fy) = swim;
                    Shape(ctx, FishBody, Brush(Party[i / 3 % Party.Length], 0.8), fx, fy, Math.Cos(t * 2 * v + phase) * 0.12, right ? 1.4 * s : -1.4 * s, 1.4 * s);
                    ctx.DrawEllipse(Brush(0x1A0B2E, 0.9), null, new Point(fx + (right ? 6 : -6) * s, fy - 2 * s), 1.6 * s, 1.6 * s);
                    ctx.DrawEllipse(null, new Pen(Brush(0xBFEFFF, 0.5), 1), new Point(fx + (right ? -26 : 26) * s, fy - 8 - 4 * sway), 3 * s, 3 * s);
                    break;
                case 5: // pétales emportés par le souffle
                    var petal = _drift.Move(i, new Point(x + sway * 14, down), gust, 120, 70, t);
                    Shape(ctx, Petal, Brush(i % 3 == 0 ? 0xFFFFFFu : 0xFFB3D1u, 0.65), petal.X, petal.Y, t * v + phase + (petal.X - x - sway * 14) * 0.04, s * 1.2, s * (0.5 + 0.7 * Math.Abs(sway)));
                    break;
                case 6: // lucioles
                    var p = new Point(x0 * w + Math.Sin(t * 0.4 * v + phase) * 45, y0 * h + Math.Cos(t * 0.5 * v + phase * 2) * 32);
                    p = gust.Push(p, 190, -90);
                    var glow = Math.Min(1, 0.25 + 0.65 * Math.Max(0, Math.Sin(t * 1.6 * v + phase)) + gust.Near(p, 190));
                    ctx.DrawEllipse(Brush(0xF6FF8A, glow * 0.22), null, p, 9 * s, 9 * s);
                    ctx.DrawEllipse(Brush(0xFBFFC4, glow), null, p, 2.2 * s, 2.2 * s);
                    break;
                case 8: // étoiles qui scintillent (les étoiles filantes sont dessinées après)
                    var twinkle = 0.25 + 0.6 * Math.Abs(Math.Sin(t * 1.3 * v + phase));
                    var star = new Point(x0 * w, y0 * h);
                    var lit = gust.Near(star, 130);
                    var pen = new Pen(Brush(0xFFF4C2, twinkle + lit), 1);
                    s *= 1 + 0.7 * lit;
                    ctx.DrawLine(pen, new Point(star.X - 4 * s, star.Y), new Point(star.X + 4 * s, star.Y));
                    ctx.DrawLine(pen, new Point(star.X, star.Y - 4 * s), new Point(star.X, star.Y + 4 * s));
                    break;
                case 9: // feuilles mortes balayées en tournoyant
                    var dead = _drift.Move(i, new Point(x + sway * 24, down), gust, 130, 80, t);
                    Shape(ctx, Leaf, Brush(i % 3 == 0 ? 0xFFC24Au : i % 3 == 1 ? 0xE8702Au : 0xB8452Au, 0.75), dead.X, dead.Y, sway * 1.6 + (dead.X - x - sway * 24) * 0.04, 1.5 * s, 1.2 * s);
                    break;
                case 10: // citrouilles qui tombent en tournant et fantômes qui flottent
                    if (i % 4 == 0)
                    {
                        var gourd = _drift.Move(i, new Point(x, down), gust, 100, 55, t);
                        var turn = sway * 0.35 + (gourd.X - x) * 0.03;
                        Shape(ctx, PumpkinBody, Brush(0xFF8A1F, 0.9), gourd.X, gourd.Y, turn, s, s);
                        Shape(ctx, PumpkinStem, Brush(0x6FA34A, 0.95), gourd.X, gourd.Y, turn, s, s);
                        Shape(ctx, PumpkinFace, Brush(0xFFE9A8, 0.95), gourd.X, gourd.Y, turn, s, s);
                    }
                    else if (i % 6 == 1)
                    {
                        var gx = x0 * w + Math.Sin(t * 0.5 * v + phase) * 50;
                        var gy = h + 30 - Frac(y0 + t * 0.02 * v) * (h + 60);
                        (gx, gy) = Shy(i, new Point(gx, gy), gust, h);
                        Shape(ctx, Ghost, Brush(0xF2F0FF, 0.6), gx, gy, sway * 0.18, 1.3 * s, 1.3 * s);
                        ctx.DrawEllipse(Brush(0x2A1A40, 0.9), null, new Point(gx - 4 * s, gy - 4 * s), 1.8 * s, 2.6 * s);
                        ctx.DrawEllipse(Brush(0x2A1A40, 0.9), null, new Point(gx + 4 * s, gy - 4 * s), 1.8 * s, 2.6 * s);
                    }
                    break;
                default: // 12 : neige
                    ctx.DrawEllipse(Brush(0xFFFFFF, 0.75), null, _drift.Move(i, new Point(x, down), gust, 100, 55, t), 2.4 * s, 2.4 * s);
                    break;
            }
        }
        if (Month == 8) ShootingStars(ctx, w, h, t);
        if (Month == 12) Garland(ctx, w, t, gust);
    }

    // Papillons et fantômes : écart actuel avec leur trajectoire, qui change petit à petit.
    private readonly Dictionary<int, (Point Lane, Point Off, double Time)> _shy = new();

    /// <summary>S'éloigne de la souris en douceur (jamais plus de 2 pixels par image), puis revient sans se presser.</summary>
    private Point Shy(int i, Point lane, MouseWind.Gust gust, double h)
    {
        if (!_shy.TryGetValue(i, out var a) || Math.Abs(lane.Y - a.Lane.Y) > h / 2) a = (lane, default, _time);
        var off = a.Off;
        if (a.Time != _time)
        {
            var away = gust.Flee(new Point(lane.X + off.X, lane.Y + off.Y), 150, 1);
            double ax = away.X - lane.X - off.X, ay = away.Y - lane.Y - off.Y;
            var fear = Math.Sqrt(ax * ax + ay * ay); // de 0 (tranquille) à 1 (souris dessus)
            if (fear > 0.001) off = new Point(off.X + ax / fear * 2 * Math.Sqrt(fear), off.Y + ay / fear * 2 * Math.Sqrt(fear));
            else off = new Point(off.X * 0.98, off.Y * 0.98);
        }
        _shy[i] = (lane, off, _time);
        return new Point(lane.X + off.X, lane.Y + off.Y);
    }

    // Poisson d'avril accroché à la souris, et écart de chaque poisson avec sa trajectoire normale.
    private int _hooked = -1;
    private Point? _bait;
    private double _step;
    private readonly Dictionary<int, (Point Lane, Point Off, bool Right, double Time)> _fish = new();

    /// <summary>Choisit le poisson le plus proche (sans changer pour quelques pixels) et dessine le fil et l'hameçon.</summary>
    private void Hook(DrawingContext ctx, MouseWind.Gust gust, double w, double h, double t)
    {
        _step = t;
        _bait = gust.At is { } m && m.X >= 0 && m.Y >= 0 && m.X <= w && m.Y <= h ? m : null;
        if (_bait is not { } bait) { _hooked = -1; return; }
        double Distance(int i)
        {
            var (lane, off, _, _) = _fish[i];
            return Math.Sqrt(Math.Pow(lane.X + off.X - bait.X, 2) + Math.Pow(lane.Y + off.Y - bait.Y, 2));
        }
        if (_fish.Count > 0)
        {
            var nearest = _fish.Keys.MinBy(Distance);
            if (!_fish.ContainsKey(_hooked) || Distance(nearest) < Distance(_hooked) - 90) _hooked = nearest;
        }
        var line = new Pen(Brush(0xE8F6FF, 0.45), 1);
        ctx.DrawLine(line, new Point(bait.X, 0), new Point(bait.X, bait.Y - 8));
        var hook = new Pen(Brush(0xE8F6FF, 0.9), 1.6, lineCap: PenLineCap.Round);
        ctx.DrawLine(hook, new Point(bait.X, bait.Y - 8), new Point(bait.X, bait.Y + 4));
        ctx.DrawLine(hook, new Point(bait.X, bait.Y + 4), new Point(bait.X - 3, bait.Y + 7));
        ctx.DrawLine(hook, new Point(bait.X - 3, bait.Y + 7), new Point(bait.X - 6, bait.Y + 3));
    }

    /// <summary>Position d'un poisson : sa trajectoire, ou en route vers l'hameçon (bouche en avant), ou de retour.</summary>
    private Point Swim(int i, Point lane, double mouth, double w, ref bool right)
    {
        if (!_fish.TryGetValue(i, out var f)) f = (lane, default, right, _step);
        var off = f.Off;
        var facing = off == default ? right : f.Right;
        if (f.Time != _step)
        {
            var was = new Point(f.Lane.X + off.X, f.Lane.Y + off.Y);
            if (i == _hooked && _bait is { } bait)
            {
                if (Math.Abs(bait.X - was.X) > mouth + 6) facing = bait.X > was.X;
                double dx = bait.X - (facing ? mouth : -mouth) - was.X, dy = bait.Y - was.Y;
                var d = Math.Sqrt(dx * dx + dy * dy);
                var k = d <= 0 ? 0 : Math.Min(d * 0.12, 6) / d;
                off = new Point(was.X + dx * k - lane.X, was.Y + dy * k - lane.Y);
            }
            else if (off != default)
            {
                // La trajectoire repart de l'autre bord : le poisson, lui, ne saute pas.
                if (Math.Abs(lane.X - f.Lane.X) > w / 2) off = new Point(was.X - lane.X, off.Y);
                off = new Point(off.X * 0.97, off.Y * 0.97);
                if (Math.Abs(off.X) + Math.Abs(off.Y) < 1) off = default;
                facing = right;
            }
        }
        _fish[i] = (lane, off, facing, _step);
        right = facing;
        return new Point(lane.X + off.X, lane.Y + off.Y);
    }

    private void ShootingStars(DrawingContext ctx, double w, double h, double t)
    {
        for (var k = 0; k < 4; k++)
        {
            var cycle = t * 0.55 + k * 0.26;
            var age = Frac(cycle);
            var (x0, y0, _, _, _) = _dots[((int)Math.Floor(cycle) * 4 + k) % _dots.Length];
            var head = new Point((0.2 + 0.9 * x0) * w - age * 420, y0 * h * 0.6 + age * 230);
            var fade = Math.Sin(Math.PI * age);
            for (var part = 0; part < 8; part++)
                ctx.DrawLine(new Pen(Brush(0xFFF4C2, fade * (1 - part / 8.0)), 3 - part * 0.3),
                    new Point(head.X + part * 12, head.Y - part * 6.6), new Point(head.X + (part + 1) * 12, head.Y - (part + 1) * 6.6));
            ctx.DrawEllipse(Brush(0xFFFFFF, fade), null, head, 2.8, 2.8);
        }
    }

    private static void Garland(DrawingContext ctx, double w, double t, MouseWind.Gust gust)
    {
        var wire = new Pen(Brush(0x3E7D4C, 0.8), 1.5);
        // La guirlande traverse toute la page, avec un nombre entier de boucles.
        const double inset = 0;
        var usable = w - 2 * inset;
        if (usable < 60) return;
        var loops = Math.Max(1, (int)Math.Round(usable / 90));
        var span = usable / loops;
        var n = 0;
        for (var i = 0; i < loops; i++)
        {
            var x = inset + i * span;
            var prev = new Point(x, 4);
            for (var k = 1; k <= 6; k++)
            {
                var next = new Point(x + span * k / 6, 4 + Math.Sin(Math.PI * k / 6) * 14);
                ctx.DrawLine(wire, prev, next);
                prev = next;
                if (k is not (2 or 4)) continue;
                var color = Party[n % Party.Length];
                var on = Math.Min(1, 0.55 + 0.45 * Math.Sin(t * 2.4 + n++ * 1.7) + gust.Near(next, 130));
                ctx.DrawEllipse(Brush(color, on * 0.3), null, new Point(next.X, next.Y + 5), 9, 9);
                ctx.DrawEllipse(Brush(color, 0.45 + on * 0.55), null, new Point(next.X, next.Y + 5), 3.5, 4.5);
            }
        }
    }

    private void Fireworks(DrawingContext ctx, double w, double h, double t, MouseWind.Gust gust)
    {
        const int rockets = 9;
        for (var f = 0; f < rockets; f++)
        {
            var cycle = t * 0.42 + f / (double)rockets;
            var age = Frac(cycle);
            var burst = (int)Math.Floor(cycle) * rockets + f;
            var (x0, y0, _, size, _) = _dots[burst * 7 % _dots.Length];
            var center = new Point((0.06 + 0.88 * x0) * w, (0.08 + 0.62 * y0) * h);
            var radius = (60 + 55 * size) * (1 - Math.Pow(1 - age, 3));
            for (var k = 0; k < 24; k++)
            {
                var a = k * Math.PI * 2 / 24;
                var r = radius * (k % 2 == 0 ? 1 : 0.62);
                var spark = gust.Push(new Point(center.X + Math.Cos(a) * r, center.Y + Math.Sin(a) * r + 30 * age * age), 100, 45);
                ctx.DrawEllipse(Brush(Party[burst % Party.Length], (1 - age) * 0.95), null, spark, 2.6, 2.6);
            }
        }
    }

    /// <summary>Novembre : des vols d'oiseaux en V qui traversent le ciel ; le V s'ouvre au passage de la souris.</summary>
    private void Migration(DrawingContext ctx, double w, double h, double t, MouseWind.Gust gust)
    {
        for (var flock = 0; flock < 5; flock++)
        {
            var (x0, y0, phase, size, v) = _dots[flock * 5];
            var lead = new Point(Frac(x0 + t * 0.028 * v) * (w + 420) - 120, (0.08 + 0.18 * flock + 0.05 * y0) * h + Math.Sin(t * 0.5 + phase) * 12);
            var scale = 0.7 + 0.4 * size;
            var pen = new Pen(Brush(flock % 2 == 0 ? 0xF1E4FFu : 0xFFD9A8u, 0.8), 2.2 * scale, lineCap: PenLineCap.Round);
            for (var b = 0; b < 9; b++)
            {
                var rank = (b + 1) / 2;
                var side = b % 2 == 0 ? 1 : -1;
                var bird = gust.Push(new Point(lead.X - rank * 24 * scale, lead.Y + side * rank * 15 * scale), 140, 75);
                var flap = Math.Sin(t * 6 * v + phase + rank * 0.8) * 5 * scale;
                var body = new Point(bird.X, bird.Y + 2 * scale);
                ctx.DrawLine(pen, new Point(bird.X - 9 * scale, bird.Y - flap), body);
                ctx.DrawLine(pen, body, new Point(bird.X + 9 * scale, bird.Y - flap));
            }
        }
    }
}

/// <summary>Liseré coloré sur le bord droit de la barre des onglets : un dégradé fixe aux couleurs du jeu.</summary>
public sealed class RailEdge : Control
{
    public RailEdge() => IsHitTestVisible = false;

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (h <= 0) return;
        var line = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        line.GradientStops.Add(new GradientStop(Color.FromUInt32(0x66FFC93C), 0));
        line.GradientStops.Add(new GradientStop(Color.FromUInt32(0x66FF6FC4), 0.5));
        line.GradientStops.Add(new GradientStop(Color.FromUInt32(0x666FD3FF), 1));
        ctx.DrawRectangle(line, null, new Rect(w - 2, 0, 2, h));
    }
}
