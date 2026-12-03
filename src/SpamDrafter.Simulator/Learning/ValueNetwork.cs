using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Phase 17, lot C : petit réseau de neurones (perceptron multicouche) qui estime la <b>probabilité de gagner</b>
/// à partir d'une position décrite par <see cref="PositionEncoder"/>.
/// <para>
/// Fonctionnement : les chiffres de la position sont d'abord ramenés à une échelle commune (moyenne 0, écart 1, mesurés
/// sur les données d'apprentissage), puis passent par des couches cachées (ReLU), puis une dernière couche donne un nombre
/// transformé en probabilité (sigmoïde). Écrit à la main en C#, sans bibliothèque : il tourne sur le processeur.
/// </para>
/// Lecture sans écriture : <see cref="Predict"/> peut être appelé depuis plusieurs fils d'exécution en même temps.
/// Ce sont des réglages de l'IA (appris), pas des réglages du jeu (D-046).
/// </summary>
public sealed class ValueNetwork
{
    private const string Magic = "SDVN";
    public const int FormatVersion = 1;
    /// <summary>Plafond des chiffres normalisés : une valeur jamais vue pendant l'apprentissage ne fait pas exploser le résultat.</summary>
    private const float InputClamp = 8;

    /// <summary>Tailles des couches : entrées, couches cachées…, 1.</summary>
    public IReadOnlyList<int> Layers { get; }
    public int Inputs => Layers[0];
    /// <summary>Empreinte du codage des positions avec lequel le réseau a appris (<see cref="PositionEncoder.Signature"/>).</summary>
    public string EncoderSignature { get; }
    /// <summary>Texte libre : d'où vient ce réseau (date, données, réglages).</summary>
    public string Origin { get; set; }

    internal readonly float[] Mean;
    internal readonly float[] InvStd;
    /// <summary>Poids de chaque couche, rangés ligne par ligne : [sortie][entrée].</summary>
    internal readonly float[][] Weights;
    internal readonly float[][] Biases;

    internal ValueNetwork(IReadOnlyList<int> layers, string encoderSignature, string origin = "")
    {
        if (layers.Count < 2 || layers[^1] != 1 || layers.Any(n => n <= 0))
            throw new ArgumentException("Couches invalides : il faut au moins une entrée et une sortie unique.", nameof(layers));
        Layers = layers.ToArray();
        EncoderSignature = encoderSignature;
        Origin = origin;
        Mean = new float[layers[0]];
        InvStd = Enumerable.Repeat(1f, layers[0]).ToArray();
        Weights = new float[layers.Count - 1][];
        Biases = new float[layers.Count - 1][];
        for (var l = 0; l < layers.Count - 1; l++)
        {
            Weights[l] = new float[layers[l] * layers[l + 1]];
            Biases[l] = new float[layers[l + 1]];
        }
    }

    /// <summary>Nombre de nombres réglables (poids et biais).</summary>
    public int ParameterCount => Weights.Sum(w => w.Length) + Biases.Sum(b => b.Length);

    /// <summary>Probabilité de gagner (0 à 1) pour le joueur dont la position est décrite.</summary>
    public float Predict(ReadOnlySpan<float> features) => Sigmoid(Logit(features));

    /// <summary>Résultat avant la sigmoïde (« logit ») : 0 = une chance sur deux.</summary>
    public float Logit(ReadOnlySpan<float> features)
    {
        if (features.Length < Inputs) throw new ArgumentException($"Il faut {Inputs} chiffres.", nameof(features));
        var widest = Layers.Max();
        Span<float> a = widest <= 1024 ? stackalloc float[widest] : new float[widest];
        Span<float> b = widest <= 1024 ? stackalloc float[widest] : new float[widest];
        Normalize(features, a);
        var current = a[..Inputs];
        for (var l = 0; l < Weights.Length; l++)
        {
            var next = b[..Layers[l + 1]];
            Forward(l, current, next);
            if (l == Weights.Length - 1) return next[0];
            Relu(next);
            var t = a; a = b; b = t;
            current = a[..Layers[l + 1]];
        }
        throw new InvalidOperationException();
    }

    internal void Normalize(ReadOnlySpan<float> x, Span<float> into)
    {
        for (var i = 0; i < Inputs; i++)
            into[i] = Math.Clamp((x[i] - Mean[i]) * InvStd[i], -InputClamp, InputClamp);
    }

    /// <summary>Une couche : sortie[o] = biais[o] + Σ poids[o][i] × entrée[i].</summary>
    /// <summary>Normalise seulement les entrées <paramref name="from"/> à <paramref name="to"/> − 1 (politique : la part « coup »).</summary>
    internal void NormalizeRange(ReadOnlySpan<float> x, Span<float> into, int from, int to)
    {
        for (var i = from; i < to; i++)
            into[i] = Math.Clamp((x[i] - Mean[i]) * InvStd[i], -InputClamp, InputClamp);
    }

    /// <summary>
    /// Termine le calcul à partir de la 1ʳᵉ couche déjà calculée (avant ReLU) dans <paramref name="a"/> ; <paramref name="b"/>
    /// sert de brouillon (au moins aussi large que la plus large couche). Renvoie la sortie (logit).
    /// </summary>
    internal float FinishFromFirstLayer(float[] a, float[] b)
    {
        var current = a.AsSpan(0, Layers[1]);
        if (Weights.Length == 1) return current[0];
        Relu(current);
        for (var l = 1; l < Weights.Length; l++)
        {
            var next = b.AsSpan(0, Layers[l + 1]);
            Forward(l, current, next);
            if (l == Weights.Length - 1) return next[0];
            Relu(next);
            (a, b) = (b, a);
            current = a.AsSpan(0, Layers[l + 1]);
        }
        throw new InvalidOperationException();
    }

    internal void Forward(int layer, ReadOnlySpan<float> input, Span<float> output)
    {
        var w = Weights[layer];
        var bias = Biases[layer];
        var n = input.Length;
        for (var o = 0; o < output.Length; o++)
            output[o] = bias[o] + Dot(w.AsSpan(o * n, n), input);
    }

    internal static void Relu(Span<float> x)
    {
        for (var i = 0; i < x.Length; i++) if (x[i] < 0) x[i] = 0;
    }

    internal static float Sigmoid(float z) => 1f / (1f + MathF.Exp(-z));

    /// <summary>Produit scalaire accéléré (instructions vectorielles du processeur quand elles existent).</summary>
    internal static float Dot(ReadOnlySpan<float> x, ReadOnlySpan<float> y)
    {
        var sum = 0f;
        var i = 0;
        if (Vector.IsHardwareAccelerated && x.Length >= Vector<float>.Count)
        {
            var vx = MemoryMarshal.Cast<float, Vector<float>>(x);
            var vy = MemoryMarshal.Cast<float, Vector<float>>(y[..x.Length]);
            var acc = Vector<float>.Zero;
            for (var k = 0; k < vx.Length; k++) acc += vx[k] * vy[k];
            sum = Vector.Sum(acc);
            i = vx.Length * Vector<float>.Count;
        }
        for (; i < x.Length; i++) sum += x[i] * y[i];
        return sum;
    }

    /// <summary>y += a × x (accéléré).</summary>
    internal static void Axpy(float a, ReadOnlySpan<float> x, Span<float> y)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && x.Length >= Vector<float>.Count)
        {
            var vx = MemoryMarshal.Cast<float, Vector<float>>(x);
            var vy = MemoryMarshal.Cast<float, Vector<float>>(y[..x.Length]);
            var va = new Vector<float>(a);
            for (var k = 0; k < vx.Length; k++) vy[k] += va * vx[k];
            i = vx.Length * Vector<float>.Count;
        }
        for (; i < x.Length; i++) y[i] += a * x[i];
    }

    internal ValueNetwork Clone()
    {
        var c = new ValueNetwork(Layers, EncoderSignature, Origin);
        Mean.CopyTo(c.Mean, 0);
        InvStd.CopyTo(c.InvStd, 0);
        for (var l = 0; l < Weights.Length; l++)
        {
            Weights[l].CopyTo(c.Weights[l], 0);
            Biases[l].CopyTo(c.Biases[l], 0);
        }
        return c;
    }

    // ================================================================ fichier

    /// <summary>Enregistre le réseau (fichier binaire : en-tête, empreinte du codage, couches, normalisation, poids).</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        using (var w = new BinaryWriter(File.Create(tmp), Encoding.UTF8))
        {
            w.Write(Encoding.ASCII.GetBytes(Magic));
            w.Write(FormatVersion);
            w.Write(EncoderSignature);
            w.Write(Origin);
            w.Write(Layers.Count);
            foreach (var n in Layers) w.Write(n);
            WriteFloats(w, Mean);
            WriteFloats(w, InvStd);
            for (var l = 0; l < Weights.Length; l++) { WriteFloats(w, Weights[l]); WriteFloats(w, Biases[l]); }
        }
        File.Move(tmp, path, overwrite: true);   // jamais de fichier à moitié écrit
    }

    public static ValueNetwork Load(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != Magic) throw new InvalidDataException($"Ce n'est pas un réseau du Grand Joueur : {path}.");
        var version = r.ReadInt32();
        if (version != FormatVersion) throw new InvalidDataException($"Réseau au format {version}, non pris en charge : {path}.");
        var signature = r.ReadString();
        var origin = r.ReadString();
        var layers = new int[r.ReadInt32()];
        for (var i = 0; i < layers.Length; i++) layers[i] = r.ReadInt32();
        var net = new ValueNetwork(layers, signature, origin);
        ReadFloats(r, net.Mean);
        ReadFloats(r, net.InvStd);
        for (var l = 0; l < net.Weights.Length; l++) { ReadFloats(r, net.Weights[l]); ReadFloats(r, net.Biases[l]); }
        if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException($"Réseau incomplet ou abîmé : {path}.");
        return net;
    }

    private static void WriteFloats(BinaryWriter w, float[] values)
    {
        w.Write(values.Length);
        w.Write(MemoryMarshal.AsBytes(values.AsSpan()));
    }

    private static void ReadFloats(BinaryReader r, float[] into)
    {
        var n = r.ReadInt32();
        if (n != into.Length) throw new InvalidDataException("Réseau abîmé : taille de couche inattendue.");
        var bytes = r.ReadBytes(n * sizeof(float));
        if (bytes.Length != n * sizeof(float)) throw new InvalidDataException("Réseau tronqué.");
        MemoryMarshal.Cast<byte, float>(bytes).CopyTo(into);
        if (into.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Réseau abîmé : valeur non finie.");
    }
}
