using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Affiche tout son contenu sans défilement : à sa taille normale quand la place suffit, sinon rétréci juste ce qu'il faut.
/// Le contenu garde toute la largeur (il est disposé plus large puis réduit), contrairement à une Viewbox.
/// </summary>
public sealed class FitToHeight : Decorator
{
    private double _scale = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } child) return default;
        if (!double.IsFinite(availableSize.Width) || !double.IsFinite(availableSize.Height))
        {
            _scale = 1;
            child.Measure(availableSize);
            return child.DesiredSize;
        }
        // Rétrécir élargit la place disponible, ce qui change la hauteur du texte : on cherche le bon facteur par essais.
        bool Fits(double s)
        {
            child.Measure(new Size(availableSize.Width / s, double.PositiveInfinity));
            return child.DesiredSize.Height * s <= availableSize.Height + 0.5 && child.DesiredSize.Width * s <= availableSize.Width + 0.5;
        }
        if (Fits(1)) _scale = 1;
        else
        {
            double low = 0.2, high = 1;
            for (var i = 0; i < 8; i++)
            {
                var middle = (low + high) / 2;
                if (Fits(middle)) low = middle; else high = middle;
            }
            _scale = low;
        }
        Fits(_scale);
        return new Size(availableSize.Width, Math.Min(availableSize.Height, child.DesiredSize.Height * _scale));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is not { } child) return finalSize;
        child.RenderTransformOrigin = RelativePoint.TopLeft;
        child.RenderTransform = _scale < 1 ? new ScaleTransform(_scale, _scale) : null;
        child.Arrange(new Rect(0, 0, finalSize.Width / _scale, finalSize.Height / _scale));
        return finalSize;
    }
}
