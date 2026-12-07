using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Le « ✕ » des boutons de fermeture et de suppression, dessiné (deux traits aux bouts arrondis) au lieu d'être écrit : un caractère se centre
/// selon les marges de sa police, un dessin carré se centre exactement. Taille et couleur suivent celles du texte du bouton (police et
/// premier plan hérités), donc survol et appui changent sa couleur comme avant.
/// </summary>
public sealed class CrossMark : Control
{
    static CrossMark()
    {
        AffectsMeasure<CrossMark>(TextElement.FontSizeProperty);
        AffectsRender<CrossMark>(TextElement.ForegroundProperty, TextElement.FontWeightProperty);
    }

    public CrossMark()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
    }

    private double Side => Math.Max(7, TextElement.GetFontSize(this) * 0.72);

    protected override Size MeasureOverride(Size availableSize) => new(Side, Side);

    public override void Render(DrawingContext context)
    {
        var side = Side;
        var thickness = Math.Max(1.6, side / 5);
        var brush = TextElement.GetForeground(this) ?? Brushes.White;
        var pen = new Pen(brush, thickness, lineCap: PenLineCap.Round);
        var inset = thickness / 2;
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var half = side / 2 - inset;
        context.DrawLine(pen, new Point(centre.X - half, centre.Y - half), new Point(centre.X + half, centre.Y + half));
        context.DrawLine(pen, new Point(centre.X + half, centre.Y - half), new Point(centre.X - half, centre.Y + half));
    }
}
