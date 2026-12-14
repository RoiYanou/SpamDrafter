using SpamDrafter.Core.Overlay;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class LetterboxTests
{
    private static byte[] Line(int length, int from, int to, int darkAt = -1)
    {
        var b = new byte[length * 4];
        for (var p = from; p <= to; p++) { b[p * 4] = 120; b[p * 4 + 1] = 60; b[p * 4 + 2] = 200; }
        if (darkAt >= 0) b[darkAt * 4] = b[darkAt * 4 + 1] = b[darkAt * 4 + 2] = 0;
        return b;
    }

    [Fact]
    public void Bandes_noires_tout_autour_comme_sur_la_capture_1919_x_1079()
    {
        var client = new ScreenRect(0, 0, 1919, 1079);
        var row = Letterbox.Span(Line(1919, 96, 1822), 1919);
        var col = Letterbox.Span(Line(1079, 53, 1025), 1079);
        var content = Letterbox.Content(client, [row, row, row, row, row], [col, col, col, col, col]);
        Assert.Equal(new ScreenRect(96, 53, 1727, 973), content);
        // l'image de l'adversaire au chargement : x 1165, y 184, 455 px (mesuré)
        var place = DuelSpot.Of(content!.Value, DuelPhase.Loading);
        var image = place.Rect.Width - 2 * (place.Margin + place.Band);
        Assert.InRange(place.Rect.X + place.Margin + place.Band, 1163, 1167);
        Assert.InRange(place.Rect.Y + place.Margin + place.Band, 182, 186);
        Assert.InRange(image, 453, 457);
    }

    [Fact]
    public void Sans_bande_la_zone_est_toute_la_fenetre()
    {
        var client = new ScreenRect(10, 20, 1919, 1000);
        var row = Letterbox.Span(Line(1919, 0, 1918, darkAt: 500), 1919);
        var col = Letterbox.Span(Line(1000, 0, 999), 1000);
        Assert.Equal(client, Letterbox.Content(client, [row, row, row], [col, col, col]));
    }

    [Fact]
    public void Logo_pose_dans_une_bande_ne_trompe_pas_la_mesure()
    {
        var client = new ScreenRect(0, 0, 1919, 1079);
        var row = Letterbox.Span(Line(1919, 96, 1822), 1919);
        var withLogo = Letterbox.Span(Line(1919, 96, 1880), 1919);
        var col = Letterbox.Span(Line(1079, 53, 1025), 1079);
        Assert.Equal(new ScreenRect(96, 53, 1727, 973), Letterbox.Content(client, [row, withLogo, row, row, row], [col, col, col, col, col]));
    }

    [Fact]
    public void Ecran_noir_ou_bandes_inegales_pas_de_conclusion()
    {
        var client = new ScreenRect(0, 0, 1919, 1079);
        var col = Letterbox.Span(Line(1079, 53, 1025), 1079);
        Assert.Null(Letterbox.Content(client, [null, null, null], [col, col, col]));
        var uneven = Letterbox.Span(Line(1919, 300, 1822), 1919);
        Assert.Null(Letterbox.Content(client, [uneven, uneven, uneven], [col, col, col]));
    }
}
