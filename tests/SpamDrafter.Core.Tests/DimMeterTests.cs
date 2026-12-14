using SpamDrafter.Core.Overlay;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class DimMeterTests
{
    private const int W = 120, H = 90;

    private static byte[] Scene(double scale, Action<byte[]>? extra = null)
    {
        var bits = new byte[W * H * 4];
        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var i = (y * W + x) * 4;
                bits[i] = (byte)((60 + x % 50) * scale); bits[i + 1] = (byte)((90 + y % 40) * scale); bits[i + 2] = (byte)(150 * scale); bits[i + 3] = 255;
            }
        extra?.Invoke(bits);
        return bits;
    }

    private static (double R, double G, double B) Run(DimMeter m, byte[] bits) => m.Update(bits, W, W, H, 40, 30, 80, 60);

    [Fact]
    public void Ecran_assombri_de_moitie()
    {
        var m = new DimMeter();
        Run(m, Scene(1));
        var t = Run(m, Scene(0.5));
        Assert.InRange(t.R, 0.47, 0.53);
        Assert.InRange(t.G, 0.47, 0.53);
        Assert.InRange(t.B, 0.47, 0.53);
    }

    [Fact]
    public void Une_partie_du_decor_qui_s_anime_ne_change_rien()
    {
        var m = new DimMeter();
        Run(m, Scene(1));
        // un quart de la zone s'éteint (runes, feuillage) : pas d'assombrissement
        var t = Run(m, Scene(1, b => { for (var y = 0; y < H / 2; y++) for (var x = 0; x < W / 2; x++) { var i = (y * W + x) * 4; b[i] = b[i + 1] = b[i + 2] = 10; } }));
        Assert.True(t.R > 0.97 && t.G > 0.97 && t.B > 0.97, $"{t}");
    }

    [Fact]
    public void Decor_appris_assombri_puis_ecran_normal()
    {
        var m = new DimMeter();
        Run(m, Scene(0.4));   // le cadre apparaît pendant la boutique
        var t = Run(m, Scene(1));
        Assert.Equal((1.0, 1.0, 1.0), t);
        t = Run(m, Scene(0.4));   // la boutique revient : il le voit
        Assert.InRange(t.R, 0.35, 0.45);
    }

    [Fact]
    public void Le_cadre_lui_meme_est_ignore()
    {
        var m = new DimMeter();
        Run(m, Scene(1));
        var t = Run(m, Scene(1, b => { for (var y = 30; y < 60; y++) for (var x = 40; x < 80; x++) { var i = (y * W + x) * 4; b[i] = b[i + 1] = b[i + 2] = 255; } }));
        Assert.Equal((1.0, 1.0, 1.0), t);
    }

    [Fact]
    public void Resolution_changee_pendant_la_boutique_garde_l_assombrissement()
    {
        var m = new DimMeter();
        Run(m, Scene(1));
        Run(m, Scene(0.4));   // boutique : assombri
        // la zone change de taille (autre résolution) : l'écran est toujours assombri
        var bits = new byte[160 * 100 * 4];
        for (var i = 0; i < 160 * 100; i++) { bits[i * 4] = (byte)(90 * 0.4); bits[i * 4 + 1] = (byte)(110 * 0.4); bits[i * 4 + 2] = (byte)(150 * 0.4); bits[i * 4 + 3] = 255; }
        var t = m.Update(bits, 160, 160, 100, 50, 30, 100, 70);
        Assert.InRange(t.R, 0.35, 0.45);
        t = m.Update(bits, 160, 160, 100, 50, 30, 100, 70);
        Assert.InRange(t.R, 0.35, 0.45);
    }
}
