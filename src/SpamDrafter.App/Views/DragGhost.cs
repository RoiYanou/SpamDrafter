using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace SpamDrafter.App.Views;

/// <summary>
/// Carte qui suit le curseur pendant un glisser-déposer : la carte, bien opaque, posée par-dessus tout (couche de superposition de la
/// fenêtre), centrée sous la souris, sans jamais intercepter les clics. C'est la carte restée à sa place d'origine qui devient fantomatique.
/// </summary>
public static class DragGhost
{
    private static ContentControl? _ghost;
    private static OverlayLayer? _layer;

    public static bool IsShown => _ghost is not null;

    /// <summary>Affiche la carte <paramref name="card"/> (une <see cref="ViewModels.CardItem"/>) à la taille <paramref name="size"/>, sous le curseur.</summary>
    public static void Show(Visual host, object card, Size size, PointerEventArgs e)
    {
        Hide();
        if (OverlayLayer.GetOverlayLayer(host) is not { } layer) return;
        Application.Current!.TryFindResource("CardThumbFlat", out var template);
        _ghost = new ContentControl
        {
            Content = card,
            ContentTemplate = template as Avalonia.Controls.Templates.IDataTemplate,
            Width = size.Width,
            Height = size.Height,
            IsHitTestVisible = false,
            ZIndex = 10_000,
        };
        _layer = layer;
        layer.Children.Add(_ghost);
        Move(e);
    }

    /// <summary>Suit le curseur : la carte est centrée sur la souris.</summary>
    public static void Move(PointerEventArgs e)
    {
        if (_ghost is null || _layer is null) return;
        var p = e.GetPosition(_layer);
        Canvas.SetLeft(_ghost, p.X - _ghost.Width / 2);
        Canvas.SetTop(_ghost, p.Y - _ghost.Height / 2);
    }

    public static void Hide()
    {
        if (_ghost is not null) _layer?.Children.Remove(_ghost);
        _ghost = null; _layer = null;
    }
}
