namespace SpamDrafter.Core.Overlay;

/// <summary>Rectangle en pixels d'écran.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height);

/// <summary>Calculs du logo flottant posé sur le jeu : place, taille et étirement. Aucun appel à Windows ici.</summary>
public static class OverlayMath
{
    /// <summary>Taille réglée par le joueur : 1 = 100 %, de 50 % à 200 %.</summary>
    public const double MinScale = 0.5, DefaultScale = 1, MaxScale = 2;
    /// <summary>Place par défaut : en bas à droite, juste avant la barre des amis du jeu.</summary>
    public const double DefaultX = 0.947, DefaultY = 0.98;
    /// <summary>Côté du logo à 100 % dans une fenêtre de jeu de 1919 × 1079 (plein écran) ; il suit ensuite la taille de la fenêtre.</summary>
    private const double BaseSize = 124, BaseWidth = 1919, BaseHeight = 1079;

    /// <summary>Côté du logo, en pixels, pour cette fenêtre de jeu et ce réglage.</summary>
    public static int Size(ScreenRect game, double scale) => (int)Math.Round(
        BaseSize * Math.Min(game.Width / BaseWidth, game.Height / BaseHeight)
        * (double.IsFinite(scale) ? Math.Clamp(scale, MinScale, MaxScale) : DefaultScale));

    /// <summary>Réglage qui correspond à un logo de ce côté.</summary>
    public static double ScaleOf(ScreenRect game, int size) =>
        Size(game, DefaultScale) is > 0 and var full ? Math.Clamp(size / (double)full, MinScale, MaxScale) : DefaultScale;

    /// <summary>Place du logo à partir de sa position retenue (0 à 1 dans la fenêtre du jeu) : il reste toujours dedans.</summary>
    public static ScreenRect Place(ScreenRect game, int size, double fx, double fy) => new(
        game.X + (int)Math.Round(Math.Clamp(fx, 0, 1) * Math.Max(0, game.Width - size)),
        game.Y + (int)Math.Round(Math.Clamp(fy, 0, 1) * Math.Max(0, game.Height - size)),
        size, size);

    /// <summary>Position retenue d'un logo posé en (x, y).</summary>
    public static (double Fx, double Fy) Fraction(ScreenRect game, int size, int x, int y) => (
        game.Width > size ? Math.Clamp((x - game.X) / (double)(game.Width - size), 0, 1) : 0,
        game.Height > size ? Math.Clamp((y - game.Y) / (double)(game.Height - size), 0, 1) : 0);

    /// <summary>
    /// Étirement par un bord, carré conservé. <paramref name="edgeX"/> et <paramref name="edgeY"/> : -1 (gauche, haut),
    /// 0 (pas ce côté) ou 1 (droite, bas). Le bord opposé ne bouge pas.
    /// </summary>
    public static ScreenRect Resize(ScreenRect start, int edgeX, int edgeY, int dx, int dy, int min, int max)
    {
        int growX = edgeX * dx, growY = edgeY * dy;
        var grow = edgeX == 0 ? growY : edgeY == 0 ? growX : Math.Abs(growX) > Math.Abs(growY) ? growX : growY;
        var size = Math.Clamp(start.Width + grow, min, max);
        return new(edgeX < 0 ? start.X + start.Width - size : start.X, edgeY < 0 ? start.Y + start.Height - size : start.Y, size, size);
    }
}
