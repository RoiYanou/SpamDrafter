using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SpamDrafter.App.Services;
using SpamDrafter.Core.Overlay;

namespace SpamDrafter.App.Views;

/// <summary>
/// Le cadre doré et rose posé autour de l'image de l'adversaire pendant un duel (écran de chargement et plateau). Fenêtre transparente,
/// toujours devant, qui laisse passer tous les clics au jeu et ne prend jamais le clavier.
/// Pour se fondre dans le jeu, il lit 60 fois par seconde la couleur de l'écran juste autour de lui et s'assombrit (ou se teinte)
/// exactement comme elle : assombrissement de la boutique, fondus. La référence « écran normal » est la couleur la plus claire vue
/// à cet endroit depuis le début de l'écran affiché (chargement ou plateau).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DuelFrameWindow : Window
{
    private const double FadeSeconds = 0.25, QuickFadeSeconds = 0.08;
    private double _fade = FadeSeconds;
    private readonly FrameArt _art = new();
    private readonly ScreenColor _screen = new();
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private (double R, double G, double B) _smooth = (1, 1, 1);
    private readonly DimMeter _dim = new();

    /// <summary>Fenêtre du jeu (pixels d'écran) : la zone mesurée autour du cadre n'en sort pas.</summary>
    public ScreenRect Game { get; set; }
    private readonly FrameMask _mask = new();
    private ScreenRect _spot;
    private DuelPhase? _phase;
    private int _edge, _side, _signature, _margin, _bandPx;
    private bool _masking = true, _holed, _wantShown, _forget;
    private IntPtr _handle;
    private double _alpha, _last;
    private (DuelPlace Place, DuelPhase Phase)? _pending;
    // Le cadre est-il lu avec l'écran ? (inconnu au début de chaque affichage). Mesuré en comparant la bande avant et après son apparition.
    private (double R, double G, double B)? _bandBefore;
    private bool? _ringInCapture;
    private double _ringDelta, _nextLog;
    private static readonly string? Journal = Environment.GetEnvironmentVariable("SPAMDRAFTER_CADRE_JOURNAL");

    public DuelFrameWindow()
    {
        Title = "SpamDrafter (contour)";
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        Focusable = false;
        Content = _art;
        _art.Opacity = 0;
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle()?.Handle is not { } handle) return;
            _handle = handle;
            SpamGame.MakeClickThrough(handle);
            SpamGame.DisableTransitions(handle);
        };
        _follow.Tick += (_, _) => Follow();
        Closed += (_, _) => { _follow.Stop(); _screen.Dispose(); };
    }

    /// <summary>
    /// Le cadre doit être visible à cet endroit. Il apparaît en fondu ; si l'endroit change (autre écran du jeu), il s'efface en fondu,
    /// se déplace, puis réapparaît en fondu.
    /// </summary>
    public void Present(DuelPlace place, DuelPhase phase)
    {
        _wantShown = true;
        _fade = FadeSeconds;
        _forget = false;
        if (!IsVisible || _alpha <= 0 && _pending is null) { _pending = null; Apply(place, phase); }
        else if (_phase != phase) _pending = (place, phase);
        else { _pending = null; Apply(place, phase); }
        if (!_follow.IsEnabled) { _last = _clock.Elapsed.TotalSeconds; _follow.Start(); }
    }

    /// <summary>Le cadre doit disparaître : fondu, puis la fenêtre se cache. <paramref name="forget"/> : fin du duel, on oublie l'écran normal.</summary>
    public void Dismiss(bool forget, bool quick = false)
    {
        _wantShown = false;
        _fade = quick ? QuickFadeSeconds : FadeSeconds;
        _pending = null;
        _forget |= forget;
        if (!IsVisible) { if (_forget) { _phase = null; ResetMemory(); _forget = false; } return; }
        if (!_follow.IsEnabled) { _last = _clock.Elapsed.TotalSeconds; _follow.Start(); }
    }

    /// <summary>Disparition immédiate (une autre fenêtre passe devant) ; on garde ce qu'on sait de l'écran pour le retrouver au retour.</summary>
    public void HideNow()
    {
        _wantShown = false;
        _pending = null;
        _follow.Stop();
        _alpha = 0;
        _art.Opacity = 0;
        if (IsVisible) Hide();
    }

    private void Apply(DuelPlace place, DuelPhase phase)
    {
        _spot = place.Rect;
        _margin = place.Margin;
        _bandPx = place.Band;
        _edge = place.Margin + place.Band;
        _side = place.Rect.Width - 2 * _edge;
        Position = new PixelPoint(place.Rect.X, place.Rect.Y);
        var k = 1 / RenderScaling;
        var size = place.Rect.Width * k;
        if (Math.Abs(Width - size) > 0.01) Width = Height = size;
        _art.Set(place.Margin * k, place.Band * k, place.Radius * k);
        if (_phase != phase) { _phase = phase; ResetMemory(); _smooth = (1, 1, 1); }
        // À chaque apparition, la bande telle que la lecture de l'écran la voit avant que le cadre ne se montre.
        if (_alpha <= 0.01) { _ringInCapture = null; _bandBefore = _screen.Mean(BandRect()); }
        if (!IsVisible) Show();
    }

    private void ResetMemory()
    {
        _dim.Reset();
        _mask.Reset();
        _signature = 0;
        Holes(false);
    }

    private void Holes(bool any)
    {
        if (!any && !_holed || _handle == IntPtr.Zero) return;
        SpamGame.SetHoles(_handle, _spot.Width, _spot.Height, _mask.Holes, any);
        _holed = any;
    }

    private void Follow()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var step = Math.Clamp(now - _last, 0, 0.1) / _fade;
        _last = now;
        var target = _wantShown && _pending is null ? 1.0 : 0.0;
        _alpha = target > _alpha ? Math.Min(target, _alpha + step) : Math.Max(target, _alpha - step);
        _art.Opacity = _alpha * _alpha * (3 - 2 * _alpha);   // fondu doux (départ et arrivée en douceur)
        if (_alpha <= 0)
        {
            if (_pending is { } next) { _pending = null; Apply(next.Place, next.Phase); return; }
            if (!_wantShown)
            {
                if (_forget) { _phase = null; ResetMemory(); _forget = false; }
                _follow.Stop();
                Hide();
                return;
            }
        }
        if (!IsVisible) return;
        // Chargement et résumé : écrans fixes, jamais assombris, au fond parfois animé. Le suivi de l'écran n'a lieu que sur le plateau
        // (et sa boutique) : sinon l'animation du fond ferait vibrer le cadre et le percerait par morceaux.
        if (_phase != DuelPhase.Board) { _art.Update((1, 1, 1), now); return; }
        // Assombrissement : grande zone autour du cadre (3 fois sa largeur), le cadre lui-même exclu ; médiane des rapports au décor appris.
        var tint = (1.0, 1.0, 1.0);
        var zone = Zone();
        if (_screen.Grab(zone))
            tint = _dim.Update(_screen.Bits, _screen.Stride, zone.Width, zone.Height,
                _spot.X - zone.X, _spot.Y - zone.Y, _spot.X - zone.X + _spot.Width, _spot.Y - zone.Y + _spot.Height);
        // Léger lissage : un assombrissement du jeu dure plusieurs images, un écart d'une seule image n'en est pas un.
        const double Lag = 0.5;
        _smooth = (_smooth.R + (tint.Item1 - _smooth.R) * Lag, _smooth.G + (tint.Item2 - _smooth.G) * Lag, _smooth.B + (tint.Item3 - _smooth.B) * Lag);
        tint = (Math.Min(1, _smooth.R / 0.97), Math.Min(1, _smooth.G / 0.97), Math.Min(1, _smooth.B / 0.97));
        _art.Update(tint, now);
        if (!_masking) return;
        CheckRingInCapture();
        // Si la lecture de l'écran voit aussi le cadre (cadre vif), elle prendrait le cadre pour un effet du jeu : pas de repérage alors.
        // Quand le jeu l'assombrit (boutique), le cadre est sombre et change peu : le repérage reste possible.
        if (_ringInCapture == true && Math.Max(tint.Item1, Math.Max(tint.Item2, tint.Item3)) >= 0.5)
        {
            if (_holed) { _mask.Reset(); _signature = 0; Holes(false); }
            LogState(now, tint);
            return;
        }
        // Les pixels du jeu qui passent devant le décor (effets, traits blancs) : le cadre y est percé et reste derrière eux.
        if (_screen.Grab(_spot))
        {
            _mask.Update(_screen.Bits, _screen.Stride, _spot.Width, _spot.Height, tint, _edge, _edge, _edge + _side, _edge + _side);
            if (_mask.Signature != _signature || _mask.AnyHole != _holed) { _signature = _mask.Signature; Holes(_mask.AnyHole); }
        }
        LogState(now, tint);
    }

    /// <summary>La bande du cadre, vue par la lecture de l'écran, change-t-elle quand le cadre apparaît ? Alors la lecture voit le cadre.</summary>
    private void CheckRingInCapture()
    {
        if (_ringInCapture is not null) return;
        var band = BandRect();
        if (_screen.Mean(band) is not { } now) { _ringInCapture = false; return; }
        if (_bandBefore is null) { _ringInCapture = false; return; }   // pas de mesure « avant » : on garde le repérage
        if (_alpha < 0.98) return;
        var b = _bandBefore.Value;
        _ringDelta = (Math.Abs(now.R - b.R) + Math.Abs(now.G - b.G) + Math.Abs(now.B - b.B)) / 3;
        _ringInCapture = _ringDelta > 18;
    }

    private void LogState(double now, (double, double, double) tint)
    {
        if (Journal is not { Length: > 0 } || now < _nextLog) return;
        _nextLog = now + 0.5;
        var holes = 0;
        foreach (var h in _mask.Holes) holes += h;
        try
        {
            File.AppendAllText(Journal, $"{DateTime.Now:HH:mm:ss.fff} phase={_phase} alpha={_alpha:0.00} teinte=({tint.Item1:0.00},{tint.Item2:0.00},{tint.Item3:0.00}) cadre_lu_avec_l_ecran={(_ringInCapture?.ToString() ?? "?")} ecart={_ringDelta:0.0} trous={holes}/{_spot.Width * _spot.Height}{Environment.NewLine}");
        }
        catch (IOException) { }
    }

    /// <summary>Bande gauche du cadre : entre le halo et le bord de l'image.</summary>
    private ScreenRect BandRect() => new(_spot.X + _margin + 1, _spot.Y + _edge, Math.Max(1, _bandPx - 2), Math.Max(1, _side));

    /// <summary>Zone mesurée pour l'assombrissement : 3 fois la largeur du cadre, 2,5 fois sa hauteur, dans la fenêtre du jeu.</summary>
    private ScreenRect Zone()
    {
        int x0 = _spot.X - _spot.Width, x1 = _spot.X + 2 * _spot.Width, y0 = _spot.Y - _spot.Height / 2, y1 = _spot.Y + 2 * _spot.Height;
        if (Game.Width > 0)
        {
            x0 = Math.Max(x0, Game.X); y0 = Math.Max(y0, Game.Y);
            x1 = Math.Min(x1, Game.X + Game.Width); y1 = Math.Min(y1, Game.Y + Game.Height);
        }
        return new ScreenRect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
    }

    /// <summary>Essai (SPAMDRAFTER_CADRE_ESSAI) : écrit dans un fichier la couleur de deux pixels de l'écran, un sous la bande du cadre et un hors de la fenêtre.</summary>
    public void Probe(string path)
    {
        var ring = _screen.Grab(new ScreenRect(_spot.X + _edge - 4, _spot.Y + _spot.Height / 2, 1, 1)) ? _screen.Bits.Take(3).Reverse().ToArray() : null;
        var outside = _screen.Grab(new ScreenRect(_spot.X - 6, _spot.Y + _spot.Height / 2, 1, 1)) ? _screen.Bits.Take(3).Reverse().ToArray() : null;
        File.WriteAllText(path, $"bande (R,G,B) : {(ring is null ? "échec" : string.Join(",", ring))}{Environment.NewLine}dehors (R,G,B) : {(outside is null ? "échec" : string.Join(",", outside))}{Environment.NewLine}alpha {_alpha:0.00}{Environment.NewLine}");
    }
}

/// <summary>
/// Le dessin du cadre : une bande sobre jaune et rose, dans les couleurs du logo SpamDrafter, avec un filet clair au bord de l'image
/// et un filet foncé à l'extérieur. Le dégradé est fixe (jaune en haut à gauche, rose en bas à droite).
/// </summary>
internal sealed class FrameArt : Control
{
    private double _margin = 3, _band = 8, _radius;
    private (double R, double G, double B) _tint = (1, 1, 1);

    public FrameArt() { IsHitTestVisible = false; }

    public void Set(double margin, double band, double radius)
    {
        if (margin == _margin && band == _band && radius == _radius) return;
        (_margin, _band, _radius) = (margin, band, radius);
        InvalidateVisual();
    }

    public void Update((double R, double G, double B) tint, double seconds)
    {
        if (Math.Abs(tint.R - _tint.R) + Math.Abs(tint.G - _tint.G) + Math.Abs(tint.B - _tint.B) < 0.004) return;
        _tint = tint;
        InvalidateVisual();
    }

    private Color T(string hex, byte alpha = 255)
    {
        var c = Color.Parse(hex);
        return Color.FromArgb(alpha, (byte)(c.R * _tint.R), (byte)(c.G * _tint.G), (byte)(c.B * _tint.B));
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        if (w <= 0) return;
        var edge = _margin + _band;
        var inner = new Rect(edge, edge, w - 2 * edge, w - 2 * edge);
        var mid = inner.Inflate(_band / 2);
        var r = _radius + _band / 2;
        var band = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new(T("#FFC93C"), 0), new(T("#FFD86B"), 0.35), new(T("#FF7FB6"), 0.7), new(T("#F2559E"), 1) },
        };
        ctx.DrawRectangle(null, new Pen(band, _band), mid, r, r);
        var thin = Math.Max(1, _band * 0.14);
        ctx.DrawRectangle(null, new Pen(new SolidColorBrush(T("#7A2A58")), thin), inner.Inflate(_band - thin / 2), _radius + _band - thin / 2, _radius + _band - thin / 2);
        ctx.DrawRectangle(null, new Pen(new SolidColorBrush(T("#FFF3CF", 220)), thin), inner.Inflate(thin / 2), _radius + thin / 2, _radius + thin / 2);
    }
}
