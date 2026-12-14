using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>Donne à son contenu (un pin's) le même effet au survol que les cartes : il grossit avec un petit rebond et
/// s'incline selon la souris. La case reste immobile (c'est elle qui sent la souris), seul le contenu bouge.
/// Coupé par « Désactiver les animations ».</summary>
public sealed class HoverBox : Border
{
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly Rotate3DTransform _tilt = new() { Depth = 700 };
    private DispatcherTimer? _timer;
    // Mêmes mouvements que les cartes, en un peu plus marqués : un pin's est bien plus petit, 4 % ne se verraient pas.
    private const double Peak = 1.18, Rest = 1.12, Dip = 0.96, Angle = 30;

    public HoverBox()
    {
        Background = Brushes.Transparent;
        ClipToBounds = false;
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (Motion.Reduce) return;
        Animate((Peak, 180), (Rest, 140));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Motion.Reduce || Bounds.Width < 1 || Bounds.Height < 1) return;
        Prepare();
        var p = e.GetPosition(this);
        _tilt.AngleY = Math.Clamp(p.X / Bounds.Width - 0.5, -0.5, 0.5) * Angle;
        _tilt.AngleX = -Math.Clamp(p.Y / Bounds.Height - 0.5, -0.5, 0.5) * Angle;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _tilt.AngleX = 0; _tilt.AngleY = 0;
        if (Motion.Reduce) { Reset(); return; }
        Animate((Dip, 110), (1.0, 90));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Reset();
    }

    private void Prepare()
    {
        if (Child is not { } child || child.RenderTransform is TransformGroup) return;
        child.RenderTransformOrigin = RelativePoint.Center;
        child.RenderTransform = new TransformGroup { Children = { _scale, _tilt } };
    }

    private void Animate(params (double To, double Ms)[] stages)
    {
        Prepare();
        _timer?.Stop();
        var from = _scale.ScaleX;
        var start = DateTime.UtcNow;
        var timer = _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += (_, _) =>
        {
            var ms = (DateTime.UtcNow - start).TotalMilliseconds;
            double done = 0, previous = from;
            foreach (var (to, duration) in stages)
            {
                if (ms < done + duration)
                {
                    var t = (ms - done) / duration;
                    SetScale(previous + (to - previous) * (1 - Math.Pow(1 - t, 3)));
                    return;
                }
                done += duration; previous = to;
            }
            timer.Stop();
            SetScale(previous);
        };
        timer.Start();
    }

    private void SetScale(double k) { _scale.ScaleX = k; _scale.ScaleY = k; }

    private void Reset()
    {
        _timer?.Stop();
        SetScale(1);
        _tilt.AngleX = 0; _tilt.AngleY = 0;
    }
}
