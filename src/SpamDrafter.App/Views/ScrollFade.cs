using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Bords estompés des listes qui défilent : le haut ne s'estompe que s'il y a du contenu au-dessus (liste déjà défilée), le bas que s'il
/// en reste en dessous. Une liste qui tient entièrement à l'écran n'a aucun effet.
/// S'applique aux ScrollViewer de classe « fade » et à ceux des ListBox de classe « grid », « decks » ou « rows ».
/// </summary>
public static class ScrollFade
{
    public static void Register()
    {
        ScrollViewer.ScrollChangedEvent.AddClassHandler<ScrollViewer>((sv, _) => Update(sv));
        Control.LoadedEvent.AddClassHandler<ScrollViewer>((sv, _) => Update(sv));
        Control.SizeChangedEvent.AddClassHandler<ScrollViewer>((sv, _) => Update(sv));
    }

    private static bool Wanted(ScrollViewer sv) =>
        sv.Classes.Contains("fade") || sv.TemplatedParent is ListBox lb && (lb.Classes.Contains("grid") || lb.Classes.Contains("decks") || lb.Classes.Contains("rows"));

    private static void Update(ScrollViewer sv)
    {
        if (!Wanted(sv)) return;
        var h = sv.Bounds.Height;
        var top = sv.Offset.Y > 0.5;
        var bottom = sv.Offset.Y < sv.Extent.Height - sv.Viewport.Height - 0.5;
        if (h < 40 || (!top && !bottom)) { if (sv.OpacityMask is not null) sv.OpacityMask = null; return; }
        var f = Math.Min(0.2, 22 / h);
        sv.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(top ? Colors.Transparent : Colors.Black, 0), new GradientStop(Colors.Black, top ? f : 0),
                new GradientStop(Colors.Black, bottom ? 1 - f : 1), new GradientStop(bottom ? Colors.Transparent : Colors.Black, 1),
            },
        };
    }
}
