using SpamDrafter.Core.Overlay;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class DuelSpotTests
{
    [Fact]
    public void Place_mesuree_sur_la_capture_1919_x_1000()
    {
        var game = new ScreenRect(0, 0, 1919, 1000);
        // Plateau : image x 1189..1264, y 41..117 (76 px) ; bande 11 px + halo 10 px autour.
        var board = DuelSpot.Of(game, DuelPhase.Board);
        Assert.Equal(new ScreenRect(1178, 30, 98, 98), board.Rect);
        Assert.Equal((3, 8), (board.Margin, board.Band));
        // Chargement : image x 1171..1638, y 135..601 ; bande 24 px + halo 20 px.
        var load = DuelSpot.Of(game, DuelPhase.Loading);
        Assert.Equal(new ScreenRect(1150, 114, 510, 510), load.Rect);
        Assert.Equal((5, 16, 0), (load.Margin, load.Band, load.Radius));
    }

    [Fact]
    public void Le_contour_suit_la_fenetre_du_jeu()
    {
        var moved = DuelSpot.Of(new ScreenRect(100, 50, 1919, 1000), DuelPhase.Board).Rect;
        Assert.Equal(new ScreenRect(1278, 80, 98, 98), moved);
        var half = DuelSpot.Of(new ScreenRect(0, 0, 960, 500), DuelPhase.Board).Rect;
        Assert.Equal(50, half.Width);
    }

    [Fact]
    public void Image_du_joueur_symetrique_de_celle_de_l_adversaire_au_chargement()
    {
        var game = new ScreenRect(0, 0, 1919, 1000);
        var mine = DuelSpot.Of(game, DuelPhase.Loading, mine: true);
        var opp = DuelSpot.Of(game, DuelPhase.Loading);
        // les deux images sont à égale distance du centre de l'écran
        Assert.InRange((mine.Rect.X + mine.Rect.Width / 2.0) + (opp.Rect.X + opp.Rect.Width / 2.0), 1917, 1921);
        var board = DuelSpot.Of(game, DuelPhase.Board, mine: true);
        Assert.Equal(new ScreenRect(1181 - 11, 868 - 11, 87 + 22, 87 + 22), board.Rect);
    }
}
