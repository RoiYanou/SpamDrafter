using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Une pastille ronde avec un nombre, centré d'après le dessin de ses chiffres (et non d'après la ligne de texte, qui le décale
/// selon la police).
/// </summary>
public sealed class CountBadge : Control
{
    public static readonly StyledProperty<object?> TextProperty = AvaloniaProperty.Register<CountBadge, object?>(nameof(Text));
    static CountBadge() => AffectsRender<CountBadge>(TextProperty);
    public object? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#FF3D81"));

    public override void Render(DrawingContext context)
    {
        var radius = Math.Min(Bounds.Width, Bounds.Height) / 2;
        // Pas encore de place (premier affichage) : rien à dessiner, et un texte de taille nulle ferait planter l'application.
        if (radius < 1) return;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        context.DrawEllipse(Fill, null, center, radius, radius);
        var text = new FormattedText(Text?.ToString() ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), radius * 1.15, Brushes.White);
        if (text.BuildGeometry(default) is not { } shape) return;
        var box = shape.Bounds;
        using (context.PushTransform(Matrix.CreateTranslation(center.X - box.Center.X, center.Y - box.Center.Y)))
            context.DrawGeometry(Brushes.White, null, shape);
    }
}
