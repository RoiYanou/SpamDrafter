using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.Views;

/// <summary>Tous les cosmétiques de SpamDrafter, obtenus ou non : une vitrine de contrôle, ouverte par les seuls testeurs.</summary>
public sealed class GalleryView : UserControl
{
    private static readonly string[] Rainbow = ["#FF5C5C", "#FFB340", "#FFE84D", "#5BE37D", "#4FC3F7", "#B28DFF", "#FF5C5C"];

    /// <param name="card">Carte servant d'exemple pour les contours.</param>
    public GalleryView(string? card)
    {
        var page = new StackPanel { Spacing = 18, Margin = new Thickness(22) };
        Section(page, "Contours d'image de profil",
            Tile("Classique", Avatar(Brush.Parse("#FFD84D"), 3)),
            Tile("Multicolore (Discord)", Avatar(Conic(), 6)));

        var picture = CardPictures.Provider?.Invoke(card);
        Section(page, "Contour de carte multicolore (Discord, réglable dans « Paramètres »)",
            Tile("Multicolore", new Border
            {
                Padding = new Thickness(5), CornerRadius = new CornerRadius(10), Background = Conic(),
                Child = new Image { Source = picture, Width = 100, Height = 138, Stretch = Stretch.UniformToFill },
            }));

        Section(page, "Contours de maîtrise des cartes",
            Enumerable.Range(1, Mastery.Frames).Select(i =>
            {
                var level = i * Mastery.FrameStep;
                return Tile(new[] { "Bronze", "Argent", "Or", "Cristal", "Céleste", "Légende" }[i - 1], new MasteryFrame { Picture = picture, Level = level, Width = 110, Height = 146 });
            }).ToArray());

        Section(page, "Bannières", Tile("Classique", Banner(false)), Tile("Élémentaire", Banner(true)));
        Section(page, "Vitrines de pin's", Tile("Sobre", Showcase()));

        var titles = new WrapPanel();
        foreach (var t in Cosmetics.All.Where(c => c.Category == Cosmetics.Title))
        {
            var chip = new Border
            {
                Background = Brush.Parse("#26000000"), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 6, 6),
                Child = new TextBlock { Text = t.Name, FontStyle = FontStyle.Italic, FontSize = 12 },
            };
            ToolTip.SetTip(chip, "Obtention : " + t.Unlock);
            titles.Children.Add(chip);
        }
        page.Children.Add(Heading($"Titres ({titles.Children.Count})"));
        page.Children.Add(titles);
        Content = new ScrollViewer { Content = page };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Brush.Parse("#FFD84D") };

    private static void Section(StackPanel page, string name, params Control[] tiles)
    {
        page.Children.Add(Heading(name));
        var row = new WrapPanel();
        foreach (var t in tiles) row.Children.Add(t);
        page.Children.Add(row);
    }

    private static Control Tile(string name, Control what) => new StackPanel
    {
        Spacing = 6, Margin = new Thickness(0, 0, 18, 6),
        Children = { what, new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center } },
    };

    private static IBrush Conic()
    {
        var brush = new ConicGradientBrush { Center = RelativePoint.Center };
        for (var i = 0; i < Rainbow.Length; i++) brush.GradientStops.Add(new GradientStop(Color.Parse(Rainbow[i]), (double)i / (Rainbow.Length - 1)));
        return brush;
    }

    private static Control Avatar(IBrush ring, double thickness) => new Ellipse
    {
        Width = 90, Height = 90, Fill = Brush.Parse("#2A1E4F"), Stroke = ring, StrokeThickness = thickness, HorizontalAlignment = HorizontalAlignment.Center,
    };

    private static Control Banner(bool elemental)
    {
        var b = new Border { Width = 320, Height = 90 };
        b.Classes.Add("banniere");
        if (elemental) b.Classes.Add("elementaire");
        return b;
    }

    private static Control Showcase()
    {
        var holes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(18, 14) };
        for (var i = 0; i < 3; i++)
        {
            var hole = new Ellipse { Width = 62, Height = 62 };
            hole.Classes.Add("creux");
            holes.Children.Add(hole);
        }
        var b = new Border { Child = new Panel { Children = { holes } } };
        b.Classes.Add("vitrine");
        return b;
    }
}
