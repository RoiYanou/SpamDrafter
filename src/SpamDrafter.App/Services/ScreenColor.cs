using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SpamDrafter.Core.Overlay;

namespace SpamDrafter.App.Services;

/// <summary>
/// Lit la couleur moyenne de quelques bandes de l'écran (ce que le jeu y affiche). Sert à savoir de combien le jeu assombrit l'écran
/// autour du contour. Lecture seule : rien n'est enregistré ni envoyé, et seules les couleurs moyennes sont gardées.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ScreenColor : IDisposable
{
    private IntPtr _screen = GetDC(IntPtr.Zero), _memory;
    private IntPtr _bitmap;
    private int _w, _h;
    private byte[] _bits = [];

    /// <summary>Couleur moyenne (rouge, vert, bleu) du rectangle ; null si la lecture échoue ou ne donne que du noir (rien à comparer).</summary>
    public (double R, double G, double B)? Mean(ScreenRect r) => Mean(r, 1);

    /// <summary>Moyenne des trois bandes de <paramref name="band"/> pixels juste en dehors du carré <paramref name="r"/> (gauche, droite, bas).</summary>
    public (double R, double G, double B)? Around(ScreenRect r, int band)
    {
        double sr = 0, sg = 0, sb = 0, n = 0;
        foreach (var strip in new[]
        {
            new ScreenRect(r.X - band, r.Y, band, r.Height), new ScreenRect(r.X + r.Width, r.Y, band, r.Height),
            new ScreenRect(r.X, r.Y + r.Height, r.Width, band),
        })
        {
            if (Mean(strip, 1) is not { } c) continue;
            var weight = strip.Width * strip.Height;
            sr += c.R * weight; sg += c.G * weight; sb += c.B * weight; n += weight;
        }
        return n > 0 ? (sr / n, sg / n, sb / n) : null;
    }

    /// <summary>Octets (bleu, vert, rouge, alpha) de la dernière image lue par <see cref="Grab"/>, <see cref="Stride"/> pixels par ligne.</summary>
    public byte[] Bits => _bits;
    public int Stride => _w;

    private (double R, double G, double B)? Mean(ScreenRect r, int step)
    {
        if (!Grab(r)) return null;
        double sr = 0, sg = 0, sb = 0;
        var count = 0;
        for (var y = 0; y < r.Height; y += step)
            for (var x = 0; x < r.Width; x += step)
            {
                var i = (y * _w + x) * 4;
                sb += _bits[i]; sg += _bits[i + 1]; sr += _bits[i + 2]; count++;
            }
        return count == 0 ? null : (sr / count, sg / count, sb / count);
    }

    /// <summary>Copie ce que l'écran affiche dans le rectangle (sans les fenêtres exclues de la capture). Faux si la lecture échoue.</summary>
    public bool Grab(ScreenRect r)
    {
        if (_screen == IntPtr.Zero || r.Width <= 0 || r.Height <= 0) return false;
        if (_memory == IntPtr.Zero) _memory = CreateCompatibleDC(_screen);
        if (_bitmap == IntPtr.Zero || r.Width > _w || r.Height > _h)
        {
            if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
            _w = Math.Max(r.Width, _w); _h = Math.Max(r.Height, _h);
            _bitmap = CreateCompatibleBitmap(_screen, _w, _h);
            _bits = new byte[_w * _h * 4];
        }
        var old = SelectObject(_memory, _bitmap);
        try
        {
            if (!BitBlt(_memory, 0, 0, r.Width, r.Height, _screen, r.X, r.Y, 0x00CC0020 /* SRCCOPY */)) return false;
            var info = new BitmapInfo { Size = 40, Width = _w, Height = -_h, Planes = 1, BitCount = 32 };
            return GetDIBits(_memory, _bitmap, 0, (uint)_h, _bits, ref info, 0) != 0;
        }
        finally { SelectObject(_memory, old); }
    }

    public void Dispose()
    {
        if (_bitmap != IntPtr.Zero) DeleteObject(_bitmap);
        if (_memory != IntPtr.Zero) DeleteDC(_memory);
        if (_screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, _screen);
        _bitmap = _memory = _screen = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, ImageSize; public int XPels, YPels; public uint Used, Important;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint op);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapInfo info, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
