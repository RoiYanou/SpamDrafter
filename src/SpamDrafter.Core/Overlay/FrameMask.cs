namespace SpamDrafter.Core.Overlay;

/// <summary>
/// Repère, sous le cadre posé sur l'image de l'adversaire, les pixels du jeu qui passent devant le décor (effets, traits blancs,
/// textes) pour que le cadre reste derrière eux. Il garde en mémoire à quoi ressemble le décor à cet endroit, ramené à une luminosité
/// normale (le jeu l'assombrit parfois : boutique, fondus) ; un pixel qui s'écarte beaucoup de ce qu'on attend est un effet au premier plan.
/// </summary>
public sealed class FrameMask
{
    /// <summary>Écart (somme des trois couleurs, sur 765) au-delà duquel un pixel est un effet au premier plan.</summary>
    public const int Threshold = 110;
    private const float Learn = 0.04f;
    private const int Relearn = 60;   // images de suite avec plus de la moitié du cadre « en effet » : le décor a changé

    private const int Spread = 2;
    private float[]? _base;
    private byte[] _strong = [];
    private int _w, _h, _bad;

    /// <summary>1 = pixel percé (le jeu passe devant le cadre), 0 = cadre visible. Taille largeur × hauteur.</summary>
    public byte[] Holes { get; private set; } = [];

    /// <summary>Change quand l'ensemble des pixels percés change.</summary>
    public int Signature { get; private set; }

    public bool AnyHole { get; private set; }

    public void Reset() { _base = null; _bad = 0; AnyHole = false; Signature = 0; }

    /// <summary>
    /// Analyse une image du jeu (octets bleu, vert, rouge, alpha ; <paramref name="stride"/> pixels par ligne) sous le cadre.
    /// <paramref name="ratio"/> : de combien le jeu est assombri en ce moment, par couleur (1 = normal).
    /// Le carré [ix0, ix1) × [iy0, iy1) est l'image elle-même, que le cadre ne recouvre pas : on ne l'examine pas.
    /// </summary>
    public bool Update(ReadOnlySpan<byte> bgra, int stride, int w, int h, (double R, double G, double B) ratio, int ix0, int iy0, int ix1, int iy1)
    {
        float rr = (float)Math.Max(ratio.R, 0.05), rg = (float)Math.Max(ratio.G, 0.05), rb = (float)Math.Max(ratio.B, 0.05);
        if (_base is null || _w != w || _h != h)
        {
            _w = w; _h = h;
            _base = new float[w * h * 3];
            Holes = new byte[w * h];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var i = (y * stride + x) * 4; var k = (y * w + x) * 3;
                    _base[k] = bgra[i + 2] / rr; _base[k + 1] = bgra[i + 1] / rg; _base[k + 2] = bgra[i] / rb;
                }
            AnyHole = false; Signature = 0; _bad = 0;
            return false;
        }
        // 1. pixels très différents du décor attendu : effets au premier plan.
        var strong = _strong;
        if (strong.Length != w * h) strong = _strong = new byte[w * h];
        int bad = 0, total = 0;
        for (var y = 0; y < h; y++)
        {
            var inside = y >= iy0 && y < iy1;
            for (var x = 0; x < w; x++)
            {
                var k = y * w + x;
                strong[k] = 0;
                if (inside && x >= ix0 && x < ix1) { x = ix1 - 1; continue; }
                var i = (y * stride + x) * 4; var b = k * 3;
                var diff = Math.Abs(bgra[i + 2] - _base[b] * rr) + Math.Abs(bgra[i + 1] - _base[b + 1] * rg) + Math.Abs(bgra[i] - _base[b + 2] * rb);
                total++;
                if (diff > Threshold) { strong[k] = 1; bad++; }
            }
        }
        // 2. le trou déborde de 2 pixels autour de chaque effet : les bords adoucis d'un effet ne laissent pas de frange de cadre.
        var any = 0;
        var sig = 17;
        Array.Clear(Holes);
        if (bad > 0)
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (strong[y * w + x] == 0) continue;
                    for (var yy = Math.Max(0, y - Spread); yy <= Math.Min(h - 1, y + Spread); yy++)
                        for (var xx = Math.Max(0, x - Spread); xx <= Math.Min(w - 1, x + Spread); xx++)
                            Holes[yy * w + xx] = 1;
                }
        // 3. le décor apprend doucement ce qu'il voit hors des trous.
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var k = y * w + x;
                if (Holes[k] != 0) { any = 1; sig = sig * 31 + k; continue; }
                if (y >= iy0 && y < iy1 && x >= ix0 && x < ix1) { x = ix1 - 1; continue; }
                var i = (y * stride + x) * 4; var b = k * 3;
                _base[b] += (bgra[i + 2] / rr - _base[b]) * Learn;
                _base[b + 1] += (bgra[i + 1] / rg - _base[b + 1]) * Learn;
                _base[b + 2] += (bgra[i] / rb - _base[b + 2]) * Learn;
            }
        _bad = total > 0 && bad * 2 > total ? _bad + 1 : 0;
        if (_bad >= Relearn) { _base = null; _bad = 0; }   // la prochaine image redevient la référence
        AnyHole = any == 1;
        Signature = sig;
        return AnyHole;
    }
}
