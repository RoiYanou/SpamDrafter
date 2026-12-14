using SpamDrafter.Core.Overlay;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class FrameMaskTests
{
    private const int W = 40;

    private static byte[] Scene(byte grey, Action<byte[]>? effect = null)
    {
        var bits = new byte[W * W * 4];
        for (var i = 0; i < W * W; i++) { bits[i * 4] = grey; bits[i * 4 + 1] = grey; bits[i * 4 + 2] = grey; bits[i * 4 + 3] = 255; }
        effect?.Invoke(bits);
        return bits;
    }

    private static void Stripe(byte[] bits) { for (var x = 0; x < W; x++) for (var y = 5; y < 8; y++) { var i = (y * W + x) * 4; bits[i] = bits[i + 1] = bits[i + 2] = 255; } }

    [Fact]
    public void Trait_blanc_devant_le_decor_perce_le_cadre()
    {
        var m = new FrameMask();
        Assert.False(m.Update(Scene(90), W, W, W, (1, 1, 1), 12, 12, 28, 28));   // première image : la référence
        Assert.True(m.Update(Scene(90, Stripe), W, W, W, (1, 1, 1), 12, 12, 28, 28));
        Assert.Equal(1, m.Holes[6 * W + 3]);
        Assert.Equal(1, m.Holes[9 * W + 3]);   // le trou déborde de 2 px (bords adoucis des effets)
        Assert.Equal(1, m.Holes[3 * W + 3]);
        Assert.Equal(0, m.Holes[2 * W + 3]);
        Assert.Equal(0, m.Holes[10 * W + 3]);
        Assert.Equal(0, m.Holes[20 * W + 3]);
        Assert.False(m.Update(Scene(90), W, W, W, (1, 1, 1), 12, 12, 28, 28));   // le trait est passé
    }

    [Fact]
    public void Assombrissement_du_jeu_ne_perce_rien()
    {
        var m = new FrameMask();
        m.Update(Scene(120), W, W, W, (1, 1, 1), 12, 12, 28, 28);
        Assert.False(m.Update(Scene(30), W, W, W, (0.25, 0.25, 0.25), 12, 12, 28, 28));
        Assert.True(m.Update(Scene(30, Stripe), W, W, W, (0.25, 0.25, 0.25), 12, 12, 28, 28));
    }

    [Fact]
    public void Decor_change_durablement_est_reappris()
    {
        var m = new FrameMask();
        m.Update(Scene(40), W, W, W, (1, 1, 1), 12, 12, 28, 28);
        for (var i = 0; i < 70; i++) m.Update(Scene(200), W, W, W, (1, 1, 1), 12, 12, 28, 28);
        m.Update(Scene(200), W, W, W, (1, 1, 1), 12, 12, 28, 28);
        Assert.False(m.Update(Scene(200), W, W, W, (1, 1, 1), 12, 12, 28, 28));
    }

    [Fact]
    public void Image_interieure_non_examinee()
    {
        var m = new FrameMask();
        m.Update(Scene(90), W, W, W, (1, 1, 1), 12, 12, 28, 28);
        Assert.False(m.Update(Scene(90, b => { var i = (20 * W + 20) * 4; b[i] = b[i + 1] = b[i + 2] = 255; }), W, W, W, (1, 1, 1), 12, 12, 28, 28));
    }
}
