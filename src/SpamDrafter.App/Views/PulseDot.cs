using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>
/// Point rouge de notification avec une onde qui part de son centre. Tout est dessiné à l'intérieur de sa taille (rien n'est
/// coupé) ; sans onde quand les animations sont désactivées.
/// </summary>
public sealed class PulseDot : Control
{
    private const double Dot = 5.5, Wave = 12.5, Period = 1.3;
    private static readonly Color Red = Color.Parse("#FF4D5E");
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };

    public PulseDot()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => { if (IsEffectivelyVisible) InvalidateVisual(); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _timer.Start(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _timer.Stop(); }

    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (TopLevel.GetTopLevel(this) is not Window w || !w.Classes.Contains("reduce"))
        {
            var t = _clock.Elapsed.TotalSeconds % Period / Period;
            var radius = Dot + (Wave - Dot) * t;
            context.DrawEllipse(new SolidColorBrush(Red, 0.6 * (1 - t)), null, center, radius, radius);
        }
        context.DrawEllipse(new SolidColorBrush(Red), new Pen(Brushes.White, 1.5), center, Dot, Dot);
    }
}
