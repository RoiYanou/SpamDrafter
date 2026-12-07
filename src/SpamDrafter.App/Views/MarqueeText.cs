using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>
/// Texte sur une ligne qui ne déborde jamais : trop long, il finit par « … » ; au survol de la souris il défile pour se lire en entier,
/// puis revient au début quand la souris part.
/// </summary>
public sealed class MarqueeText : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<MarqueeText, string?>(nameof(Text));
    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<MarqueeText>();
    public static readonly StyledProperty<FontWeight> FontWeightProperty = TextElement.FontWeightProperty.AddOwner<MarqueeText>();
    public static readonly StyledProperty<FontStyle> FontStyleProperty = TextElement.FontStyleProperty.AddOwner<MarqueeText>();
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<MarqueeText>();
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<MarqueeText>();

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public FontStyle FontStyle { get => GetValue(FontStyleProperty); set => SetValue(FontStyleProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    private readonly TextBlock _tb = new() { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.None, VerticalAlignment = VerticalAlignment.Center };
    private DispatcherTimer? _timer;
    private bool _scrolling;
    private double _offset, _overflow;
    private int _phase;     // 0 attente au début, 1 défile vers la fin, 2 attente à la fin, 3 revient
    private int _wait;
    private double _w;

    public MarqueeText()
    {
        ClipToBounds = true;
        VisualChildren.Add(_tb);
        LogicalChildren.Add(_tb);
        PointerEntered += (_, _) => Start();
        PointerExited += (_, _) => Stop();
        DetachedFromVisualTree += (_, _) => Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) { _tb.Text = Text; InvalidateMeasure(); }
        else if (change.Property == FontSizeProperty) { _tb.FontSize = FontSize; InvalidateMeasure(); }
        else if (change.Property == FontWeightProperty) { _tb.FontWeight = FontWeight; InvalidateMeasure(); }
        else if (change.Property == FontStyleProperty) { _tb.FontStyle = FontStyle; InvalidateMeasure(); }
        else if (change.Property == FontFamilyProperty) { _tb.FontFamily = FontFamily; InvalidateMeasure(); }
        else if (change.Property == ForegroundProperty && Foreground is { } f) _tb.Foreground = f;
    }

    /// <summary>Un fond transparent rend toute la zone sensible à la souris (sinon le survol ne marche que sur les lettres).</summary>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _tb.TextTrimming = TextTrimming.None;
        _tb.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var natural = _tb.DesiredSize;
        var width = double.IsInfinity(availableSize.Width) ? natural.Width : Math.Min(natural.Width, availableSize.Width);
        // Un peu de marge pour que la fin d'un texte en italique ou gras ne soit pas rognée.
        return new Size(width, natural.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _tb.Measure(new Size(double.PositiveInfinity, finalSize.Height));
        var natural = _tb.DesiredSize.Width;
        _overflow = Math.Max(0, natural - finalSize.Width);
        _w = finalSize.Width;
        if (!_scrolling) _offset = 0;
        // Pas de « … » : le texte trop long est coupé par un fondu sur son bord, et défile au survol.
        _tb.Arrange(new Rect(-_offset, 0, Math.Max(natural, finalSize.Width), finalSize.Height));
        UpdateFade();
        return finalSize;
    }

    private void Start()
    {
        if (_scrolling) return;
        _tb.Measure(new Size(double.PositiveInfinity, Bounds.Height));
        if (_tb.DesiredSize.Width <= Bounds.Width + 1) return;
        _scrolling = true; _offset = 0; _phase = 0; _wait = 12; UpdateFade();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => Step();
        _timer.Start();
        InvalidateArrange();
    }

    private void Step()
    {
        const double speed = 2.5;   // pixels par tick (≈ 80 px/s)
        switch (_phase)
        {
            case 0: if (--_wait <= 0) _phase = 1; break;
            case 1: _offset += speed; if (_offset >= _overflow + 4) { _offset = _overflow + 4; _phase = 2; _wait = 25; } break;
            case 2: if (--_wait <= 0) _phase = 3; break;
            case 3: _offset -= speed * 3; if (_offset <= 0) { _offset = 0; _phase = 0; _wait = 15; } break;
        }
        UpdateFade();
        InvalidateArrange();
    }

    /// <summary>Bords estompés pendant le défilement (comme les listes qui défilent) : à gauche si le début est caché, à droite si la fin l'est.</summary>
    private void UpdateFade()
    {
        if (_w < 30 || _overflow < 1) { if (OpacityMask is not null) OpacityMask = null; return; }
        var f = Math.Min(0.4, 14 / _w);
        var left = _offset > 0.5; var right = _offset < _overflow - 0.5;
        OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(left ? Colors.Transparent : Colors.Black, 0), new GradientStop(Colors.Black, left ? f : 0),
                new GradientStop(Colors.Black, right ? 1 - f : 1), new GradientStop(right ? Colors.Transparent : Colors.Black, 1),
            },
        };
    }

    private void Stop()
    {
        if (_timer is not null) { _timer.Stop(); _timer = null; }
        if (!_scrolling) return;
        _scrolling = false; _offset = 0;
        InvalidateMeasure(); InvalidateArrange();
    }
}
