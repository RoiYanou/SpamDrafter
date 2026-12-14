using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace SpamDrafter.App.Views;

/// <summary>
/// Aide commune des menus qui s'ouvrent par-dessus l'interface (fenêtres flottantes) : elles ne sont pas dans la transformation qui agrandit
/// l'interface (réglage « Taille de l'interface »), donc on leur applique la même échelle ; leur fond reprend celui du thème, rendu translucide.
/// </summary>
public static class OverlayMenu
{
    /// <summary>Échelle réellement affichée du contrôle (1,3 si l'interface est agrandie à 130 %).</summary>
    public static double ScaleOf(Visual v)
    {
        if (TopLevel.GetTopLevel(v) is not { } top || v.TransformToVisual(top) is not { } m) return 1;
        var s = Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12);
        return s < 0.5 ? 1 : s;
    }

    /// <summary>Cadre du menu : fond du thème à environ 88 % d'opacité, bord du thème.</summary>
    public static void StyleFrame(Control host, Border frame, byte opacity = 0xE0)
    {
        if (host.TryFindResource("BrushPanelSolid", host.ActualThemeVariant, out var res) && res is ISolidColorBrush p)
            frame.Background = new SolidColorBrush(Color.FromArgb(opacity, p.Color.R, p.Color.G, p.Color.B));
        if (host.TryFindResource("BrushControlBorder", host.ActualThemeVariant, out var edge) && edge is IBrush e) frame.BorderBrush = e;
    }

    /// <summary>
    /// Menu ouvert « sans bloquer » : il n'est plus fermé par le mécanisme habituel (qui avale le clic et coupe les effets de survol de tout
    /// le reste). À la place, le premier clic en dehors du menu (hors du bouton <paramref name="owner"/>, qui sert à le refermer) le ferme
    /// ET agit normalement ; Échap le ferme aussi. Le survol continue de fonctionner partout.
    /// </summary>
    public static void FreeOutside(Avalonia.Controls.Primitives.Popup popup, Visual owner, Action close)
    {
        popup.IsLightDismissEnabled = false;
        if (TopLevel.GetTopLevel(owner) is not { } top) return;
        void Press(object? s, Avalonia.Input.PointerPressedEventArgs e)
        {
            if (e.Source is Visual v)
            {
                if (ReferenceEquals(v, owner) || owner.IsVisualAncestorOf(v)) return;
                // Un clic DANS le menu (les menus sont dessinés dans la fenêtre, par-dessus) ne le ferme pas.
                if (popup.Child is Visual child && (ReferenceEquals(v, child) || child.IsVisualAncestorOf(v))) return;
                if (TopLevel.GetTopLevel(v) is Avalonia.Controls.Primitives.PopupRoot) return;
                // Liste déroulante ouverte depuis le menu : elle est elle aussi dessinée dans la fenêtre.
                if (v.GetVisualAncestors().Any(x => x is Avalonia.Controls.Primitives.OverlayPopupHost)) return;
            }
            close();
        }
        void Key(object? s, Avalonia.Input.KeyEventArgs e) { if (e.Key == Avalonia.Input.Key.Escape) close(); }
        top.AddHandler(InputElement.PointerPressedEvent, Press, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.KeyDownEvent, Key, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        void Done(object? s, EventArgs e)
        {
            popup.Closed -= Done;
            top.RemoveHandler(InputElement.PointerPressedEvent, Press);
            top.RemoveHandler(InputElement.KeyDownEvent, Key);
        }
        popup.Closed += Done;
    }

    /// <summary>Met le menu à l'échelle de l'interface et à la largeur de l'élément sous lequel (ou au-dessus duquel) il s'ouvre.</summary>
    public static void Fit(Control target, LayoutTransformControl scaleBox, Control frame, double minWidth = double.NaN)
    {
        var s = ScaleOf(target);
        scaleBox.LayoutTransform = new ScaleTransform(s, s);
        frame.Width = double.IsNaN(minWidth) ? target.Bounds.Width : Math.Max(target.Bounds.Width, minWidth);
        // Jamais plus haut que la place libre au-dessus ou au-dessous du bouton (petite fenêtre) : le contenu défile.
        if (TopLevel.GetTopLevel(target) is { } top && target.TransformToVisual(top) is { } m)
        {
            var area = new Rect(target.Bounds.Size).TransformToAABB(m);
            var free = Math.Max(top.ClientSize.Height - area.Bottom, area.Top) - 12;
            frame.MaxHeight = Math.Max(160, free / s);
        }
    }
}
