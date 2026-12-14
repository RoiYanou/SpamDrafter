namespace SpamDrafter.Core.Overlay;

/// <summary>
/// Où poser le cadre. <see cref="Rect"/> : la fenêtre entière (pixels d'écran), qui comprend un petit débord (<see cref="Margin"/>) et la
/// bande du cadre (<see cref="Band"/>) autour de l'image ; <see cref="Radius"/> : arrondi des angles de l'image. Tout en pixels.
/// </summary>
public readonly record struct DuelPlace(ScreenRect Rect, int Margin, int Band, int Radius);

/// <summary>
/// Où se trouve l'image de profil d'un joueur dans la fenêtre du jeu pendant un duel. Mesuré sur des captures du jeu (1919 × 1000 et 1919 × 1079
/// avec bandes noires, le 11/12/2026) et exprimé en fractions de la hauteur de la zone dessinée, à partir de son centre en largeur et de son haut.
/// Le bord intérieur du cadre touche l'image ; la bande est plus épaisse sur le grand écran de chargement.
/// 🟡 L'image du joueur (résumé, chargement) est déduite par symétrie avec celle de l'adversaire ; celle du plateau est mesurée.
/// </summary>
public static class DuelSpot
{
    private readonly record struct Spec(double Left, double Top, double Side, double Band, double Margin, double Radius);

    // Adversaire. Plateau : image de x 1189 à 1264 et y 41 à 117 (76 px). Chargement : x 1171 à 1638, y 135 à 601 (bordure blanche comprise).
    // Résumé : x 1036 à 1125, y 358 à 447 (à l'œil, ±2 px).
    private static readonly Spec OpponentBoard = new((1189 - 959.5) / 1000, 0.041, 0.076, 0.008, 0.003, 0.007);
    private static readonly Spec OpponentLoading = new((1171 - 959.5) / 1000, 0.135, 0.468, 0.016, 0.005, 0.0);
    private static readonly Spec OpponentSummary = new((1036 - 959.5) / 1000, 0.358, 0.089, 0.008, 0.003, 0.0);

    // Joueur. Plateau (en bas) : image de x 1181 à 1268 et y 868 à 953 (87 px). Chargement et résumé : symétriques de l'adversaire.
    private static readonly Spec MineBoard = new((1181 - 959.5) / 1000, 0.868, 0.087, 0.008, 0.003, 0.007);
    private static readonly Spec MineLoading = new(-(1171 + 468 - 959.5) / 1000, 0.135, 0.468, 0.016, 0.005, 0.0);
    private static readonly Spec MineSummary = new(-(1036 + 89 - 959.5) / 1000, 0.358, 0.089, 0.008, 0.003, 0.0);

    public static DuelPlace Of(ScreenRect game, DuelPhase phase, bool mine = false)
    {
        var sp = phase switch
        {
            DuelPhase.Board => mine ? MineBoard : OpponentBoard,
            DuelPhase.Summary => mine ? MineSummary : OpponentSummary,
            _ => mine ? MineLoading : OpponentLoading,
        };
        var h = game.Height;
        int Px(double f) => (int)Math.Round(h * f);
        int band = Math.Max(3, Px(sp.Band)), margin = Math.Max(2, Px(sp.Margin)), side = Math.Max(16, Px(sp.Side)), edge = band + margin;
        var x = (int)Math.Round(game.X + game.Width / 2.0 + h * sp.Left) - edge;
        var y = game.Y + Px(sp.Top) - edge;
        return new(new(x, y, side + 2 * edge, side + 2 * edge), margin, band, Px(sp.Radius));
    }
}
