using System.Numerics;
using SkiaSharp;

namespace SpamDrafter.App.Views;

/// <summary>
/// Orientation d'un pin's : où vont les trois axes du pin dans le monde (X = droite du pin, Y = haut, Z = devant).
/// Le pin tourne comme un vrai objet : chaque glissement de souris ajoute une rotation autour des axes de l'écran.
/// </summary>
public struct PinPose
{
    public Vector3 X, Y, Z;

    public static PinPose Rest => new() { X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ };

    /// <summary>Ajoute une rotation autour d'un axe de l'écran (formule de Rodrigues, appliquée aux trois axes du pin).</summary>
    public void Rotate(Vector3 axis, float angle)
    {
        if (MathF.Abs(angle) < 1e-7f) return;
        float c = MathF.Cos(angle), s = MathF.Sin(angle);
        Vector3 R(Vector3 v) => v * c + Vector3.Cross(axis, v) * s + axis * Vector3.Dot(axis, v) * (1 - c);
        X = R(X); Y = R(Y); Z = R(Z);
    }

    /// <summary>Corrige les petites dérives de calcul pour que les trois axes restent bien perpendiculaires.</summary>
    public void Orthonormalize()
    {
        X = Vector3.Normalize(X);
        Y = Vector3.Normalize(Y - X * Vector3.Dot(X, Y));
        Z = Vector3.Cross(X, Y);
    }

    public Vector3 ToObject(Vector3 w) => new(Vector3.Dot(X, w), Vector3.Dot(Y, w), Vector3.Dot(Z, w));
    public Vector3 ToWorld(Vector3 o) => X * o.X + Y * o.Y + Z * o.Z;
}

/// <summary>Les raretés d'un pin's (D-134) : deux pin's d'une rareté se fondent en un de la suivante. « Secret » est un essai, hors de cette échelle.</summary>
public enum PinTier { Bronze, Argent, Or, Cristal, Secret }

/// <summary>Ce qu'il faut pour dessiner un pin's : l'illustration (en lumière linéaire) et les textes gravés.</summary>
public sealed class PinModel
{
    public const int FaceSize = 640, MaskSize = 1024;
    /// <summary>Illustration déjà découpée en rond, RGB linéaire, FaceSize × FaceSize.</summary>
    public float[] Face = Array.Empty<float>();
    /// <summary>Gravure du bord (devant) et du dos : 0 = métal lisse, 1 = creux sombre.</summary>
    public float[] FrontMask = Array.Empty<float>();
    public float[] BackMask = Array.Empty<float>();
    /// <summary>Rareté : elle donne la matière du contour et du dos.</summary>
    public PinTier Tier = PinTier.Or;

    /// <summary>Couleur du métal (en lumière linéaire) ; le cristal a son propre rendu.</summary>
    public Vector3 Metal => Tier switch
    {
        PinTier.Bronze => new Vector3(0.52f, 0.23f, 0.09f),
        PinTier.Argent => new Vector3(0.80f, 0.83f, 0.90f),
        PinTier.Cristal => new Vector3(0.30f, 0.07f, 0.72f),
        _ => new Vector3(1.0f, 0.60f, 0.17f),
    };

    /// <summary>Le même pin's dans une autre rareté (les images sont partagées).</summary>
    public PinModel With(PinTier tier)
    {
        var m = new PinModel { Face = Face, FrontMask = FrontMask, BackMask = BackMask, Tier = tier };
        if (tier == PinTier.Secret) m.BuildRelief();
        return m;
    }

    // ---- Essai « Secret » : l'illustration devient un bas-relief doré sur fond noir ----
    /// <summary>Hauteur du relief (0 à 1), FaceSize × FaceSize ; vide pour les autres raretés.</summary>
    public float[] Height = Array.Empty<float>();
    /// <summary>Clarté de l'illustration une fois le contraste étiré : ce qui choisit entre noir et or.</summary>
    public float[] Tone = Array.Empty<float>();

    private void BuildRelief()
    {
        int n = FaceSize * FaceSize;
        var tone = new float[n];
        for (int i = 0; i < n; i++)
            tone[i] = MathF.Pow(MathF.Max(0, 0.2126f * Face[i * 3] + 0.7152f * Face[i * 3 + 1] + 0.0722f * Face[i * 3 + 2]), 1 / 2.2f);
        // On étire entre le 3e et le 97e centile : une image claire ou sombre donne autant de noir que d'or.
        var sorted = tone.ToArray(); Array.Sort(sorted);
        float lo = sorted[n * 3 / 100], hi = MathF.Max(sorted[n * 97 / 100], lo + 0.05f);
        for (int i = 0; i < n; i++) tone[i] = Math.Clamp((tone[i] - lo) / (hi - lo), 0f, 1f);
        Tone = tone;
        // Les détails fins donnent le grain du graveur, le flou large donne le volume.
        var fine = Blur(tone, 4); var broad = Blur(tone, 18);
        var h = new float[n];
        for (int i = 0; i < n; i++) h[i] = 0.55f * fine[i] + 0.45f * broad[i];
        Height = h;
    }

    /// <summary>Flou en boîte, passé deux fois (horizontal puis vertical à chaque fois).</summary>
    private static float[] Blur(float[] src, int radius)
    {
        const int w = FaceSize;
        var a = (float[])src.Clone(); var b = new float[a.Length];
        for (int pass = 0; pass < 4; pass++)
        {
            int step = pass % 2 == 0 ? 1 : w, line = pass % 2 == 0 ? w : 1;
            for (int l = 0; l < w; l++)
            {
                int start = l * line; float sum = 0;
                for (int k = -radius; k <= radius; k++) sum += a[start + Math.Clamp(k, 0, w - 1) * step];
                for (int k = 0; k < w; k++)
                {
                    b[start + k * step] = sum / (2 * radius + 1);
                    sum += a[start + Math.Min(k + radius + 1, w - 1) * step] - a[start + Math.Max(k - radius, 0) * step];
                }
            }
            (a, b) = (b, a);
        }
        return a;
    }

    /// <summary>
    /// Fabrique le pin's d'une carte : <paramref name="fx"/>, <paramref name="fy"/> et <paramref name="fr"/> disent quelle partie
    /// de l'illustration est visible (centre et rayon, en fraction de la largeur de l'image).
    /// </summary>
    public static PinModel Create(string imagePath, float fx, float fy, float fr, string name)
    {
        var m = new PinModel();
        using (var src = SKBitmap.Decode(imagePath) ?? throw new InvalidDataException("Illustration illisible : " + imagePath))
        using (var img = SKImage.FromBitmap(src))
        using (var dst = new SKBitmap(FaceSize, FaceSize, SKColorType.Rgba8888, SKAlphaType.Premul))
        using (var canvas = new SKCanvas(dst))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            float cx = fx * src.Width, cy = fy * src.Width, r = fr * src.Width;
            canvas.Clear(SKColors.Black);
            canvas.DrawImage(img, SKRect.Create(cx - r, cy - r, 2 * r, 2 * r), SKRect.Create(0, 0, FaceSize, FaceSize),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            var px = dst.Pixels;
            m.Face = new float[FaceSize * FaceSize * 3];
            for (int i = 0; i < px.Length; i++)
            {
                m.Face[i * 3] = Lin(px[i].Red); m.Face[i * 3 + 1] = Lin(px[i].Green); m.Face[i * 3 + 2] = Lin(px[i].Blue);
            }
        }
        m.FrontMask = DrawMask(c => RingText(c, (name.ToUpperInvariant() + " • SPAMDRAFTER • ")));
        m.BackMask = DrawMask(c => BackSide(c, name.ToUpperInvariant()));
        return m;
    }

    private static float Lin(byte v) => MathF.Pow(v / 255f, 2.2f);

    private static float[] DrawMask(Action<SKCanvas> draw)
    {
        using var bmp = new SKBitmap(MaskSize, MaskSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp)) { canvas.Clear(SKColors.Transparent); draw(canvas); }
        var px = bmp.Pixels;
        var res = new float[px.Length];
        for (int i = 0; i < px.Length; i++) res[i] = px[i].Alpha / 255f;
        return res;
    }

    // Le masque couvre le carré [-1,1]² (1 unité = MaskSize/2 pixels).
    private const float MU = MaskSize / 2f;

    private static SKTypeface Face_() => SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

    /// <summary>Texte gravé en rond sur le bord, répété autant de fois qu'il tient (3 au plus) pour faire le tour complet.</summary>
    private static void RingText(SKCanvas c, string unit)
    {
        var tf = Face_();
        using var font = new SKFont(tf, 0.085f * MU) { Edging = SKFontEdging.SubpixelAntialias };
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        float radius = 0.915f * MU;
        float[] adv = unit.Select(ch => font.MeasureText(ch.ToString())).ToArray();
        float unitW = adv.Sum();
        int repeats = Math.Clamp((int)(2 * MathF.PI * radius / unitW), 1, 3);
        float k = (2 * MathF.PI * radius / repeats) / unitW;   // étire légèrement l'espacement pour boucler pile
        c.Translate(MU, MU);
        float acc = 0;
        for (int rep = 0; rep < repeats; rep++)
            for (int i = 0; i < unit.Length; i++)
            {
                float mid = (acc + adv[i] / 2) * k / radius;   // angle du milieu du caractère
                acc += adv[i];
                if (unit[i] == ' ') continue;
                c.Save();
                c.RotateRadians(mid - MathF.PI / 2 * 0);   // 0 = en haut
                c.DrawText(unit[i].ToString(), 0, -radius + 0.03f * MU, SKTextAlign.Center, font, paint);
                c.Restore();
            }
        // Fin filet gravé le long du bord intérieur.
        using var line = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 0.008f * MU };
        c.DrawCircle(0, 0, 0.855f * MU, line);
        c.DrawCircle(0, 0, 0.975f * MU, line);
    }

    /// <summary>Dos du pin's : nom du jeu et de la carte gravés, vus depuis derrière.</summary>
    private static void BackSide(SKCanvas c, string name)
    {
        var tf = Face_();
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        c.Translate(MU, MU);
        using (var f1 = new SKFont(tf, 0.14f * MU) { Edging = SKFontEdging.SubpixelAntialias })
            c.DrawText("SPAMDRAFTER", 0, -0.22f * MU, SKTextAlign.Center, f1, paint);
        using (var f2 = new SKFont(tf, 0.08f * MU) { Edging = SKFontEdging.SubpixelAntialias })
        {
            float wide = f2.MeasureText(name), room = 0.95f * MU;   // un nom long est rapetissé pour tenir
            using var f3 = new SKFont(tf, 0.08f * MU * MathF.Min(1f, room / MathF.Max(wide, 1f))) { Edging = SKFontEdging.SubpixelAntialias };
            c.DrawText(name, 0, 0.50f * MU, SKTextAlign.Center, f3, paint);
            c.DrawText("PIN'S DE COLLECTION", 0, -0.50f * MU, SKTextAlign.Center, f2, paint);
        }
        using var line = new SKPaint { IsAntialias = true, Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 0.008f * MU };
        c.DrawCircle(0, 0, 0.72f * MU, line);
    }
}

/// <summary>
/// Moteur 3D du pin's. Pas de carte graphique ni de bibliothèque 3D : chaque pixel envoie un rayon qui cherche le pin's
/// (une pièce ronde épaisse, creusée devant pour l'émail, avec une aiguille derrière) et calcule sa couleur
/// (or brillant qui reflète un studio, émail bombé et vernis, gravures). Le résultat est exact et net sous tous les angles.
/// </summary>
public static class PinRenderer
{
    // Géométrie (le rayon du pin's vaut 1).
    private const float R = 1f, H = 0.125f, RR = 0.075f;        // rayon, demi-épaisseur, arrondi du bord
    private const float RI = 0.83f, DEP = 0.032f;               // rayon et creux de l'émail (devant)
    private const float RB = 0.78f;                              // rayon du creux du dos
    private const float CamZ = 4f, Span = 1.3f;
    private const float Bound = 1.18f;

    private static float Smooth(float a, float b, float x) { var t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }

    private const float Relief = 0.075f;   // hauteur du bas-relief « Secret »

    private static float Body(PinModel m, Vector3 p)
    {
        float r = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
        float qx = r - (R - RR), qy = MathF.Abs(p.Z) - (H - RR);
        float ox = MathF.Max(qx, 0), oy = MathF.Max(qy, 0);
        float d = MathF.Min(MathF.Max(qx, qy), 0) + MathF.Sqrt(ox * ox + oy * oy) - RR;
        float floor = H - DEP;
        if (m.Height.Length > 0 && r < RI && p.Z > 0)
        {
            // Le relief s'éteint près du bord pour rejoindre proprement le cadre.
            floor += -0.012f + Relief * Plane(m.Height, 0.5f + p.X / RI * 0.5f, 0.5f - p.Y / RI * 0.5f) * (1 - Smooth(RI - 0.07f, RI, r));
        }
        d = MathF.Max(d, -MathF.Max(r - RI, floor - p.Z));      // creux de l'émail
        d = MathF.Max(d, -MathF.Max(r - RB, p.Z + (H - DEP)));      // creux du dos
        return d;
    }

    private static float Seg(Vector3 p, Vector3 a, Vector3 b, float r)
    {
        var pa = p - a; var ba = b - a;
        float h = Math.Clamp(Vector3.Dot(pa, ba) / Vector3.Dot(ba, ba), 0f, 1f);
        return (pa - ba * h).Length() - r;
    }

    private const float NeedleZ = -(H - DEP) - 0.085f, NeedleY = -0.12f;
    private static readonly Vector3 NA = new(-0.58f, NeedleY, NeedleZ), NB = new(0.74f, NeedleY, NeedleZ);
    private static readonly Vector3 PA0 = new(-0.58f, NeedleY, -(H - DEP) + 0.01f), PB0 = new(0.52f, NeedleY, -(H - DEP) + 0.01f);

    /// <summary>L'attache du dos : une aiguille et ses deux supports.</summary>
    private static float Pins(Vector3 p)
    {
        if (p.Z > -0.01f) return p.Z + 0.033f;   // trop en avant pour toucher l'aiguille (qui s'arrête à z = -0,033) : borne de distance sûre
        float d = Seg(p, NA, NB, 0.03f);
        d = MathF.Min(d, Seg(p, PA0, new Vector3(PA0.X, NeedleY, NeedleZ), 0.05f));
        d = MathF.Min(d, Seg(p, PB0, new Vector3(PB0.X, NeedleY, NeedleZ), 0.05f));
        return d;
    }

    private static float Sdf(PinModel m, Vector3 p) => MathF.Min(Body(m, p), Pins(p));

    private static Vector3 Normal(PinModel m, Vector3 p)
    {
        const float e = 0.0009f;
        var k1 = new Vector3(1, -1, -1); var k2 = new Vector3(-1, -1, 1); var k3 = new Vector3(-1, 1, -1); var k4 = new Vector3(1, 1, 1);
        return Vector3.Normalize(k1 * Sdf(m, p + k1 * e) + k2 * Sdf(m, p + k2 * e) + k3 * Sdf(m, p + k3 * e) + k4 * Sdf(m, p + k4 * e));
    }

    // ---- Studio : des boîtes à lumière que l'or reflète ----
    private readonly struct SoftBox
    {
        public readonly Vector3 C, Right, Up, Color; public readonly float Hw, Hh;
        public SoftBox(Vector3 c, Vector3 color, float hw, float hh)
        {
            C = Vector3.Normalize(c); Color = color; Hw = hw; Hh = hh;
            var up0 = MathF.Abs(C.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
            Right = Vector3.Normalize(Vector3.Cross(up0, C)); Up = Vector3.Cross(C, Right);
        }
        public float Cover(Vector3 d)
        {
            float w = Vector3.Dot(d, C);
            if (w < 0.08f) return 0;
            float u = MathF.Abs(Vector3.Dot(d, Right) / w), v = MathF.Abs(Vector3.Dot(d, Up) / w);
            return (1 - Smooth(Hw - 0.12f, Hw, u)) * (1 - Smooth(Hh - 0.12f, Hh, v));
        }
    }
    private static readonly SoftBox[] Boxes =
    {
        new(new Vector3(-0.55f, 0.65f, 0.55f), new Vector3(3.4f, 3.2f, 3.0f), 0.65f, 0.42f),    // lumière principale, en haut à gauche
        new(new Vector3(0.95f, 0.05f, 0.35f), new Vector3(1.1f, 1.5f, 2.6f), 0.28f, 0.95f),     // longue bande froide à droite
        new(new Vector3(0.0f, 1.0f, 0.25f), new Vector3(1.8f, 1.8f, 1.9f), 1.3f, 0.22f),        // bandeau du plafond
        new(new Vector3(0.25f, -0.7f, 0.65f), new Vector3(1.4f, 0.8f, 0.45f), 0.8f, 0.3f),      // reflet chaud du sol
        new(new Vector3(0.05f, 0.1f, 1.0f), new Vector3(0.75f, 0.7f, 0.62f), 0.9f, 0.7f),      // grande lumière douce de face (l'or plat ne reste pas noir)
        new(new Vector3(-0.3f, 0.1f, -1.0f), new Vector3(1.6f, 1.6f, 2.0f), 0.9f, 0.9f),        // lumière de derrière (le dos brille aussi)
    };
    private static readonly Vector3 LKey = Vector3.Normalize(new Vector3(-0.5f, 0.7f, 0.65f));
    private static readonly Vector3 LFill = Vector3.Normalize(new Vector3(0.85f, -0.15f, 0.45f));

    private static Vector3 Env(Vector3 d)
    {
        var c = Vector3.Lerp(new Vector3(0.03f, 0.025f, 0.055f), new Vector3(0.32f, 0.36f, 0.5f), Smooth(-0.7f, 0.9f, d.Y));
        foreach (var b in Boxes) { float k = b.Cover(d); if (k > 0) c += b.Color * k; }
        return c;
    }

    private static float Fresnel(float cos) { float f = 1 - Math.Clamp(cos, 0f, 1f); float f2 = f * f; return f2 * f2 * f; }

    // ---- Textures ----
    private static Vector3 Face(PinModel m, float u, float v)
    {
        // u, v dans [0,1], v vers le bas ; filtrage bilinéaire.
        float fx = Math.Clamp(u, 0f, 1f) * (PinModel.FaceSize - 1), fy = Math.Clamp(v, 0f, 1f) * (PinModel.FaceSize - 1);
        int x0 = (int)fx, y0 = (int)fy; int x1 = Math.Min(x0 + 1, PinModel.FaceSize - 1), y1 = Math.Min(y0 + 1, PinModel.FaceSize - 1);
        float tx = fx - x0, ty = fy - y0;
        Vector3 T(int x, int y) { int i = (y * PinModel.FaceSize + x) * 3; return new Vector3(m.Face[i], m.Face[i + 1], m.Face[i + 2]); }
        return Vector3.Lerp(Vector3.Lerp(T(x0, y0), T(x1, y0), tx), Vector3.Lerp(T(x0, y1), T(x1, y1), tx), ty);
    }

    private static float Plane(float[] plane, float u, float v)
    {
        const int s = PinModel.FaceSize;
        float fx = Math.Clamp(u, 0f, 1f) * (s - 1), fy = Math.Clamp(v, 0f, 1f) * (s - 1);
        int x0 = Math.Min((int)fx, s - 2), y0 = Math.Min((int)fy, s - 2); float tx = fx - x0, ty = fy - y0;
        float a = plane[y0 * s + x0], b = plane[y0 * s + x0 + 1], c = plane[(y0 + 1) * s + x0], d = plane[(y0 + 1) * s + x0 + 1];
        return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
    }

    private static float Mask(float[] mask, float x, float y)
    {
        // x, y dans [-1,1] (y vers le haut).
        float u = (x * 0.5f + 0.5f) * (PinModel.MaskSize - 1), v = (0.5f - y * 0.5f) * (PinModel.MaskSize - 1);
        if (u < 0 || v < 0 || u >= PinModel.MaskSize - 1 || v >= PinModel.MaskSize - 1) return 0;
        int x0 = (int)u, y0 = (int)v; float tx = u - x0, ty = v - y0;
        int s = PinModel.MaskSize;
        float a = mask[y0 * s + x0], b = mask[y0 * s + x0 + 1], c = mask[(y0 + 1) * s + x0], d = mask[(y0 + 1) * s + x0 + 1];
        return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
    }

    // ---- Un rayon ----
    private static Vector4 Shade(PinModel m, in PinPose pose, float zoom, float sx, float sy, out float depth)
    {
        depth = -1;
        // Rayon dans le monde : l'œil est en (0,0,CamZ) et regarde vers -Z.
        var rdw = Vector3.Normalize(new Vector3(sx * Span / zoom / CamZ, sy * Span / zoom / CamZ, -1));
        var row = new Vector3(0, 0, CamZ);
        var ro = pose.ToObject(row); var rd = pose.ToObject(rdw);

        float b = Vector3.Dot(ro, rd), c = Vector3.Dot(ro, ro) - Bound * Bound, disc = b * b - c;
        if (disc < 0) return Vector4.Zero;
        float sq = MathF.Sqrt(disc), t = -b - sq, tmax = -b + sq;
        bool hit = false;
        bool secret = m.Tier == PinTier.Secret;
        float careful = secret ? 0.6f : 0.92f;   // le relief a des pentes : on avance plus prudemment
        for (int i = 0; i < (secret ? 160 : 90); i++)
        {
            float d = Sdf(m, ro + rd * t);
            if (d < 0.0006f) { hit = true; break; }
            t += d * careful;
            if (t > tmax) break;
        }
        if (!hit) return Vector4.Zero;
        depth = t;

        var p = ro + rd * t;
        var no = Normal(m, p);
        float r = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
        bool needle = Pins(p) < Body(m, p) - 0.0005f;

        // Matière : émail (le fond du creux, devant), or gravé (tout le reste), acier (aiguille).
        bool crystal = !needle && m.Tier == PinTier.Cristal;
        bool enamel = !needle && r < RI - 0.004f && (secret ? p.Z > H - DEP - 0.02f && no.Z > 0.15f : p.Z > H - DEP - 0.004f && no.Z > 0.9f);
        Vector3 albedo = m.Metal; float engrave = 0;
        if (needle) albedo = new Vector3(0.88f, 0.9f, 0.95f);
        else if (!enamel)
        {
            if (p.Z > 0 && no.Z > 0.5f && r > RI) engrave = Mask(m.FrontMask, p.X, p.Y);
            else if (p.Z < 0 && no.Z < -0.5f && r < RB) engrave = Mask(m.BackMask, -p.X, p.Y);
            if (engrave > 0 && !crystal) albedo *= 1 - 0.78f * engrave;
        }

        // Normale bombée pour l'émail (vernis épais) ; l'or gravé a un léger creux.
        var nObj = no;
        if (enamel) nObj = Vector3.Normalize(no + new Vector3(p.X, p.Y, 0) * (secret ? 0.12f : 0.42f));
        else if (crystal) nObj = Facet(p, no, r);
        var nw = pose.ToWorld(nObj);
        var vw = -rdw;
        var refl = Vector3.Normalize(rdw - 2 * Vector3.Dot(rdw, nw) * nw);
        float ndv = MathF.Max(Vector3.Dot(nw, vw), 0.0001f);

        // Ombre douce dans les creux et près de l'aiguille.
        float ao = 1, sc = 0.55f;
        for (int i = 1; i <= 3; i++) { float s = 0.04f * i; ao -= (s - MathF.Min(Sdf(m, p + no * s), s)) * sc; sc *= 0.7f; }
        ao = Math.Clamp(ao, 0.35f, 1f);

        Vector3 col;
        if (secret && !needle)
        {
            col = enamel ? Medal(m, p, r, nw, vw, refl, ndv, ao) : Lacquer(p, r, no, nw, refl, ndv, ao, engrave);
            col += Stars(p, nw) * (enamel ? 0.55f : 1f);   // plus discrètes sur l'image, pour la laisser lire
        }
        else if (enamel)
        {
            var tex = Face(m, 0.5f + p.X / RI * 0.5f, 0.5f - p.Y / RI * 0.5f);
            var hv = Vector3.Normalize(LKey + vw);
            float ndl = MathF.Max(Vector3.Dot(nw, LKey), 0), ndf = MathF.Max(Vector3.Dot(nw, LFill), 0);
            col = tex * (0.62f + 0.38f * ndl + 0.12f * ndf) * ao;
            float spec = MathF.Pow(MathF.Max(Vector3.Dot(nw, hv), 0), 170f);
            col += new Vector3(1f, 0.97f, 0.92f) * (spec * 1.1f);
            col += Env(refl) * (0.02f + 0.98f * Fresnel(ndv)) * 0.32f * ao;   // le vernis reflète le studio
            // Le bord du creux, tout près de la paroi, s'assombrit : on sent la profondeur de l'émail.
            col *= 0.72f + 0.28f * Smooth(0.0f, 0.045f, RI - r);
        }
        else if (crystal) col = Crystal(p, nw, rdw, refl, ndv, ao, engrave);
        else
        {
            float F = Fresnel(ndv);
            var f0 = albedo;
            var spec = f0 + (Vector3.One - f0) * F;
            col = spec * Env(refl) * ao * (engrave > 0 ? 1 - 0.55f * engrave : 1f);
            col += f0 * (0.10f + 0.22f * MathF.Max(Vector3.Dot(nw, LKey), 0)) * ao;
        }

        // Retour à l'écran : léger écrasement des hautes lumières, puis gamma.
        col = new Vector3(1 - MathF.Exp(-col.X * 1.25f), 1 - MathF.Exp(-col.Y * 1.25f), 1 - MathF.Exp(-col.Z * 1.25f));
        col = new Vector3(MathF.Pow(col.X, 1 / 2.2f), MathF.Pow(col.Y, 1 / 2.2f), MathF.Pow(col.Z, 1 / 2.2f));
        return new Vector4(col, 1f);
    }

    // ---- Essai « Secret » : noir profond, or, ciel étoilé ----
    private static readonly Vector3 Gold = new(1.0f, 0.62f, 0.19f);

    /// <summary>Filtre noir et or : les ombres restent noires, les lumières deviennent de l'or puis du champagne.</summary>
    private static Vector3 BlackGold(float t)
    {
        var black = new Vector3(0.0025f, 0.002f, 0.003f);
        var bronze = new Vector3(0.075f, 0.038f, 0.008f);
        var champagne = new Vector3(0.82f, 0.62f, 0.28f);
        if (t < 0.45f) return Vector3.Lerp(black, bronze, Smooth(0.08f, 0.45f, t));
        if (t < 0.78f) return Vector3.Lerp(bronze, Gold * 0.72f, Smooth(0.45f, 0.78f, t));
        return Vector3.Lerp(Gold * 0.72f, champagne, Smooth(0.78f, 1f, t));
    }

    /// <summary>L'illustration frappée en bas-relief : la lumière rasante fait ressortir les volumes.</summary>
    private static Vector3 Medal(PinModel m, Vector3 p, float r, Vector3 nw, Vector3 vw, Vector3 refl, float ndv, float ao)
    {
        float t = Plane(m.Tone, 0.5f + p.X / RI * 0.5f, 0.5f - p.Y / RI * 0.5f);
        var tint = BlackGold(MathF.Pow(t, 0.72f));           // les ombres sont relevées pour que le relief s'y voie
        float ndl = MathF.Max(Vector3.Dot(nw, LKey), 0), ndf = MathF.Max(Vector3.Dot(nw, LFill), 0);
        var col = tint * (0.25f + 1.05f * ndl * ndl + 0.2f * ndf) * ao;
        col += tint * Env(refl) * 0.55f * ao;                                   // métal : reflet teinté
        float spec = MathF.Pow(MathF.Max(Vector3.Dot(nw, Vector3.Normalize(LKey + vw)), 0), 60f);
        col += Vector3.Lerp(tint, new Vector3(1f, 0.85f, 0.55f), 0.45f) * (spec * (0.45f + 0.7f * t));
        // Lumière rasante : les pentes tournées vers la lampe s'allument d'or, même dans les ombres.
        float slope = MathF.Sqrt(MathF.Max(0, 1 - nw.Z * nw.Z));
        col += Gold * (0.55f * slope * MathF.Pow(ndl, 3f)) * ao;
        col += Env(refl) * new Vector3(1f, 0.82f, 0.55f) * ((0.015f + Fresnel(ndv)) * 0.12f);   // vernis chaud                    // vernis
        return col * (0.7f + 0.3f * Smooth(0.0f, 0.05f, RI - r));
    }

    /// <summary>Laque noire de piano, filets et lettres d'or.</summary>
    private static Vector3 Lacquer(Vector3 p, float r, Vector3 no, Vector3 nw, Vector3 refl, float ndv, float ao, float engrave)
    {
        // Or : liseré intérieur, arête extérieure, et tout ce qui est gravé.
        float inner = 1 - Smooth(RI + 0.022f, RI + 0.030f, r);
        float outer = Smooth(R - 0.058f, R - 0.050f, r) * Smooth(0.035f, 0.055f, MathF.Abs(p.Z));
        float g = Math.Clamp(MathF.Max(MathF.Max(inner, outer), engrave * 1.3f), 0f, 1f);
        if (p.Z < 0 && r < RB) g = Math.Clamp(engrave * 1.3f, 0f, 1f);
        var env = Env(refl) * new Vector3(1f, 0.9f, 0.72f);      // studio réchauffé : un noir sans bleu
        var black = new Vector3(0.004f, 0.0035f, 0.005f) + env * (0.035f + 0.75f * Fresnel(ndv)) * new Vector3(1f, 0.93f, 0.8f);
        var gold = (Gold + (Vector3.One - Gold) * Fresnel(ndv)) * env * 1.1f + Gold * (0.12f + 0.3f * MathF.Max(Vector3.Dot(nw, LKey), 0));
        return Vector3.Lerp(black, gold, g) * (0.55f + 0.45f * ao);
    }

    private static float Hash(int x, int y, int k)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + k * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) / (float)uint.MaxValue;
        }
    }

    /// <summary>
    /// Paillettes en ciel étoilé : une grille invisible sur le pin's, certaines cases contiennent une étoile. Chacune s'allume
    /// sous ses propres angles : elles scintillent quand on tourne le pin's. Quelques grandes étoiles ont quatre branches.
    /// </summary>
    private static Vector3 Stars(Vector3 p, Vector3 nw)
    {
        var sum = Vector3.Zero;
        // Petites paillettes.
        const float cell = 0.042f;
        int cx = (int)MathF.Floor(p.X / cell), cy = (int)MathF.Floor(p.Y / cell), side = p.Z < 0 ? 7 : 0;
        if (Hash(cx, cy, 1 + side) < 0.22f)
        {
            float dx = p.X / cell - cx - 0.25f - 0.5f * Hash(cx, cy, 2), dy = p.Y / cell - cy - 0.25f - 0.5f * Hash(cx, cy, 3);
            float size = 0.09f + 0.16f * Hash(cx, cy, 4);
            float shape = MathF.Exp(-(dx * dx + dy * dy) / (size * size));
            float wave = 0.5f + 0.5f * MathF.Sin(Hash(cx, cy, 5) * 6.2832f + nw.X * 13f + nw.Y * 11f);
            sum += new Vector3(1.0f, 0.86f, 0.55f) * (shape * (0.12f + 2.4f * wave * wave * wave * wave));
        }
        // Grandes étoiles à quatre branches, plus rares.
        const float big = 0.23f;
        int bx = (int)MathF.Floor(p.X / big), by = (int)MathF.Floor(p.Y / big);
        if (Hash(bx, by, 11 + side) < 0.45f)
        {
            float dx = (p.X / big - bx - 0.3f - 0.4f * Hash(bx, by, 12)) * big, dy = (p.Y / big - by - 0.3f - 0.4f * Hash(bx, by, 13)) * big;
            float wave = 0.5f + 0.5f * MathF.Sin(Hash(bx, by, 14) * 6.2832f + nw.X * 8f - nw.Y * 9f);
            float power = 0.25f + 1.9f * wave * wave * wave;
            float ax = MathF.Abs(dx), ay = MathF.Abs(dy);
            float rays = MathF.Exp(-ax / 0.0035f) * MathF.Exp(-ay / 0.022f) + MathF.Exp(-ay / 0.0035f) * MathF.Exp(-ax / 0.022f);
            float core = MathF.Exp(-(dx * dx + dy * dy) / (0.0075f * 0.0075f));
            sum += new Vector3(1.0f, 0.93f, 0.74f) * ((rays * 1.2f + core * 1.6f) * power);
        }
        return sum;
    }

    /// <summary>Taille le cristal : la surface ronde est remplacée par de petites faces planes, chacune penchée à sa façon.</summary>
    private static Vector3 Facet(Vector3 p, Vector3 n, float r)
    {
        float a = (MathF.Atan2(p.Y, p.X) / (2 * MathF.PI) + 0.5f) * Sectors;
        int i = (int)a; float inside = a - i;
        // Sur le devant, deux couronnes de triangles : la moitié intérieure et la moitié extérieure de chaque secteur.
        if (n.Z < -0.6f && r < TableRadius) return n;
        bool outer = OuterCrown(inside, r);
        float angle = ((i + (outer ? 0.5f : inside < 0.5f ? 0.15f : 0.85f)) / Sectors - 0.5f) * 2 * MathF.PI;
        var radial = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
        var tangent = new Vector3(-radial.Y, radial.X, 0);
        if (MathF.Abs(n.Z) > 0.6f)
        {
            float lean = outer ? 0.42f : -0.30f;
            float side = outer ? ((i & 1) == 0 ? 0.20f : -0.20f) : (inside < 0.5f ? -0.34f : 0.34f);
            return Vector3.Normalize(n + radial * lean + tangent * side);
        }
        // La tranche : des pans droits.
        return Vector3.Normalize(radial * MathF.Sqrt(MathF.Max(0, 1 - n.Z * n.Z)) + new Vector3(0, 0, n.Z) + new Vector3(0, 0, (i & 1) == 0 ? 0.3f : -0.3f));
    }

    /// <summary>
    /// Cristal violet : une gemme sombre et profonde où chaque face a sa propre teinte (de l'indigo au rose-violet), avec des
    /// éclats blancs sur les faces tournées vers la lumière et un liseré sur les arêtes.
    /// </summary>
    private static Vector3 Crystal(Vector3 p, Vector3 nw, Vector3 rdw, Vector3 refl, float ndv, float ao, float engrave)
    {
        // Une teinte par face : la normale taillée identifie la face ; l'orientation à l'écran la fait changer quand on tourne.
        float h = FacetSeed(p);
        float flash = 0.5f + 0.5f * MathF.Sin(h * 6.2832f + nw.X * 9f + nw.Y * 7f);
        flash *= flash;
        var deep = new Vector3(0.018f, 0.002f, 0.085f);
        var bright = Vector3.Lerp(new Vector3(0.20f, 0.04f, 0.85f), new Vector3(0.75f, 0.10f, 0.80f), h);
        var col = Vector3.Lerp(deep, bright, flash * 0.85f);
        col += Env(refl) * new Vector3(0.55f, 0.35f, 1.0f) * (0.05f + 0.75f * Fresnel(ndv));
        float glint = MathF.Pow(MathF.Max(Vector3.Dot(refl, LKey), 0), 28f) + 0.6f * MathF.Pow(MathF.Max(Vector3.Dot(refl, LFill), 0), 28f);
        if (h > 0.86f) glint += 0.5f * flash;                       // quelques faces accrochent toujours la lumière
        col += new Vector3(1.6f, 1.25f, 2.0f) * glint;
        // Au dos, la grande face centrale reste sombre et calme : le texte gravé s'y lit.
        float rr = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
        if (p.Z < 0 && rr < TableRadius) col = new Vector3(0.075f, 0.012f, 0.27f) * (1.25f - rr) + Env(refl) * new Vector3(0.05f, 0.03f, 0.10f);
        col *= 0.6f + 0.4f * ao;
        // Gravure dépolie, claire sur le cristal sombre.
        return Vector3.Lerp(col, new Vector3(0.85f, 0.70f, 1.15f), engrave * 0.8f);
    }

    /// <summary>Un nombre entre 0 et 1 propre à chaque face (et non à chaque pixel, qui donnerait du grain).</summary>
    private static float FacetSeed(Vector3 p)
    {
        float a = (MathF.Atan2(p.Y, p.X) / (2 * MathF.PI) + 0.5f) * Sectors;
        float r = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
        int part = p.Z < 0 && r < TableRadius ? 0 : OuterCrown(a - (int)a, r) ? 1 : (a - (int)a) < 0.5f ? 2 : 3;
        int sector = part == 0 ? 0 : (int)a % Sectors;
        float v = MathF.Sin(sector * 12.9898f + part * 78.233f + (p.Z < 0 ? 37.7f : 0f)) * 43758.5453f;
        return v - MathF.Floor(v);
    }

    private const int Sectors = 22;
    private const float TableRadius = 0.46f;                 // au dos, une grande face plate au centre
    private static bool OuterCrown(float inside, float r) => r > (RI + R) / 2 + (MathF.Abs(inside - 0.5f) - 0.25f) * 0.16f;

    /// <summary>
    /// Dessine le pin's dans <paramref name="pixels"/> (BGRA 8 bits, alpha prémultiplié, fond transparent), taille <paramref name="w"/> × <paramref name="h"/>.
    /// Les bords sont lissés : seuls les pixels qui touchent un contour sont calculés plusieurs fois.
    /// </summary>
    public static void Render(PinModel m, PinPose pose, float zoom, int w, int h, int[] pixels)
    {
        var col = new Vector4[w * h]; var dep = new float[w * h];
        float half = MathF.Min(w, h) / 2f;
        float Sx(float x) => (x + 0.5f - w / 2f) / half;
        float Sy(float y) => -(y + 0.5f - h / 2f) / half;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++) col[y * w + x] = Shade(m, pose, zoom, Sx(x), Sy(y), out dep[y * w + x]);
        });
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                var c = col[i];
                bool edge = false;
                float d0 = dep[i];
                for (int k = 0; k < 4 && !edge; k++)
                {
                    int nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0), ny = y + (k == 2 ? -1 : k == 3 ? 1 : 0);
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    float d1 = dep[ny * w + nx];
                    if ((d0 < 0) != (d1 < 0) || (d0 >= 0 && MathF.Abs(d0 - d1) > 0.035f)) edge = true;
                    // Les arêtes du cristal ne changent pas la distance : on les repère à la couleur.
                    else if (m.Tier == PinTier.Cristal && d0 >= 0 && Vector4.DistanceSquared(c, col[ny * w + nx]) > 0.025f) edge = true;
                }
                if (edge)
                {
                    var sum = c.W > 0 ? new Vector4(c.X, c.Y, c.Z, 1) : Vector4.Zero;
                    sum = new Vector4(sum.X * sum.W, sum.Y * sum.W, sum.Z * sum.W, sum.W);
                    foreach (var (ox, oy) in Offsets)
                    {
                        var s = Shade(m, pose, zoom, Sx(x + ox), Sy(y + oy), out _);
                        sum += new Vector4(s.X * s.W, s.Y * s.W, s.Z * s.W, s.W);
                    }
                    c = sum / 5f;   // déjà prémultiplié
                    pixels[i] = Pack(c.X, c.Y, c.Z, c.W);
                }
                else pixels[i] = Pack(c.X * c.W, c.Y * c.W, c.Z * c.W, c.W);
            }
        });
    }

    private static readonly (float, float)[] Offsets = { (-0.33f, -0.17f), (0.17f, -0.33f), (0.33f, 0.17f), (-0.17f, 0.33f) };

    private static int Pack(float r, float g, float b, float a)
    {
        static int B(float v) => (int)(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);
        return (B(a) << 24) | (B(r) << 16) | (B(g) << 8) | B(b);
    }
}
