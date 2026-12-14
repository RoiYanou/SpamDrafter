using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Le bandeau de profil, toujours sur une seule ligne : le premier élément à gauche, le second au milieu de la place qui reste.
/// Si la fenêtre est trop étroite, les deux rétrécissent ensemble.
/// </summary>
public sealed class BannerLine : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        var scale = Scale(availableSize.Width, width);
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : width, height * scale);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 2) return base.ArrangeOverride(finalSize);
        var (main, side) = (Children[0], Children[1]);
        var scale = Scale(finalSize.Width, main.DesiredSize.Width + side.DesiredSize.Width);
        Place(main, 0);
        var used = main.DesiredSize.Width * scale;
        Place(side, used + Math.Max(0, finalSize.Width - used - side.DesiredSize.Width * scale) / 2);
        return finalSize;

        void Place(Control child, double x)
        {
            child.RenderTransformOrigin = RelativePoint.TopLeft;
            child.RenderTransform = new ScaleTransform(scale, scale);
            var y = Math.Max(0, (finalSize.Height - child.DesiredSize.Height * scale) / 2);
            child.Arrange(new Rect(new Point(x, y), child.DesiredSize));
        }
    }

    private static double Scale(double available, double needed) =>
        double.IsFinite(available) && needed > available && needed > 0 ? available / needed : 1;
}
