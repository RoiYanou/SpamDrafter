using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class HomeView : UserControl
{
    private enum TipEffect { Wave, Shine, Caterpillar, Rainbow, Bounce, Pulse }

    /// <summary>Une lettre du bandeau : son bloc de texte, ses deux transformations (déplacement, échelle) et sa couleur de base.</summary>
    private sealed class Glyph(TextBlock block, TranslateTransform move, ScaleTransform scale, Color baseColor, bool isLink)
    {
        public TextBlock Block = block; public TranslateTransform Move = move; public ScaleTransform Scale = scale;
        public Color Base = baseColor; public bool IsLink = isLink; public int Level = -1;
    }

    private const double Speed = 90;   // pixels par seconde
    private readonly StackPanel _tip = new() { Orientation = Orientation.Horizontal };
    private readonly List<Glyph> _glyphs = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DateTime _start = DateTime.UtcNow;
    private DateTime _last;
    private double _x;
    private bool _paused, _needsStart = true;
    private TipEffect _effect;

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly HashSet<Border> _hooked = new();

    public HomeView()
    {
        InitializeComponent();
        var french = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        void Tick()
        {
            var now = DateTime.Now;
            ClockText.Text = char.ToUpper(now.ToString("dddd", french)[0]) + now.ToString("dddd d MMMM yyyy · HH:mm:ss", french)[1..];
        }
        _clockTimer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) => { Tick(); _clockTimer.Start(); };
        DetachedFromVisualTree += (_, _) => _clockTimer.Stop();
        // Un clic sur la carte du jour l'ouvre en grand ; un clic sur le fond assombri la referme.
        Tilt.Attach(CardOfDayBox); Tilt.Attach(ZoomBox);
        CardOfDayBox.PointerPressed += (_, _) => (DataContext as ViewModels.HomeViewModel)?.OpenZoomCommand.Execute(null);
        ZoomBackdrop.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, ZoomBackdrop)) (DataContext as ViewModels.HomeViewModel)?.CloseZoomCommand.Execute(null);
        };

        // L'ornement de la carte du jour suit la couleur secondaire du thème.
        // Au survol, la carte du jour s'illumine nettement plus que les autres panneaux.
        var hoverCard = false;
        void Glow()
        {
            var a = ThemeManager.Accent;
            var hex = $"{a.R:X2}{a.G:X2}{a.B:X2}";
            CardOfDayPanel.BoxShadow = hoverCard && !Motion.Reduce
                ? BoxShadows.Parse($"0 0 46 8 #D0{hex}, 0 0 14 2 #FFFFFFFF, inset 0 0 30 0 #66{hex}")
                : BoxShadows.Parse($"0 0 22 2 #90{hex}, 0 0 14 2 #00FFFFFF, inset 0 0 18 0 #30{hex}");
        }
        // Survol suivi au niveau de la page entière (plus fiable que l'entrée/sortie de chaque panneau) ; une info-bulle ouverte garde l'effet.
        var hotPanels = new HashSet<Border>();
        void SetHot(Border p, bool on)
        {
            if (p.Classes.Contains("hot") == on) return;
            p.Classes.Set("hot", on);
            if (ReferenceEquals(p, CardOfDayPanel)) { hoverCard = on; Glow(); }
        }
        var holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        bool TipOpen(Border p) => p.GetVisualDescendants().OfType<Control>().Any(c => ToolTip.GetIsOpen(c));
        holdTimer.Tick += (_, _) =>
        {
            foreach (var p in hotPanels.ToList()) if (!p.IsPointerOver && !TipOpen(p)) { hotPanels.Remove(p); SetHot(p, false); }
            if (hotPanels.Count == 0) holdTimer.Stop();
        };
        AddHandler(PointerMovedEvent, (_, e) =>
        {
var now = new HashSet<Border>();
            for (var v = e.Source as Visual; v is not null && !ReferenceEquals(v, this); v = v.GetVisualParent())
                if (v is Border { } b && b.Classes.Contains("panel")) now.Add(b);
            foreach (var p in hotPanels.Where(p => !now.Contains(p) && !TipOpen(p)).ToList()) { hotPanels.Remove(p); SetHot(p, false); }
            foreach (var p in now) { hotPanels.Add(p); SetHot(p, true); }
if (hotPanels.Count > 0) holdTimer.Start();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // Clic sur un panneau : son + petit enfoncement suivi d'un rebond. Écouté sur toute la page, même si un élément a « consommé » le clic.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            var src = e.Source as Visual;
            if (src?.FindAncestorOfType<Button>(true) is not null) return;   // un bouton a déjà son propre son
            Border? panel = null;
            for (var v = src; v is not null && !ReferenceEquals(v, this); v = v.GetVisualParent())
                if (v is Border b && b.Classes.Contains("panel")) { panel = b; break; }
            if (panel is null) return;
            Sounds.PlayAnyPanel();
            if (Motion.Reduce) return;
            panel.Classes.Set("pop", true);
            DispatcherTimer.RunOnce(() => panel.Classes.Set("pop", false), TimeSpan.FromMilliseconds(120));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += (_, _) =>
        {
            foreach (var panel in this.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("panel") && !_hooked.Contains(b)).ToList())
            {
                _hooked.Add(panel);
            }
        };
        CardOfDayPanel.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = new Avalonia.Animation.Easings.BackEaseOut() }, new Avalonia.Animation.BoxShadowsTransition { Property = Border.BoxShadowProperty, Duration = TimeSpan.FromMilliseconds(250) } };
        Glow();
        ThemeManager.Changed += Glow;
        DetachedFromVisualTree += (_, _) => ThemeManager.Changed -= Glow;
        AttachedToVisualTree += (_, _) => { ThemeManager.Changed -= Glow; ThemeManager.Changed += Glow; Glow(); };
        TipTrack.Children.Add(_tip);
        TipViewport.PointerEntered += (_, _) => _paused = true;
        TipViewport.PointerExited += (_, _) => _paused = false;
        // Bords estompés (comme les listes qui défilent) : le texte apparaît et disparaît en douceur.
        TipViewport.SizeChanged += (_, e) =>
        {
            var f = e.NewSize.Width > 60 ? 28 / e.NewSize.Width : 0.1;
            TipViewport.OpacityMask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, f), new GradientStop(Colors.Black, 1 - f), new GradientStop(Colors.Transparent, 1) },
            };
        };
        _timer.Tick += (_, _) => Step();
        DataContextChanged += (_, _) => { if (DataContext is HomeViewModel vm) Build(vm, vm.TipSegments); };
        AttachedToVisualTree += (_, _) => { _last = DateTime.UtcNow; _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private static Color Colour(TipKind kind) => kind switch
    {
        TipKind.Card => Colors.Gold,
        TipKind.Ability => Color.Parse("#FF9F5A"),
        TipKind.Talent => Color.Parse("#82E9A8"),
        TipKind.Tox => Color.Parse("#FF9AE0"),
        _ => Colors.White,
    };

    /// <summary>Une astuce, lettre par lettre (pour animer chaque lettre) ; un effet au hasard est choisi pour ce passage.</summary>
    private void Build(HomeViewModel vm, IReadOnlyList<TipSegment> segments)
    {
        _tip.Children.Clear(); _glyphs.Clear();
        _effect = (TipEffect)Random.Shared.Next(Enum.GetValues<TipEffect>().Length);
        foreach (var seg in segments)
        {
            var colour = Colour(seg.Kind);
            foreach (var ch in seg.Text)
            {
                var move = new TranslateTransform(); var scale = new ScaleTransform();
                var block = new TextBlock
                {
                    Text = ch.ToString(), FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(colour),
                    RenderTransform = new TransformGroup { Children = { scale, move } },
                };
                if (seg.IsLink)
                {
                    block.FontWeight = FontWeight.Bold;
                    block.TextDecorations = TextDecorations.Underline;
                    block.Cursor = new Cursor(StandardCursorType.Hand);
                    ToolTip.SetTip(block, "Voir dans la Bibliothèque");
                    block.PointerPressed += (_, e) => { vm.OpenTip(seg); e.Handled = true; };
                }
                _tip.Children.Add(block);
                _glyphs.Add(new Glyph(block, move, scale, colour, seg.IsLink));
            }
        }
        _tip.Measure(Size.Infinity);
        _needsStart = true;   // repart du bord droit au prochain pas
    }

    private void Step()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min((now - _last).TotalSeconds, 0.1);
        _last = now;
        var view = TipViewport.Bounds.Width;
        if (view <= 0 || _glyphs.Count == 0) return;
        var width = _tip.DesiredSize.Width;
        if (_needsStart) { _x = view; _needsStart = false; }
        if (!_paused) _x -= Speed * dt;
        // Sorti à gauche : nouvelle astuce au hasard et nouvel effet, qui revient par la droite.
        if (_x < -width && DataContext is HomeViewModel vm) { Build(vm, vm.NextTip()); return; }
        Canvas.SetLeft(_tip, _x);
        Animate((now - _start).TotalSeconds);
    }

    private void Animate(double t)
    {
        var n = _glyphs.Count;
        for (var i = 0; i < n; i++)
        {
            var g = _glyphs[i];
            double dx = 0, dy = 0, sc = 1, shine = 0;
            Color? tint = null;
            switch (_effect)
            {
                case TipEffect.Wave: dy = Math.Sin(t * 6 + i * 0.55) * 5; break;
                case TipEffect.Shine: { var p = (t * 28) % (n + 24) - 12; shine = Math.Max(0, 1 - Math.Abs(i - p) / 6); break; }
                case TipEffect.Caterpillar: dx = Math.Sin(t * 4.5 - i * 0.4) * 5; sc = 1 + 0.12 * Math.Sin(t * 4.5 - i * 0.4); break;
                case TipEffect.Rainbow: if (!g.IsLink) tint = new HsvColor(1, (t * 140 + i * 14) % 360, 0.55, 1).ToRgb(); else shine = 0.5 + 0.5 * Math.Sin(t * 5 + i * 0.3); break;
                case TipEffect.Bounce: dy = -Math.Abs(Math.Sin(t * 4 - i * 0.35)) * 8; break;
                case TipEffect.Pulse: sc = 1 + 0.3 * Math.Max(0, Math.Sin(t * 5 - i * 0.3)); break;
            }
            g.Move.X = dx; g.Move.Y = dy; g.Scale.ScaleX = g.Scale.ScaleY = sc;
            // Couleur : recalculée seulement si elle a changé (peu de niveaux), pour ne pas recréer des pinceaux à chaque image.
            var level = tint is { } c ? (c.R << 16 | c.G << 8 | c.B) : (int)Math.Round(shine * 10);
            if (level == g.Level) continue;
            g.Level = level;
            var colour = tint ?? Lerp(g.Base, Colors.White, shine);
            g.Block.Foreground = new SolidColorBrush(colour);
        }
    }

    private static Color Lerp(Color a, Color b, double k) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
}
