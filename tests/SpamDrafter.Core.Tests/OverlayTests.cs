using SpamDrafter.Core.Overlay;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class OverlayTests
{
    private static readonly ScreenRect Game = new(100, 50, 1920, 1080);

    [Fact]
    public void LeLogoResteDansLaFenetreDuJeu()
    {
        Assert.Equal(new ScreenRect(100, 50, 64, 64), OverlayMath.Place(Game, 64, -3, 0));
        Assert.Equal(new ScreenRect(1956, 1066, 64, 64), OverlayMath.Place(Game, 64, 2, 2));
    }

    [Fact]
    public void LaPositionRetenueRedonneLaMemePlace()
    {
        var (fx, fy) = OverlayMath.Fraction(Game, 64, 500, 300);
        Assert.Equal(new ScreenRect(500, 300, 64, 64), OverlayMath.Place(Game, 64, fx, fy));
    }

    [Fact]
    public void LaTailleSuitLaFenetreEtResteEntre50Et200PourCent()
    {
        var reference = new ScreenRect(0, 0, 1919, 1079);
        Assert.Equal(124, OverlayMath.Size(reference, 1));
        Assert.Equal(62, OverlayMath.Size(reference, 0.1));
        Assert.Equal(248, OverlayMath.Size(reference, 9));
        Assert.Equal(124, OverlayMath.Size(reference, double.NaN));
        Assert.Equal(62, OverlayMath.Size(new ScreenRect(0, 0, 960, 540), 1));
        Assert.Equal(1.5, OverlayMath.ScaleOf(reference, 186));
        Assert.Equal(new ScreenRect(1700, 936, 124, 124),
            OverlayMath.Place(reference, 124, OverlayMath.DefaultX, OverlayMath.DefaultY));
    }

    [Fact]
    public void LEtirementGardeLeCarreEtLeBordOppose()
    {
        var start = new ScreenRect(500, 300, 64, 64);
        Assert.Equal(new ScreenRect(500, 300, 90, 90), OverlayMath.Resize(start, 1, 0, 26, 0, 40, 160));
        Assert.Equal(new ScreenRect(474, 274, 90, 90), OverlayMath.Resize(start, -1, -1, -26, -10, 40, 160));
        Assert.Equal(160, OverlayMath.Resize(start, 0, 1, 0, 999, 40, 160).Width);
        Assert.Equal(40, OverlayMath.Resize(start, 1, 1, -999, -999, 40, 160).Width);
    }

    [Theory]
    [InlineData("Ctrl+Alt+S", true)]
    [InlineData("Alt+7", true)]
    [InlineData("F9", true)]
    [InlineData("Ctrl+Maj+F12", true)]
    [InlineData("S", false)]
    [InlineData("Maj+S", false)]
    [InlineData("Ctrl+Alt", false)]
    [InlineData("Ctrl+A+B", false)]
    [InlineData("", false)]
    public void RaccourcisAcceptes(string text, bool valid)
    {
        Assert.Equal(valid, HotKey.TryParse(text, out var key));
        if (valid) Assert.Equal(text, key.ToString());
    }

    [Fact]
    public void CodesDesTouches()
    {
        Assert.True(HotKey.TryParse(HotKey.Default, out var s));
        Assert.Equal(0x53, s.VirtualKey);
        Assert.True(HotKey.TryParse("F1", out var f1));
        Assert.Equal(0x70, f1.VirtualKey);
    }
}
