using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>Petit rebond d'un élément qu'on vient de choisir : il se tasse, grossit un peu, puis retrouve sa taille (« Désactiver les animations » le coupe).</summary>
public static class Bounce
{
    public static void Run(Control control)
    {
        if (Motion.Reduce) return;
        var scale = new ScaleTransform();
        control.RenderTransform = scale;
        var start = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            var t = (DateTime.UtcNow - start).TotalMilliseconds / 380;
            if (t >= 1) { timer.Stop(); control.RenderTransform = null; return; }
            scale.ScaleX = scale.ScaleY = 1 - 0.14 * Math.Sin(t * Math.PI * 3) * (1 - t);
        };
        timer.Start();
    }
}
