using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

/// <summary>
/// Récolte de poussière d'étoile, par-dessus toute la fenêtre : un éclat à l'endroit du clic, des étoiles qui jaillissent puis
/// filent en courbe vers le compteur du bandeau, qui monte à mesure qu'elles arrivent. Ne capte aucun clic.
/// </summary>
public sealed class DustHarvest : Control
{
    /// <summary>La couche de la fenêtre ouverte.</summary>
    public static DustHarvest? Current { get; private set; }
    /// <summary>Le compteur vers lequel volent les étoiles.</summary>
    public static Control? Target { get; set; }

    private const double Burst = 0.38, TextLife = 1.3, End = 1.7;
    private static readonly Color[] Colors = [Color.Parse("#FFD84D"), Color.Parse("#FFF3B0"), Color.Parse("#FF9AE0"), Color.Parse("#7DE3FF")];
    private static readonly StreamGeometry Star = BuildStar();

    private sealed record Particle(Point From, Point Spread, Point Bend, double Arrival, double Size, double Spin, Color Color);
    private sealed class Flight
    {
        public required Stopwatch Clock;
        public required List<Particle> Particles;
        public required Point From, To;
        public required long Amount, Balance;
        public Action<long>? Show;
    }

    private readonly List<Flight> _flights = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };

    public DustHarvest()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Step();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Current = this; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _timer.Stop(); _flights.Clear(); if (Current == this) Current = null; }

    public void Play(Point from, long amount, long balance, Action<long>? show)
    {
        Sounds.Play(SoundKind.Harvest);
        var reduced = TopLevel.GetTopLevel(this) is Window w && w.Classes.Contains("reduce");
        var to = Target is { IsEffectivelyVisible: true } t ? t.TranslatePoint(new Point(t.Bounds.Width / 2, t.Bounds.Height / 2), this) : null;
        if (reduced) { show?.Invoke(balance); return; }
        var target = to ?? new Point(Bounds.Width - 260, 26);
        show?.Invoke(balance - amount);
        var rng = Random.Shared;
        var count = (int)Math.Clamp(14 + amount / 12, 16, 42);
        var particles = Enumerable.Range(0, count).Select(i =>
        {
            var angle = rng.NextDouble() * Math.Tau;
            var reach = 40 + rng.NextDouble() * 110;
            var spread = from + new Vector(Math.Cos(angle) * reach, Math.Sin(angle) * reach * 0.75);
            var bend = new Point((spread.X + target.X) / 2 + (rng.NextDouble() - 0.5) * 260, (spread.Y + target.Y) / 2 + (rng.NextDouble() - 0.3) * 180);
            return new Particle(from, spread, bend, 0.72 + 0.42 * i / count + rng.NextDouble() * 0.06, 5 + rng.NextDouble() * 7,
                (rng.NextDouble() - 0.5) * 8, Colors[rng.Next(Colors.Length)]);
        }).ToList();
        _flights.Add(new Flight { Clock = Stopwatch.StartNew(), Particles = particles, From = from, To = target, Amount = amount, Balance = balance, Show = show });
        _timer.Start();
    }

    private void Step()
    {
        foreach (var f in _flights.ToList())
        {
            var t = f.Clock.Elapsed.TotalSeconds;
            var arrived = f.Particles.Count(p => t >= p.Arrival);
            f.Show?.Invoke(f.Balance - f.Amount + f.Amount * arrived / f.Particles.Count);
            if (t >= End) _flights.Remove(f);
        }
        if (_flights.Count == 0) _timer.Stop();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        foreach (var f in _flights)
        {
            var t = f.Clock.Elapsed.TotalSeconds;

            // Onde de choc à l'endroit du clic.
            if (t < 0.45)
            {
                var k = t / 0.45;
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Colors[0], 1 - k), 5 * (1 - k) + 0.5), f.From, 20 + 130 * k, 20 + 130 * k);
                context.DrawEllipse(new SolidColorBrush(Colors[1], 0.45 * (1 - k)), null, f.From, 60 * (1 - k), 60 * (1 - k));
            }

            foreach (var p in f.Particles)
            {
                if (t >= p.Arrival) continue;
                // Traînée : trois positions un peu plus anciennes, de plus en plus pâles.
                for (var trail = 3; trail >= 0; trail--)
                {
                    var tt = Math.Max(0, t - trail * 0.028);
                    var at = Where(p, f.To, tt);
                    var size = p.Size * (1 - trail * 0.2);
                    var alpha = trail == 0 ? 1.0 : 0.35 - trail * 0.08;
                    if (trail == 0) context.DrawEllipse(new SolidColorBrush(p.Color, 0.25), null, at, size * 1.5, size * 1.5);
                    using (context.PushTransform(Matrix.CreateScale(size, size) * Matrix.CreateRotation(p.Spin * tt) * Matrix.CreateTranslation(at.X, at.Y)))
                        context.DrawGeometry(new SolidColorBrush(p.Color, alpha), null, Star);
                }
            }

            // Le compteur pulse à chaque arrivée.
            var last = f.Particles.Where(p => p.Arrival <= t).Select(p => t - p.Arrival).DefaultIfEmpty(1).Min();
            if (last < 0.22)
            {
                var k = last / 0.22;
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Colors[0], 0.9 * (1 - k)), 2.5), f.To, 14 + 22 * k, 14 + 22 * k);
            }

            // « +250 ✦ » monte depuis le clic.
            if (t < TextLife)
            {
                var k = t / TextLife;
                var pop = k < 0.15 ? 0.4 + 4.6 * k : 1.09 - Math.Min(0.09, (k - 0.15) * 0.6);
                var alpha = k < 0.65 ? 1 : (1 - k) / 0.35;
                var text = new FormattedText($"+{f.Amount:N0}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 34, new SolidColorBrush(Colors[0], alpha));
                var center = f.From + new Vector(0, -20 - 60 * k);
                var star = 32.0;   // l'étoile de poussière suit le nombre
                using (context.PushTransform(Matrix.CreateTranslation(-(text.Width + 6 + star) / 2, -text.Height / 2) * Matrix.CreateScale(pop, pop) * Matrix.CreateTranslation(center.X, center.Y)))
                {
                    var outline = text.BuildGeometry(default);
                    if (outline is not null) context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.Parse("#2A1E4F"), alpha), 5, lineJoin: PenLineJoin.Round), outline);
                    context.DrawText(text, default);
                    using (context.PushOpacity(alpha))
                        Ico.Draw(context, "etoile4", new Rect(text.Width + 6, (text.Height - star) / 2, star, star), Brushes.White);
                }
            }
        }
    }

    /// <summary>Jaillissement (ralenti en fin de course), puis courbe accélérée jusqu'au compteur.</summary>
    private static Point Where(Particle p, Point to, double t)
    {
        if (t < Burst)
        {
            var k = 1 - Math.Pow(1 - t / Burst, 3);
            return p.From + (p.Spread - p.From) * k;
        }
        var u = Math.Clamp((t - Burst) / (p.Arrival - Burst), 0, 1);
        u *= u;
        var a = p.Spread + (p.Bend - p.Spread) * u;
        var b = p.Bend + (to - p.Bend) * u;
        return a + (b - a) * u;
    }

    /// <summary>Étoile à quatre branches, de rayon 1.</summary>
    private static StreamGeometry BuildStar()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(0, -1), true);
        c.QuadraticBezierTo(new Point(0.12, -0.12), new Point(1, 0));
        c.QuadraticBezierTo(new Point(0.12, 0.12), new Point(0, 1));
        c.QuadraticBezierTo(new Point(-0.12, 0.12), new Point(-1, 0));
        c.QuadraticBezierTo(new Point(-0.12, -0.12), new Point(0, -1));
        c.EndFigure(true);
        return g;
    }
}
