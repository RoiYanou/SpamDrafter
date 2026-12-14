namespace SpamDrafter.Core.Overlay;

/// <summary>
/// De combien le jeu assombrit (ou teinte) l'écran en ce moment, par couleur (1 = normal). On compare chaque point d'une grande zone
/// au décor appris à cet endroit et on garde la médiane : une partie du décor qui s'anime (runes qui brillent, feuillage, particules)
/// ne fait pas bouger le résultat, alors qu'un assombrissement de tout l'écran (boutique, fondus) le fait bouger aussitôt.
/// </summary>
public sealed class DimMeter
{
    private const int Step = 6;          // un point sur 6 en largeur et en hauteur
    private const float Learn = 0.01f;   // le décor s'adapte lentement à ce qui change durablement
    private const float FastLearn = 0.12f;   // juste après un changement de taille : le décor appris est peu sûr
    private const int FastFrames = 90;
    private int _fast;
    private const float Dark = 20;       // points trop sombres : rapport peu fiable, ignorés
    private float[]? _base;
    private int _w, _h;
    private float[] _r = [], _g = [], _b = [];

    private (double R, double G, double B) _last = (1, 1, 1);

    /// <summary>Nouvel écran du jeu : on oublie le décor et l'assombrissement.</summary>
    public void Reset() { _base = null; _last = (1, 1, 1); }

    /// <summary>
    /// <paramref name="bgra"/> : la zone (octets bleu, vert, rouge, alpha ; <paramref name="stride"/> pixels par ligne).
    /// Le rectangle [ex0, ex1) × [ey0, ey1) (le cadre lui-même) est ignoré.
    /// </summary>
    public (double R, double G, double B) Update(ReadOnlySpan<byte> bgra, int stride, int w, int h, int ex0, int ey0, int ex1, int ey1)
    {
        int cols = (w + Step - 1) / Step, rows = (h + Step - 1) / Step;
        if (_base is null || _w != w || _h != h)
        {
            _w = w; _h = h;
            // Même écran, autre taille de zone (résolution changée) : le jeu est peut-être assombri (boutique). On garde l'assombrissement
            // connu au lieu de prendre l'écran sombre pour l'écran normal.
            // Neutre (même rapport pour les trois couleurs) : la teinte de la boutique n'est pas une simple multiplication, on ne la garde pas.
            var m = (_last.R + _last.G + _last.B) / 3;
            var keep = (R: m, G: m, B: m);
            _fast = FastFrames;
            _base = new float[cols * rows * 3];
            _r = new float[cols * rows]; _g = new float[cols * rows]; _b = new float[cols * rows];
            for (var y = 0; y < rows; y++)
                for (var x = 0; x < cols; x++)
                {
                    var i = (y * Step * stride + x * Step) * 4; var k = (y * cols + x) * 3;
                    _base[k] = (float)(bgra[i + 2] / keep.R); _base[k + 1] = (float)(bgra[i + 1] / keep.G); _base[k + 2] = (float)(bgra[i] / keep.B);
                }
            _last = keep;
            return keep;
        }
        var n = 0;
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++)
            {
                int px = x * Step, py = y * Step;
                if (px >= ex0 && px < ex1 && py >= ey0 && py < ey1) continue;
                var i = (py * stride + px) * 4; var k = (y * cols + x) * 3;
                if (_base[k] + _base[k + 1] + _base[k + 2] < Dark * 3) continue;
                _r[n] = bgra[i + 2] / Math.Max(_base[k], 1);
                _g[n] = bgra[i + 1] / Math.Max(_base[k + 1], 1);
                _b[n] = bgra[i] / Math.Max(_base[k + 2], 1);
                n++;
            }
        if (n < 8) return (1, 1, 1);
        double mr = Median(_r, n), mg = Median(_g, n), mb = Median(_b, n);
        // Plus clair que le décor appris : le décor avait été appris assombri ; on le remonte.
        var up = Math.Max(mr, Math.Max(mg, mb));
        if (up > 1.04)
        {
            for (var k = 0; k < _base.Length; k += 3) { _base[k] *= (float)Math.Max(mr, 1); _base[k + 1] *= (float)Math.Max(mg, 1); _base[k + 2] *= (float)Math.Max(mb, 1); }
            (mr, mg, mb) = (Math.Min(mr, 1), Math.Min(mg, 1), Math.Min(mb, 1));
        }
        (mr, mg, mb) = (Math.Clamp(mr, 0.03, 1), Math.Clamp(mg, 0.03, 1), Math.Clamp(mb, 0.03, 1));
        // Le décor suit ce qu'il voit, ramené à la luminosité normale (plus vite juste après un changement de résolution).
        var learn = _fast > 0 ? FastLearn : Learn;
        if (_fast > 0) _fast--;
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++)
            {
                var i = (y * Step * stride + x * Step) * 4; var k = (y * cols + x) * 3;
                _base[k] += ((float)(bgra[i + 2] / mr) - _base[k]) * learn;
                _base[k + 1] += ((float)(bgra[i + 1] / mg) - _base[k + 1]) * learn;
                _base[k + 2] += ((float)(bgra[i] / mb) - _base[k + 2]) * learn;
            }
        _last = (mr, mg, mb);
        return _last;
    }

    private static double Median(float[] values, int n)
    {
        Array.Sort(values, 0, n);
        return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2.0;
    }
}
