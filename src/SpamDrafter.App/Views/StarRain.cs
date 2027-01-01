using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Pins;

namespace SpamDrafter.App.Views;

/// <summary>
/// La « pluie d'étoiles » : le joueur relie les étoiles d'une constellation dans l'ordre, elle s'embrase, ses étoiles en
/// jaillissent et se posent ; il les ouvre, la rare en dernier. La couleur d'une étoile annonce son métal… sauf quand elle
/// ment (fake-out) : le pin's argent tremble, puis vire à l'or. Avec dix pluies d'un coup (50 pin's), chaque colonne est une
/// pluie : un clic ouvre les bronze en vague, puis les rares s'ouvrent une à une.
/// Le relief est calculé ici (profondeur, perspective, retournement) : rien ne passe par une bibliothèque 3D.
/// </summary>
public sealed class StarRain : Control
{
    public static readonly StyledProperty<RainSession?> SessionProperty = AvaloniaProperty.Register<StarRain, RainSession?>(nameof(Session));
    public RainSession? Session { get => GetValue(SessionProperty); set => SetValue(SessionProperty, value); }

    /// <summary>Le joueur a cliqué un pin's déjà révélé (pour l'inspecter en 3D).</summary>
    public event Action<RainPin>? PinPicked;

    static StarRain() => SessionProperty.Changed.AddClassHandler<StarRain>((c, _) => c.Restart());

    /// <summary>La constellation vient d'être reliée, ou tous les pin's découverts : les boutons suivent.</summary>
    public event Action? ProgressChanged;
    public bool IsLinked => _phase != Phase.Trace;
    public bool AllRevealed => _stars.Count > 0 && _stars.All(Opened);
    private (bool Linked, bool Revealed) _told;
    private void Tell()
    {
        var now = (IsLinked, AllRevealed);
        if (now == _told) return;
        _told = now;
        ProgressChanged?.Invoke();
    }

    private enum Phase { Trace, Ignite, Fall, Open }
    private sealed class Star
    {
        public RainPin Pin = null!;
        public bool Rare;
        /// <summary>La pluie (colonne) et la place dans la pluie.</summary>
        public int Rain, Rank;
        public Point From, Control, To;
        public double Delay, Duration, Size, Landed = -1, Flipped = -1, Upgraded = -1, Fused = -1;
        public bool Burst, UpgradeBurst, FuseBurst;
        /// <summary>Vitesse de son animation d'ouverture : 1 au clic, plus avec « Tout découvrir ».</summary>
        public double Speed = 1;
    }
    private struct Spark { public double X, Y, Vx, Vy, Born, Life, Size; public Color Color; }
    private struct Ring { public Point At; public double Born, Radius; public Color Color; }
    private struct Deep { public double X, Y, Z, Size, Phase; }

    /// <summary>Une constellation : ses étoiles dans l'ordre du tracé (x et y entre -1 et 1, z la profondeur).
    /// <paramref name="Closed"/> : la dernière rejoint la première quand tout est relié.</summary>
    private sealed record Shape(string Name, bool Closed, (double X, double Y, double Z)[] Points);

    private static readonly Shape[] Shapes =
    [
        new("La Couronne", false, [(-0.95, 0.45, 0.1), (-0.7, -0.5, -0.25), (-0.28, 0.05, 0.15), (0.0, -0.75, -0.3), (0.28, 0.05, 0.15), (0.7, -0.5, -0.25), (0.95, 0.45, 0.1)]),
        new("La Comète", false, [(-0.95, 0.65, 0.35), (-0.55, 0.3, 0.2), (-0.1, 0.02, 0.05), (0.35, -0.12, -0.1), (0.62, -0.55, -0.25), (0.95, -0.25, -0.35), (0.6, 0.1, -0.2)]),
        new("Le Cœur", true, [(0.0, 0.8, -0.3), (-0.8, 0.0, 0.0), (-0.72, -0.55, 0.2), (-0.3, -0.62, 0.0), (0.0, -0.22, -0.15), (0.3, -0.62, 0.0), (0.72, -0.55, 0.2), (0.8, 0.0, 0.0)]),
        new("Le Phénix", true, [(0.0, 0.85, 0.2), (-0.2, 0.3, 0.0), (-0.62, 0.15, -0.2), (-1.0, -0.45, 0.25), (-0.5, -0.25, 0.0), (-0.14, -0.3, -0.25), (0.0, -0.85, -0.35), (0.14, -0.3, -0.25), (0.5, -0.25, 0.0), (1.0, -0.45, 0.25), (0.62, 0.15, -0.2), (0.2, 0.3, 0.0)]),
        new("La Spirale", false, [(0.02, 0.02, -0.35), (0.22, 0.08, -0.3), (0.12, 0.32, -0.22), (-0.24, 0.28, -0.14), (-0.42, -0.06, -0.06), (-0.2, -0.45, 0.02), (0.3, -0.52, 0.1), (0.68, -0.16, 0.18), (0.66, 0.42, 0.24), (0.12, 0.78, 0.3), (-0.58, 0.66, 0.36), (-0.95, 0.0, 0.42)]),
        new("La Grande Casserole", false, [(-1.0, -0.55, 0.3), (-0.62, -0.38, 0.15), (-0.3, -0.18, 0.0), (0.02, 0.02, -0.1), (0.1, 0.52, -0.2), (0.78, 0.6, -0.3), (0.9, 0.05, -0.15)]),
        new("L'Épée", false, [(0.0, -0.95, -0.3), (0.18, -0.6, -0.15), (0.18, 0.3, 0.0), (0.55, 0.34, 0.2), (0.14, 0.56, 0.05), (0.0, 0.92, -0.1), (-0.14, 0.56, 0.05), (-0.55, 0.34, 0.2), (-0.18, 0.3, 0.0), (-0.18, -0.6, -0.15)]),
        new("Le Diamant", true, [(-0.45, -0.65, 0.2), (0.45, -0.65, 0.2), (0.9, -0.18, -0.1), (0.5, 0.3, -0.25), (0.0, 0.85, -0.35), (-0.5, 0.3, -0.25), (-0.9, -0.18, -0.1)]),
        new("L'Éclair", true, [(0.3, -0.92, 0.25), (-0.42, 0.06, 0.0), (-0.04, 0.08, -0.15), (-0.32, 0.92, -0.3), (0.48, -0.14, 0.0), (0.08, -0.18, 0.15), (0.62, -0.9, 0.3)]),
        new("L'Infini", true, [(0.0, 0.0, 0.0), (0.34, -0.38, -0.2), (0.76, -0.36, -0.3), (0.96, 0.02, -0.2), (0.74, 0.4, 0.0), (0.32, 0.36, 0.1), (-0.34, -0.38, 0.2), (-0.76, -0.36, 0.3), (-0.96, 0.02, 0.2), (-0.74, 0.4, 0.05), (-0.32, 0.36, 0.0)]),
        new("Le Dragon", false, [(-1.0, -0.35, 0.3), (-0.72, -0.68, 0.2), (-0.45, -0.4, 0.05), (-0.62, -0.05, 0.0), (-0.25, 0.2, -0.15), (0.08, -0.22, -0.25), (0.5, -0.62, -0.3), (0.42, -0.02, -0.1), (0.2, 0.45, 0.05), (0.55, 0.68, 0.2), (0.95, 0.42, 0.3)]),
        new("Le Sablier", true, [(-0.62, -0.82, 0.25), (0.62, -0.82, -0.25), (0.34, -0.4, -0.1), (0.06, 0.0, 0.0), (0.34, 0.4, -0.1), (0.62, 0.82, -0.25), (-0.62, 0.82, 0.25), (-0.34, 0.4, 0.1), (-0.06, 0.0, 0.0), (-0.34, -0.4, 0.1)]),
        new("La Toque", true, [(-0.5, 0.8, 0.1), (-0.52, 0.18, 0.15), (-0.9, -0.18, 0.2), (-0.7, -0.66, 0.0), (-0.24, -0.62, -0.2), (0.0, -0.92, -0.3), (0.26, -0.62, -0.2), (0.72, -0.66, 0.0), (0.9, -0.18, 0.2), (0.52, 0.18, 0.15), (0.5, 0.8, 0.1)]),
        new("La Grande Étoile", true, [(0.0, -0.95, -0.3), (0.24, -0.3, -0.05), (0.93, -0.29, 0.25), (0.38, 0.13, 0.05), (0.58, 0.79, -0.2), (0.0, 0.4, 0.0), (-0.58, 0.79, -0.2), (-0.38, 0.13, 0.05), (-0.93, -0.29, 0.25), (-0.24, -0.3, -0.05)]),
    ];
    private static int _previousShape = -1;   // jamais deux fois la même de suite

    private static readonly Cursor Hand = new(StandardCursorType.Hand), Arrow = new(StandardCursorType.Arrow), Cross = new(StandardCursorType.Cross);

    private readonly DispatcherTimer _timer;
    private readonly List<Star> _stars = new();
    private readonly List<Spark> _sparks = new();
    private readonly List<Ring> _rings = new();
    private readonly Deep[] _sky = new Deep[260];
    private readonly Random _random = new();
    private Phase _phase;
    private Shape _shape = Shapes[0];
    private int _linked;                 // étoiles de la constellation déjà reliées
    private bool _drawing;
    private Point _mouse, _look;         // la souris, et le regard qui la suit en douceur (-0,5 à 0,5)
    private DateTime _start = DateTime.UtcNow;
    private double _ignite, _fallStart, _last, _warp, _shake, _sound;
    private bool _big;

    private const double FlipTime = 0.55, Believe = 1.3, Tremble = 1.5, BeforeFusion = 1.1, IgniteTime = 1.25;
    /// <summary>« Tout découvrir » joue les mêmes animations, un peu plus vite (1 = au clic).</summary>
    private const double RevealSpeed = 1.5;
    private static double FlipOf(Star s) => FlipTime / s.Speed;

    public StarRain()
    {
        ClipToBounds = true;
        var r = new Random(11);
        for (var i = 0; i < _sky.Length; i++)
            _sky[i] = new Deep { X = r.NextDouble() * 2 - 1, Y = r.NextDouble() * 2 - 1, Z = 0.15 + r.NextDouble() * 0.85, Size = 0.5 + r.NextDouble() * r.NextDouble() * 2.1, Phase = r.NextDouble() * 6.28 };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => Step();
    }

    private double Now => (DateTime.UtcNow - _start).TotalSeconds;

    private void Restart()
    {
        _phase = Phase.Trace; _drawing = false; _linked = 0; _stars.Clear(); _sparks.Clear(); _rings.Clear();
        _start = DateTime.UtcNow.AddSeconds(-100); _last = 100; _warp = 0; _shake = 0; _sound = -1;
        _big = Session is { Pins.Count: > PinRain.Size };
        var pick = _random.Next(Shapes.Length - 1);
        if (pick >= _previousShape && _previousShape >= 0) pick++;
        _shape = Shapes[_previousShape = pick];
        _timer.Start();
        Tell();
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _timer.Start(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { _timer.Stop(); base.OnDetachedFromVisualTree(e); }

    private static Color Tint(PinTier tier) => tier switch
    {
        PinTier.Bronze => Color.Parse("#E8914E"),
        PinTier.Argent => Color.Parse("#D3E2FF"),
        PinTier.Cristal => Color.Parse("#B27BFF"),
        _ => Color.Parse("#FFCF45"),
    };
    /// <summary>La couleur qu'annonce l'étoile (un fake-out se présente en argent).</summary>
    private static PinTier Shown(Star s) => s.Fused >= 0 ? s.Pin.FinalTier : s.Pin.FakeOut && s.Upgraded < 0 ? PinTier.Argent : s.Pin.Tier;
    private static Color Fade(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

    private bool Turned(Star s) => s.Flipped >= 0 && Now - s.Flipped > FlipOf(s);
    private bool Opened(Star s) => Turned(s) && (!s.Pin.FakeOut || s.Upgraded >= 0) && (!s.Pin.Fuses || s.Fused >= 0);
    private bool OthersOpened => _stars.Count > 0 && _stars.Where(s => !s.Rare).All(Turned);
    private bool Locked(Star s) => s.Rare && !OthersOpened;

    // ---------------------------------------------------------------- la constellation

    /// <summary>Un point du ciel vu en perspective : le plan de la constellation penche avec le regard.</summary>
    private (Point At, double Scale) Project((double X, double Y, double Z) p, double zoom = 1)
    {
        var yaw = _look.X * 0.7 + (Motion.Reduce ? 0 : Math.Sin(Now * 0.45) * 0.09);
        var pitch = -_look.Y * 0.5 + (Motion.Reduce ? 0 : Math.Sin(Now * 0.31) * 0.05);
        var x = p.X * Math.Cos(yaw) - p.Z * Math.Sin(yaw);
        var z = p.X * Math.Sin(yaw) + p.Z * Math.Cos(yaw);
        var y = p.Y * Math.Cos(pitch) - z * Math.Sin(pitch);
        z = p.Y * Math.Sin(pitch) + z * Math.Cos(pitch);
        var scale = 2.6 / (2.6 + z);
        var radius = Math.Min(Bounds.Width * 0.3, Bounds.Height * 0.31) * zoom;
        return (new Point(Bounds.Width / 2 + x * radius * scale, Bounds.Height * 0.55 + y * radius * scale), scale);
    }

    /// <summary>Relie l'étoile suivante si la souris passe dessus.</summary>
    private void Link(Point p)
    {
        while (_linked < _shape.Points.Length)
        {
            var (at, _) = Project(_shape.Points[_linked]);
            if (Distance(p, at) > 30) return;
            _linked++;
            Explode(at, Color.Parse("#BFD8FF"), 16, 150);
            _rings.Add(new Ring { At = at, Born = Now, Radius = 34, Color = Color.Parse("#BFD8FF") });
            Sounds.Play(SoundKind.Pop);
        }
        Ignite();
    }

    private void Ignite()
    {
        if (_phase != Phase.Trace) return;
        _linked = _shape.Points.Length;
        _phase = Phase.Ignite; _ignite = Now; _drawing = false;
        Sounds.Play(SoundKind.Success);
    }

    // ---------------------------------------------------------------- le temps

    private void Step()
    {
        if (!IsEffectivelyVisible) return;
        var t = Now; var dt = Math.Min(t - _last, 0.05); _last = t;
        var wanted = Bounds.Width > 1 && !Motion.Reduce ? new Point(_mouse.X / Bounds.Width - 0.5, _mouse.Y / Bounds.Height - 0.5) : default;
        _look = new Point(_look.X + (wanted.X - _look.X) * Math.Min(1, dt * 4), _look.Y + (wanted.Y - _look.Y) * Math.Min(1, dt * 4));
        // Le ciel avance vers le joueur ; pendant l'embrasement et la chute, il file.
        var rush = _phase == Phase.Ignite ? 0.2 + 1.4 * Math.Clamp((t - _ignite) / IgniteTime, 0, 1) : _phase == Phase.Fall ? 0.9 : 0.02;
        _warp += ((Motion.Reduce ? 0 : rush) - _warp) * Math.Min(1, dt * 3);
        for (var i = 0; i < _sky.Length; i++)
        {
            _sky[i].Z -= _warp * dt;
            if (_sky[i].Z < 0.12) { _sky[i].Z += 0.88; _sky[i].X = _random.NextDouble() * 2 - 1; _sky[i].Y = _random.NextDouble() * 2 - 1; }
        }
        _shake = Math.Max(0, _shake - dt * 40);
        if (Session is null) { InvalidateVisual(); return; }

        if (_phase == Phase.Ignite && t - _ignite >= (Motion.Reduce ? 0.2 : IgniteTime)) Launch();

        foreach (var s in _stars)
        {
            Place(s);   // suit la taille de la fenêtre
            if (_phase == Phase.Fall && s.Landed < 0 && t - _fallStart >= s.Delay + s.Duration)
            {
                s.Landed = t;
                Explode(s.To, Tint(Shown(s)), _big ? (s.Rare ? 26 : 7) : (s.Rare ? 80 : 28), s.Rare ? 300 : 180);
                _rings.Add(new Ring { At = s.To, Born = t, Radius = s.Size * 0.8, Color = Tint(Shown(s)) });
                Play(SoundKind.Pop);
            }
            if (s.Flipped >= 0 && !s.Burst && t - s.Flipped > FlipOf(s) / 2)
            {
                s.Burst = true;
                Explode(s.To, Tint(Shown(s)), _big ? (s.Rare ? 45 : 8) : (s.Rare ? 110 : 26), s.Rare ? 380 : 200);
                _rings.Add(new Ring { At = s.To, Born = t, Radius = s.Size * (s.Rare ? 1.6 : 0.9), Color = Tint(Shown(s)) });
                if (s.Rare) { _shake = _big ? 5 : 9; Sounds.Play(Shown(s) == PinTier.Or ? SoundKind.Win : SoundKind.Success); }
                else Play(SoundKind.Pop);
            }
            if (s.Pin.FakeOut && s.Upgraded < 0 && s.Flipped >= 0 && t - s.Flipped > (FlipTime + Believe + Tremble) / s.Speed && s.Pin.Image is not null) s.Upgraded = t;
            // Fusion : après la révélation (et le fake-out), les deux pin's n'en font plus qu'un, d'un palier plus haut.
            if (s.Pin.Fuses && s.Fused < 0 && s.Flipped >= 0 && (!s.Pin.FakeOut || s.Upgraded >= 0)
                && t - (s.Pin.FakeOut ? s.Upgraded : s.Flipped + FlipOf(s)) > BeforeFusion / s.Speed) s.Fused = t;
            if (s.Fused >= 0 && !s.FuseBurst)
            {
                s.FuseBurst = true;
                Explode(s.To, Tint(s.Pin.FinalTier), _big ? 40 : 110, 400);
                _rings.Add(new Ring { At = s.To, Born = t, Radius = s.Size * 1.3, Color = Tint(s.Pin.FinalTier) });
                Play(SoundKind.Success);
            }
            if (s.Upgraded >= 0 && !s.UpgradeBurst)
            {
                s.UpgradeBurst = true;
                Explode(s.To, Tint(PinTier.Or), 180, 560);
                _rings.Add(new Ring { At = s.To, Born = t, Radius = s.Size * 2.4, Color = Tint(PinTier.Or) });
                _shake = 16;
                Sounds.Play(SoundKind.Win);
            }
        }
        if (_phase == Phase.Fall && _stars.All(s => s.Landed >= 0)) _phase = Phase.Open;
        if (_phase == Phase.Fall)
            foreach (var s in _stars)
                if (s.Landed < 0 && t - _fallStart > s.Delay) Emit(At(s, t).At, Tint(Shown(s)), _big ? 1 : s.Rare ? 4 : 2, 40, 0.6);

        for (var i = _sparks.Count - 1; i >= 0; i--)
        {
            var p = _sparks[i];
            if (t - p.Born > p.Life) { _sparks.RemoveAt(i); continue; }
            p.X += p.Vx * dt; p.Y += p.Vy * dt; p.Vy += 130 * dt; p.Vx *= 1 - 1.6 * dt; p.Vy *= 1 - 1.6 * dt;
            _sparks[i] = p;
        }
        _rings.RemoveAll(r => t - r.Born > 0.6);
        Tell();
        InvalidateVisual();
    }

    /// <summary>Un son, sans les empiler quand beaucoup d'étoiles arrivent ensemble.</summary>
    private void Play(SoundKind kind)
    {
        if (Now - _sound < 0.09) return;
        _sound = Now;
        Sounds.Play(kind);
    }

    private void Emit(Point at, Color color, int count, double speed, double life)
    {
        for (var i = 0; i < count && _sparks.Count < 1500; i++)
        {
            var a = _random.NextDouble() * Math.PI * 2; var v = speed * (0.25 + 0.75 * _random.NextDouble());
            _sparks.Add(new Spark { X = at.X, Y = at.Y, Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v, Born = Now, Life = life * (0.5 + _random.NextDouble() * 0.7), Size = 1 + _random.NextDouble() * 2.6, Color = color });
        }
    }
    private void Explode(Point at, Color color, int count, double speed)
    {
        Emit(at, color, count, speed, 1.1);
        Emit(at, Colors.White, count / 4, speed * 0.6, 0.6);
    }

    /// <summary>
    /// « Tout découvrir » : les étoiles se posent, puis chacune joue sa propre animation d'ouverture (retournement, éclats, tremblement
    /// et passage à l'or, fusion), un peu plus vite qu'au clic. Les bronze s'ouvrent en vague, puis les rares une à une, comme à la main.
    /// </summary>
    public void RevealAll()
    {
        if (Session is null || Bounds.Width < 1) return;
        _drawing = false;
        if (_phase is Phase.Trace or Phase.Ignite) { _linked = _shape.Points.Length; Launch(); }
        var pending = _stars.Where(s => s.Flipped < 0).ToList();
        if (_stars.Count == 0 || pending.Count == 0) return;   // tout est déjà ouvert, ou en train de s'ouvrir
        var t = Now;
        _phase = Phase.Open; _fallStart = t - 60; _sparks.Clear(); _rings.Clear();
        foreach (var s in _stars)
        {
            Place(s);
            if (s.Landed < 0) s.Landed = t - 10;
        }
        // Les bronze en vague (d'une pluie à l'autre quand il y en a dix).
        var gap = Motion.Reduce ? 0 : 0.12;
        var start = t + 0.15;
        foreach (var s in pending.Where(s => !s.Rare))
        {
            s.Speed = RevealSpeed;
            s.Flipped = start + (s.Rank + s.Rain) * gap;
        }
        // Puis les rares, une à une, quand tous les bronze sont retournés.
        var othersEnd = _stars.Where(s => !s.Rare && s.Flipped >= 0).Select(s => s.Flipped + FlipOf(s)).DefaultIfEmpty(start).Max();
        var next = othersEnd + (Motion.Reduce ? 0 : 0.3);
        foreach (var s in pending.Where(s => s.Rare).OrderBy(s => s.Rain))
        {
            s.Speed = RevealSpeed;
            s.Flipped = next;
            next += Motion.Reduce ? 0 : _big ? 0.45 : 0.6;
        }
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- disposition et chute

    private double Unit => _big
        ? Math.Min(104, Math.Min(Bounds.Width / 10.7, Bounds.Height / 6.6))
        : Math.Min(190, Math.Min(Bounds.Width / 6.0, Bounds.Height / 3.0));

    private void Place(Star s)
    {
        var u = Unit; double w = Bounds.Width, h = Bounds.Height;
        if (_big)
        {
            // Une colonne par pluie : la rare en haut, ses bronze en dessous.
            var x = w / 2 + (s.Rain - (PinCollection.BigDraw - 1) / 2.0) * u * 1.04;
            var top = h * 0.55 - u * 2.55;
            s.Size = u * (s.Rare ? 1.02 : 0.86);
            s.To = new Point(x, s.Rare ? top : top + u * 1.28 + s.Rank * u * 0.98);
        }
        else
        {
            var count = _stars.Count;
            var seat = s.Rare ? count / 2 : s.Rank < count / 2 ? s.Rank : s.Rank + 1;
            s.Size = u * (s.Rare ? 1.22 : 0.92);
            s.To = new Point(w / 2 + (seat - (count - 1) / 2.0) * u * 1.12, h * 0.52 + (s.Rare ? -u * 0.12 : 0));
        }
    }

    /// <summary>Les étoiles de la constellation jaillissent vers leurs places.</summary>
    private void Launch()
    {
        if (Session is not { } session) return;
        _phase = Phase.Fall; _fallStart = Now;
        _stars.Clear();
        int rain = 0, rank = 0;
        foreach (var pin in session.Pins)
        {
            var rare = pin.Tier != PinTier.Bronze;   // chaque pluie finit par sa rare
            _stars.Add(new Star { Pin = pin, Rare = rare, Rain = rain, Rank = rank });
            if (rare) { rain++; rank = 0; } else rank++;
        }
        var quick = Motion.Reduce ? 0.35 : 1.0;
        for (var i = 0; i < _stars.Count; i++)
        {
            var s = _stars[i];
            Place(s);
            s.From = Project(_shape.Points[i % _shape.Points.Length]).At;
            s.Delay = (_big ? (s.Rare ? 1.0 + s.Rain * 0.11 : s.Rain * 0.07 + s.Rank * 0.06) : s.Rare ? 1.45 : s.Rank * 0.22) * quick;
            s.Duration = (s.Rare ? 1.5 : 0.95) * quick;
            var side = (i % 2 == 0 ? -1 : 1) * Unit * (0.4 + _random.NextDouble() * (_big ? 2.4 : 1.2));
            s.Control = new Point((s.From.X + s.To.X) / 2 + side, -Unit * (0.3 + 0.6 * _random.NextDouble()));
        }
        foreach (var p in _shape.Points) Explode(Project(p).At, Color.Parse("#BFD8FF"), 12, 260);
        Sounds.Play(SoundKind.Open);
    }

    /// <summary>Position d'une étoile en vol, et sa grosseur : elle arrive du fond du ciel.</summary>
    private (Point At, double Scale) At(Star s, double t)
    {
        var k = Math.Clamp((t - _fallStart - s.Delay) / s.Duration, 0, 1);
        k = k * k * (3 - 2 * k);
        double u = 1 - k;
        var at = new Point(u * u * s.From.X + 2 * u * k * s.Control.X + k * k * s.To.X, u * u * s.From.Y + 2 * u * k * s.Control.Y + k * k * s.To.Y);
        return (at, 0.35 + 0.65 * k + Math.Sin(k * Math.PI) * (s.Rare ? 1.1 : 0.55));
    }

    // ---------------------------------------------------------------- la souris

    private Star? Under(Point p) => _stars.FirstOrDefault(s => s.Landed >= 0 && Distance(p, s.To) <= s.Size / 2);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Session is null) return;
        var buttons = e.GetCurrentPoint(this).Properties;
        var p = e.GetPosition(this);
        _mouse = p;
        if (_phase == Phase.Trace)
        {
            if (buttons.IsRightButtonPressed) { Ignite(); return; }   // pour les pressés : tracée d'un coup
            if (!buttons.IsLeftButtonPressed) return;
            _drawing = true; e.Pointer.Capture(this);
            Link(p);
            return;
        }
        if (!buttons.IsLeftButtonPressed || _phase != Phase.Open) return;
        var star = Under(p);
        if (star is not null && Opened(star)) { PinPicked?.Invoke(star.Pin); return; }
        if (_big) { OpenNext(star); return; }
        if (star is { Flipped: < 0 } && !Locked(star) && star.Pin.Ready) star.Flipped = Now;
    }

    /// <summary>Dix pluies : d'abord tous les bronze en vague, puis les rares, celle qu'on clique ou la suivante.</summary>
    private void OpenNext(Star? clicked)
    {
        var bronze = _stars.Where(s => !s.Rare && s.Flipped < 0).OrderBy(s => s.Rank + s.Rain).ThenBy(s => s.Rain).ToList();
        if (bronze.Count > 0)
        {
            var from = Now;
            foreach (var s in bronze) s.Flipped = from + (s.Rank + s.Rain) * (Motion.Reduce ? 0 : 0.11);
            return;
        }
        if (!OthersOpened) return;
        var next = clicked is { Rare: true, Flipped: < 0 } ? clicked : _stars.FirstOrDefault(s => s.Rare && s.Flipped < 0);
        if (next is { } rare && rare.Pin.Ready) rare.Flipped = Now;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        _mouse = p;
        if (_phase == Phase.Trace)
        {
            var next = _linked < _shape.Points.Length && Distance(p, Project(_shape.Points[_linked]).At) <= 30;
            Cursor = next ? Hand : Cross;
            if (!_drawing) return;
            Emit(p, Color.Parse("#BFD8FF"), 1, 40, 0.5);
            Link(p);
            return;
        }
        var s = Under(p);
        Cursor = s is not null && (Opened(s) || !Locked(s)) ? Hand : Arrow;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_drawing) return;
        _drawing = false;   // les étoiles déjà reliées le restent
        e.Pointer.Capture(null);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ---------------------------------------------------------------- le dessin

    private static IBrush Glow(Color c, byte alpha) => new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb((byte)(alpha / 3), c.R, c.G, c.B), 0.45), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) },
    };
    private static readonly IBrush Night = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#05030F"), 0), new GradientStop(Color.Parse("#14093A"), 0.65), new GradientStop(Color.Parse("#2A1459"), 1) },
    };

    /// <summary>Une étoile à quatre branches.</summary>
    private static void Flare(DrawingContext ctx, Point c, double radius, Color color, double angle = 0)
    {
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            for (var i = 0; i < 8; i++)
            {
                var a = angle + i * Math.PI / 4; var r = i % 2 == 0 ? radius : radius * 0.14;
                var p = new Point(c.X + Math.Cos(a) * r, c.Y + Math.Sin(a) * r);
                if (i == 0) s.BeginFigure(p, true); else s.LineTo(p);
            }
            s.EndFigure(true);
        }
        ctx.DrawGeometry(new SolidColorBrush(color), null, g);
    }

    private static void Write(DrawingContext ctx, string text, Point center, double size, Color color, FontWeight weight = FontWeight.SemiBold, double maxWidth = 600)
    {
        var f = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, weight: weight), size, new SolidColorBrush(color))
        { MaxTextWidth = maxWidth, TextAlignment = TextAlignment.Center };
        ctx.DrawText(f, new Point(center.X - maxWidth / 2, center.Y));
    }

    /// <summary>Une ligne centrée, en gras, encadrée de deux étoiles (dessinées, pas écrites : la police n'y change rien).</summary>
    private static void WriteStarred(DrawingContext ctx, string text, Point center, double size, Color color)
    {
        const double maxWidth = 560;
        var f = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, weight: FontWeight.Bold), size, new SolidColorBrush(color))
        { MaxTextWidth = maxWidth, TextAlignment = TextAlignment.Center };
        ctx.DrawText(f, new Point(center.X - maxWidth / 2, center.Y));
        var half = Math.Min(f.Width, maxWidth) / 2 + 8;
        Ico.Draw(ctx, "etoile4", new Rect(center.X - half - size, center.Y + 2, size, size), Brushes.White);
        Ico.Draw(ctx, "etoile4", new Rect(center.X + half, center.Y + 2, size, size), Brushes.White);
    }

    /// <summary>Un basculement en perspective autour d'un point (degrés).</summary>
    private static Matrix Tilted(Point c, double angleX, double angleY) =>
        Matrix.CreateTranslation(-c.X, -c.Y)
        * new Rotate3DTransform { AngleX = angleX, AngleY = angleY, Depth = 620 }.Value
        * Matrix.CreateTranslation(c.X, c.Y);

    public override void Render(DrawingContext ctx)
    {
        var area = new Rect(Bounds.Size);
        ctx.DrawRectangle(Night, null, area);
        var t = Now; double w = Bounds.Width, h = Bounds.Height;
        DrawSky(ctx, t, w, h);
        if (Session is null) return;

        var shake = _shake > 0 && !Motion.Reduce ? new Vector(Math.Sin(t * 71) * _shake, Math.Cos(t * 89) * _shake * 0.6) : default;
        using (ctx.PushTransform(Matrix.CreateTranslation(shake.X, shake.Y)))
        {
            if (_phase is Phase.Trace or Phase.Ignite) DrawConstellation(ctx, t, w, h);

            foreach (var r in _rings)   // ondes de choc, couchées dans la perspective
            {
                var k = (t - r.Born) / 0.6;
                var radius = r.Radius * (0.3 + 1.2 * (1 - (1 - k) * (1 - k)));
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Fade(r.Color, 0.8 * (1 - k))), 4 * (1 - k) + 0.5), r.At, radius, radius * 0.55);
            }

            // Les rares d'abord : leur halo passe derrière les pin's voisins.
            foreach (var s in _stars) if (s.Rare) DrawStar(ctx, s, t);
            foreach (var s in _stars) if (!s.Rare) DrawStar(ctx, s, t);

            foreach (var p in _sparks)
            {
                var left = 1 - (t - p.Born) / p.Life;
                if (left <= 0) continue;
                var color = Fade(p.Color, left * 1.4);
                if (p.Size > 2.8) Flare(ctx, new Point(p.X, p.Y), p.Size * 2.6 * left, color, p.Born * 7);
                else ctx.DrawEllipse(new SolidColorBrush(color), null, new Point(p.X, p.Y), p.Size * left + 0.4, p.Size * left + 0.4);
            }
        }

        if (_phase == Phase.Open) DrawTexts(ctx, w, h);

        // Éclairs : quand la constellation part, et quand l'argent devient or.
        if (!Motion.Reduce)
        {
            if (_phase == Phase.Fall && t - _fallStart < 0.45)
                ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(210 * Math.Pow(1 - (t - _fallStart) / 0.45, 2)), 210, 228, 255)), null, area);
            foreach (var s in _stars)
                if (s.Upgraded >= 0 && t - s.Upgraded < 0.7)
                    ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(235 * Math.Pow(1 - (t - s.Upgraded) / 0.7, 2)), 255, 240, 190)), null, area);
        }
    }

    /// <summary>Le ciel en profondeur : les étoiles proches bougent plus que les lointaines, et s'étirent quand on fonce.</summary>
    private void DrawSky(DrawingContext ctx, double t, double w, double h)
    {
        Point See(in Deep p, double z) => new(w / 2 + p.X * w * 0.36 / z - _look.X * 46 / z, h / 2 + p.Y * h * 0.36 / z - _look.Y * 32 / z);
        foreach (var p in _sky)
        {
            var at = See(p, p.Z);
            if (at.X < -20 || at.X > w + 20 || at.Y < -20 || at.Y > h + 20) continue;
            var twinkle = 0.3 + 0.7 * Math.Pow(0.5 + 0.5 * Math.Sin(t * (0.8 + p.Size * 0.4) + p.Phase), 3);
            var color = Color.FromArgb((byte)(255 * twinkle * Math.Clamp(1.2 - p.Z, 0.25, 1)), 225, 234, 255);
            var size = p.Size * 0.42 / p.Z;
            if (_warp > 0.1) ctx.DrawLine(new Pen(new SolidColorBrush(color), Math.Min(size, 3), lineCap: PenLineCap.Round), See(p, Math.Min(1.2, p.Z + _warp * 0.09)), at);
            else ctx.DrawEllipse(new SolidColorBrush(color), null, at, Math.Min(size, 2.6), Math.Min(size, 2.6));
        }
        // Deux nébuleuses, à peine visibles, pour la profondeur.
        ctx.DrawEllipse(Glow(Color.Parse("#5B3FD0"), 60), null, new Point(w * 0.22 - _look.X * 30, h * 0.3 - _look.Y * 20), w * 0.34, h * 0.3);
        ctx.DrawEllipse(Glow(Color.Parse("#C0408F"), 40), null, new Point(w * 0.8 - _look.X * 55, h * 0.72 - _look.Y * 36), w * 0.3, h * 0.28);
    }

    private void DrawConstellation(DrawingContext ctx, double t, double w, double h)
    {
        var lit = _phase == Phase.Ignite ? Math.Clamp((t - _ignite) / IgniteTime, 0, 1) : 0;
        var points = _shape.Points.Select(p => Project(p, 1 + 0.35 * lit * lit)).ToArray();
        var blue = Color.Parse("#8FB8FF"); var gold = Color.Parse("#FFE6A0");
        var tone = lit > 0 ? gold : blue;

        // Le dessin à suivre, en pointillés, puis les traits déjà tracés.
        var guide = new Pen(new SolidColorBrush(Fade(blue, 0.22)), 1.5, new DashStyle([3, 5], 0));
        for (var i = Math.Max(1, _linked); i < points.Length; i++) ctx.DrawLine(guide, points[i - 1].At, points[i].At);
        for (var i = 1; i < _linked; i++)
        {
            var (a, b) = (points[i - 1].At, points[i].At);
            ctx.DrawLine(new Pen(new SolidColorBrush(Fade(tone, 0.22 + 0.3 * lit)), 14 + 12 * lit, lineCap: PenLineCap.Round), a, b);
            ctx.DrawLine(new Pen(new SolidColorBrush(Fade(Colors.White, 0.95)), 2.6, lineCap: PenLineCap.Round), a, b);
            // Un éclat qui court le long du trait.
            var k = (t * 0.7 + i * 0.17) % 1;
            Flare(ctx, new Point(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k), 6, Fade(Colors.White, Math.Sin(k * Math.PI)));
        }
        if (_shape.Closed && _linked == points.Length)
            ctx.DrawLine(new Pen(new SolidColorBrush(Fade(Colors.White, 0.95)), 2.6, lineCap: PenLineCap.Round), points[^1].At, points[0].At);
        if (_drawing && _linked > 0 && _linked < points.Length)
            ctx.DrawLine(new Pen(new SolidColorBrush(Fade(blue, 0.7)), 2, lineCap: PenLineCap.Round), points[_linked - 1].At, _mouse);

        for (var i = 0; i < points.Length; i++)
        {
            var (at, scale) = points[i];
            var done = i < _linked; var next = i == _linked && _phase == Phase.Trace;
            var pulse = next ? 1 + 0.28 * Math.Sin(t * 6) : 1;
            var r = (done ? 30 : next ? 34 : 20) * scale * pulse * (1 + lit);
            ctx.DrawEllipse(Glow(done ? tone : blue, (byte)(done || next ? 220 : 110)), null, at, r, r);
            Flare(ctx, at, r * 0.55, done || next ? Colors.White : Fade(Colors.White, 0.6), t * (done ? 1.2 : 0.4) + i);
            if (next) ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Fade(gold, 0.9)), 2), at, 20 * scale * pulse, 20 * scale * pulse);
            if (_phase == Phase.Trace)
                Write(ctx, (i + 1).ToString(), new Point(at.X, at.Y + 17 * scale), 13, next ? gold : Fade(Colors.White, done ? 0.45 : 0.8), FontWeight.Bold, 40);
        }

        if (_phase == Phase.Trace)
        {
            Write(ctx, _shape.Name, new Point(w / 2, h * 0.07), 28, Fade(gold, 0.95), FontWeight.Bold);
            Write(ctx, _linked == 0 ? "Relie les étoiles dans l'ordre, à partir du 1." : $"{_linked} / {points.Length}", new Point(w / 2, h * 0.07 + 40), 15, Color.FromArgb(200, 220, 225, 255));
            Write(ctx, "Clic droit : tracer d'un coup", new Point(w / 2, h - 26), 11, Color.FromArgb(120, 220, 225, 255), FontWeight.Normal);
        }
        else Write(ctx, _shape.Name, new Point(w / 2, h * 0.07), 28 + 8 * lit, Fade(Colors.White, 1), FontWeight.Bold);
    }

    private void DrawTexts(DrawingContext ctx, double w, double h)
    {
        var y = h * (_big ? 0.02 : 0.1);
        if (_stars.All(Opened))
        {
            if (Session!.Secrets.Count > 0)
                WriteStarred(ctx, $"PIN'S SECRET DÉBLOQUÉ : {string.Join(", ", Session.Secrets)}", new Point(w / 2, y), 20, Color.Parse("#F4E3A1"));
            else if (_big)
            {
                var news = _stars.Count(s => s.Pin.IsNew); var gold = _stars.Count(s => s.Rare && s.Pin.Tier == PinTier.Or);
                Write(ctx, $"{_stars.Count} pin's · {news} nouveaux · {gold} en or", new Point(w / 2, y), 18, Color.Parse("#F4E3A1"), FontWeight.Bold);
            }
        }
        else
        {
            var hint = _big
                ? !OthersOpened ? "Clique le ciel pour ouvrir les 40 bronze" : _stars.Any(s => s.Rare && s.Flipped < 0) ? "Les rares : clique pour les ouvrir une à une" : ""
                : !OthersOpened ? "Clique les étoiles pour les ouvrir" : _stars.Any(s => s.Rare && s.Flipped < 0) ? "Et maintenant… l'étoile rare" : "";
            Write(ctx, hint, new Point(w / 2, y), 18, Color.FromArgb(220, 255, 255, 255));
        }
        // Dix pluies : le nom ne s'affiche qu'au survol, il n'y a pas la place sous chacun.
        if (_big && Under(_mouse) is { } over && Turned(over))
        {
            var below = over.To.Y + over.Size * 0.56;
            var box = new Rect(over.To.X - 130, below, 260, 40);
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(225, 18, 10, 40)), new Pen(new SolidColorBrush(Tint(Shown(over))), 1), box, 8, 8);
            Write(ctx, Label(over), new Point(over.To.X, below + 3), 12, Tint(Shown(over)), FontWeight.Bold, 250);
            Write(ctx, over.Pin.Pin.Name, new Point(over.To.X, below + 20), 11, Colors.White, FontWeight.Normal, 250);
        }
    }

    private static string Label(Star s)
    {
        var label = Shown(s) switch { PinTier.Bronze => "BRONZE", PinTier.Argent => "ARGENT", PinTier.Cristal => "CRISTAL", _ => s.UpgradeBurst ? "OR !!!" : "OR !" };
        return s.Fused >= 0 ? "FUSION → " + label.TrimEnd('!', ' ') : label;
    }

    private void DrawStar(DrawingContext ctx, Star s, double t)
    {
        var rare = s.Rare;
        var size = s.Size;
        var color = Tint(Shown(s));

        if (s.Landed < 0)
        {
            if (t - _fallStart < s.Delay) return;
            var (head, depth) = At(s, t);
            var thick = (rare ? 13 : 8) * depth * (_big ? 0.6 : 1);
            for (var k = 14; k >= 1; k--)
            {
                var a = At(s, t - k * 0.016).At; var b = At(s, t - (k - 1) * 0.016).At;
                ctx.DrawLine(new Pen(new SolidColorBrush(Fade(color, 0.8 * (1 - k / 15.0))), thick * (1 - k / 16.0), lineCap: PenLineCap.Round), a, b);
            }
            var r = (rare ? 54 : 34) * depth * (_big ? 0.6 : 1);
            ctx.DrawEllipse(Glow(color, 220), null, head, r, r);
            Flare(ctx, head, r * 0.72, Colors.White, t * 5);
            return;
        }

        var center = s.To;
        var since = s.Flipped < 0 ? -1 : t - s.Flipped;

        // Fake-out : après un temps où l'on croit à l'argent, le pin's tremble de plus en plus et hésite entre les deux couleurs.
        var believe = FlipOf(s) + Believe / s.Speed;
        if (s.Pin.FakeOut && s.Upgraded < 0 && since > believe)
        {
            var k = Math.Clamp((since - believe) / (Tremble / s.Speed), 0, 1);
            var shake = Motion.Reduce ? 0 : Math.Sin(t * 63) * (2 + 11 * k);
            if (Math.Sin(t * (10 + 34 * k)) > 0.5) color = Tint(PinTier.Or);
            center = new Point(center.X + shake, center.Y + shake * 0.4);
        }

        var phase = s.Rain * 0.7 + s.Rank * 1.3;
        var breathe = 1 + 0.06 * Math.Sin(t * 3 + phase);
        var halo = size * (rare ? 0.95 : 0.72) * breathe;
        ctx.DrawEllipse(Glow(color, (byte)(since < 0 ? 210 : 140)), null, center, halo, halo);

        // Le pin's flotte au-dessus de son ombre.
        var lift = Motion.Reduce ? 0 : Math.Sin(t * 1.9 + phase) * size * 0.035;
        ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(90 - lift / size * 700), 0, 0, 0)), null,
            new Point(center.X, center.Y + size * 0.52), size * 0.3 - lift, size * 0.06);
        var body = new Point(center.X, center.Y + lift);

        var flip = since < 0 ? 0 : Math.Clamp(since / FlipOf(s), 0, 1);
        var image = s.Fused >= 0 ? s.Pin.FusedImage : s.Pin.FakeOut && s.Upgraded < 0 ? s.Pin.FakeImage : s.Pin.Image;
        var eased = flip * flip * (3 - 2 * flip);

        if (flip < 0.5 || image is null)
        {
            var locked = Locked(s);
            var r = size * 0.33 * breathe * (locked ? 0.85 : 1);
            var ready = rare && !locked && !Motion.Reduce && since < 0;
            if (ready) Orbit(ctx, body, size, color, t, false);
            using (ctx.PushTransform(Tilted(body, 0, Math.Min(eased, 0.5) * 180)))
            {
                Flare(ctx, body, r, color, Math.PI / 4 + Math.Sin(t * 1.3 + phase) * 0.15);
                Flare(ctx, body, r * 1.35, Color.FromArgb(230, 255, 255, 255), Math.Sin(t * 1.3 + phase) * 0.15);
            }
            if (ready) Orbit(ctx, body, size, color, t, true);
            return;
        }

        var changed = Math.Max(s.Upgraded, s.Fused);
        var pop = changed >= 0 ? 1 + 0.35 * Math.Max(0, 1 - (t - changed) / 0.6) : 1;
        var landing = flip >= 1 ? 1 + 0.14 * Math.Max(0, 1 - (since - FlipOf(s)) / 0.3) : 1;
        var side = size * 1.18 * pop * landing;   // l'image du pin's a une marge autour de lui
        // Le retournement se finit en perspective ; ensuite le pin's balance et se tourne vers la souris.
        double ax = 0, ay = -(1 - eased) * 180;
        if (flip >= 1 && !Motion.Reduce)
        {
            var near = Math.Clamp(1 - Distance(_mouse, center) / (size * 1.6), 0, 1);
            ay = Math.Sin(t * 1.4 + phase) * 9 * (1 - near) + Math.Clamp((_mouse.X - center.X) / size, -1, 1) * 30 * near;
            ax = Math.Cos(t * 1.1 + phase) * 5 * (1 - near) - Math.Clamp((_mouse.Y - center.Y) / size, -1, 1) * 30 * near;
        }
        using (ctx.PushTransform(Tilted(body, ax, ay)))
            ctx.DrawImage(image, new Rect(image.Size), new Rect(body.X - side / 2, body.Y - side / 2, side, side));

        if (flip < 1) return;
        if (_big)
        {
            if (s.Pin.IsNew)
                ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#FF3D81")), new Pen(Brushes.White, 1.2), new Point(center.X + size * 0.34, center.Y - size * 0.34), 5.5, 5.5);
            return;
        }
        var below = s.To.Y + size * 0.62;
        Write(ctx, Label(s), new Point(s.To.X, below), rare ? 22 : 15, color, FontWeight.Bold, Unit * 1.08);
        Write(ctx, s.Pin.Pin.Name, new Point(s.To.X, below + (rare ? 30 : 22)), 13, Color.FromArgb(235, 255, 255, 255), FontWeight.Normal, Unit * 1.08);
        DrawPips(ctx, s, new Point(s.To.X, below + (rare ? 78 : 70)));
        if (s.Pin.IsNew) DrawRibbon(ctx, "NOUVEAU !", new Point(s.To.X, s.To.Y - size * 0.66 - 4 * Math.Sin(t * 5 + phase)));
    }

    /// <summary>Trois lucioles en orbite autour d'une rare prête à s'ouvrir : derrière elle puis devant.</summary>
    private static void Orbit(DrawingContext ctx, Point c, double size, Color color, double t, bool front)
    {
        for (var k = 0; k < 3; k++)
        {
            var a = t * 2.4 + k * Math.PI * 2 / 3;
            var depth = Math.Sin(a);
            if (depth > 0 != front) continue;
            var at = new Point(c.X + Math.Cos(a) * size * 0.56, c.Y + depth * size * 0.2 - Math.Cos(a) * size * 0.1);
            var r = size * (0.05 + 0.025 * depth);
            ctx.DrawEllipse(Glow(color, 220), null, at, r * 2.6, r * 2.6);
            Flare(ctx, at, r * 1.6, Colors.White, a);
        }
    }

    /// <summary>Les deux ronds : il faut deux pin's d'un palier pour passer au suivant.</summary>
    private void DrawPips(DrawingContext ctx, Star s, Point at)
    {
        var points = s.Pin.FakeOut && s.Upgraded < 0 || s.Pin.Fuses && s.Fused < 0 ? 0 : s.Pin.After;
        if (points == 0) return;
        var level = PinCollection.Level(points);
        if (level == PinLevel.Crystal) { Write(ctx, "Maximum atteint", new Point(at.X, at.Y - 8), 12, Tint(PinTier.Cristal), FontWeight.Bold, Unit * 1.08); return; }
        var color = Tint(PinItem.TierOf(level));
        const double r = 8;
        for (var k = 0; k < 2; k++)
        {
            var c = new Point(at.X - 10 + k * 20, at.Y);
            var share = k == 0 ? 1 : PinCollection.SecondShare(points);
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), new Pen(new SolidColorBrush(color), 1.5), c, r, r);
            if (share >= 1) ctx.DrawEllipse(new SolidColorBrush(color), null, c, r, r);
            else if (share > 0)
                using (ctx.PushClip(new Rect(c.X - r, c.Y + r - 2 * r * share, 2 * r, 2 * r * share)))
                    ctx.DrawEllipse(new SolidColorBrush(color), null, c, r, r);
        }
    }

    private static void DrawRibbon(DrawingContext ctx, string text, Point center)
    {
        var box = new Rect(center.X - 50, center.Y - 13, 100, 26);
        ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#FF3D81")), new Pen(Brushes.White, 1.5), box, 13, 13);
        Write(ctx, text, new Point(center.X, center.Y - 9), 13, Colors.White, FontWeight.Bold, 100);
    }
}
