using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Une illustration fixe (voir <see cref="IconSet"/>). <see cref="Glyph"/> accepte un nom d'icône (« corbeille ») ou un ancien émoji (« 🗑 »),
/// pour que les décors de deck et les collections déjà enregistrés s'affichent avec le même dessin chez tout le monde.
/// Un texte qui n'est pas une icône connue est écrit tel quel, centré.
/// </summary>
public sealed class Ico : Control
{
    public static readonly StyledProperty<string?> GlyphProperty = AvaloniaProperty.Register<Ico, string?>(nameof(Glyph));
    /// <summary>Couleur des symboles qui suivent le texte ; héritée de ce qui entoure l'icône.</summary>
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextBlock.ForegroundProperty.AddOwner<Ico>();
    static Ico() { AffectsRender<Ico>(GlyphProperty, ForegroundProperty); AffectsMeasure<Ico>(GlyphProperty); }

    public string? Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public Ico() { VerticalAlignment = VerticalAlignment.Center; }

    protected override Size MeasureOverride(Size availableSize) => new(16, 16);

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;
        var key = IconSet.Resolve(Glyph);
        if (key is null) { DrawText(context, side); return; }
        Draw(context, key, new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side), Foreground ?? Brushes.White);
    }

    /// <summary>Dessine une icône dans un carré (pour les contrôles qui se peignent eux-mêmes).</summary>
    public static void Draw(DrawingContext context, string key, Rect box, IBrush current)
    {
        var s = box.Width / 24.0;
        using (context.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(box.X, box.Y)))
        {
            foreach (var it in IconSet.Get(key))
            {
                var fill = it.FillCurrent ? current : it.Fill;
                var pen = it.StrokeCurrent && it.Pen is { } p ? new Pen(current, p.Thickness, lineCap: p.LineCap, lineJoin: p.LineJoin) : it.Pen;
                if (it.Rotate is { } r)
                {
                    using (context.PushTransform(Matrix.CreateTranslation(-r.X, -r.Y) * Matrix.CreateRotation(r.A * Math.PI / 180) * Matrix.CreateTranslation(r.X, r.Y)))
                        context.DrawGeometry(fill, pen, it.Shape);
                }
                else context.DrawGeometry(fill, pen, it.Shape);
            }
        }
    }

    private void DrawText(DrawingContext context, double side)
    {
        var text = IconSet.Clean(Glyph);
        if (text.Length == 0) return;
        var f = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, side * 0.8, Brushes.White);
        context.DrawText(f, new Point((Bounds.Width - f.Width) / 2, (Bounds.Height - f.Height) / 2));
    }
}

/// <summary>
/// Un <see cref="TextBlock"/> dont le texte (<see cref="Label"/>) peut contenir d'anciens émoji ou symboles (« 📁 Dossier », « +500 ✦ ») :
/// chacun devient l'illustration fixe correspondante. Le texte garde une place vide à cet endroit et l'icône y est peinte : aucun
/// contrôle enfant, donc l'habillage, le retour à la ligne et les couleurs restent ceux d'un TextBlock ordinaire.
/// </summary>
public sealed class IcoLabel : TextBlock
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<IcoLabel, string?>(nameof(Label));
    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    private IReadOnlyList<(int Index, string Key)> _icons = [];

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != LabelProperty) return;
        var (text, icons) = IconSet.Reserve(Label);
        _icons = icons;
        Text = text;
        InvalidateVisual();
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        base.RenderTextLayout(context, origin);
        foreach (var (index, key) in _icons)
        {
            var at = TextLayout.HitTestTextPosition(index);
            var side = FontSize * 1.1;
            Ico.Draw(context, key, new Rect(origin.X + at.X + (FontSize - side) / 2, origin.Y + at.Y + (at.Height - side) / 2, side, side), Foreground ?? Brushes.White);
        }
    }
}
