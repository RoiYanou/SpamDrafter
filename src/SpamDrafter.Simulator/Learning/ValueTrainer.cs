using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Exemples d'apprentissage : des positions (chiffres de <see cref="PositionEncoder"/>) et le résultat obtenu
/// (1 = victoire du joueur décrit, 0 = défaite, 0,5 = égalité). Le lot B fournira une version lue dans un fichier.
/// </summary>
public interface ITrainingSet
{
    int Count { get; }
    int Dimension { get; }
    /// <summary>Copie les chiffres de l'exemple <paramref name="index"/> dans <paramref name="into"/>.</summary>
    void Row(int index, Span<float> into);
    float Target(int index);
    /// <summary>
    /// Groupe de l'exemple (en pratique : le duel d'où vient la position). Les exemples d'un même groupe vont tous du même
    /// côté (apprentissage ou contrôle) : deux positions d'un même duel se ressemblent trop pour contrôler honnêtement.
    /// Par défaut, chaque exemple est son propre groupe.
    /// </summary>
    int Group(int index) => index;
}

/// <summary>Exemples rangés en mémoire, ligne après ligne.</summary>
public sealed class ArrayTrainingSet : ITrainingSet
{
    private readonly float[] _rows;
    private readonly float[] _targets;
    public int Count => _targets.Length;
    public int Dimension { get; }

    public ArrayTrainingSet(float[] rows, float[] targets, int dimension)
    {
        if (rows.Length != targets.Length * dimension) throw new ArgumentException("Nombre de chiffres incohérent.");
        _rows = rows; _targets = targets; Dimension = dimension;
    }

    public void Row(int index, Span<float> into) => _rows.AsSpan(index * Dimension, Dimension).CopyTo(into);
    public float Target(int index) => _targets[index];
}

/// <summary>Réglages de l'apprentissage (réglages de l'outil, pas du jeu).</summary>
public sealed record TrainerSettings
{
    /// <summary>Tailles des couches cachées.</summary>
    public IReadOnlyList<int> Hidden { get; init; } = [64, 32];
    /// <summary>Passages complets sur les exemples.</summary>
    public int Epochs { get; init; } = 10;
    public int BatchSize { get; init; } = 256;
    public float LearningRate { get; init; } = 1e-3f;
    /// <summary>Freinage des poids (« weight decay ») : limite l'apprentissage par cœur.</summary>
    public float WeightDecay { get; init; } = 1e-4f;
    /// <summary>Part des exemples gardés à part pour le contrôle (jamais appris).</summary>
    public double ValidationShare { get; init; } = 0.1;
    public ulong Seed { get; init; } = 1;
    /// <summary>
    /// Nombre de morceaux de chaque lot calculés en parallèle. Fixe (indépendant du nombre de cœurs) pour que le résultat
    /// ne dépende pas de l'ordinateur… à la précision des instructions vectorielles près.
    /// </summary>
    public int Chunks { get; init; } = 16;
    /// <summary>Cœurs utilisés au plus (0 = tous).</summary>
    public int MaxThreads { get; init; } = 0;
    /// <summary>Texte rangé dans le réseau (<see cref="ValueNetwork.Origin"/>).</summary>
    public string Origin { get; init; } = "";
    /// <summary>
    /// Réseau de départ (phase 20) : l'apprentissage continue à partir de ses poids et garde sa normalisation, au lieu de
    /// partir de zéro (mêmes couches et même empreinte exigées). Sert à corriger un réseau avec peu d'exemples plus justes.
    /// </summary>
    public ValueNetwork? Start { get; init; }
}

/// <summary>Bilan d'un passage sur les exemples.</summary>
/// <param name="TrainLoss">Erreur moyenne sur les exemples appris (entropie croisée ; plus bas = mieux).</param>
/// <param name="ValidationLoss">Même mesure sur les exemples de contrôle : si elle remonte alors que l'autre baisse, le réseau apprend par cœur.</param>
/// <param name="ValidationAccuracy">Part des positions de contrôle (hors égalités) dont le vainqueur est bien deviné.</param>
public sealed record EpochReport(int Epoch, double TrainLoss, double ValidationLoss, double ValidationAccuracy);

public sealed record TrainingResult(ValueNetwork Network, IReadOnlyList<EpochReport> Epochs, int BestEpoch, int TrainCount, int ValidationCount);

/// <summary>
/// Phase 17, lot C : apprentissage du <see cref="ValueNetwork"/> (descente de gradient avec l'optimiseur AdamW,
/// entropie croisée). Le réseau gardé est celui du passage qui a la plus petite erreur sur les exemples de contrôle.
/// </summary>
public static class ValueTrainer
{
    private const float Beta1 = 0.9f, Beta2 = 0.999f, Epsilon = 1e-8f;

    public static TrainingResult Train(ITrainingSet data, string encoderSignature, TrainerSettings settings,
        IProgress<EpochReport>? progress = null, CancellationToken cancel = default)
    {
        if (data.Count < 2) throw new ArgumentException("Il faut au moins 2 exemples.", nameof(data));
        var dim = data.Dimension;
        var rng = new Rng(settings.Seed);

        var (train, validation) = Split(data, settings.ValidationShare, rng);

        var layers = new List<int> { dim };
        layers.AddRange(settings.Hidden);
        layers.Add(1);
        ValueNetwork net;
        if (settings.Start is { } startNet)
        {
            if (startNet.EncoderSignature != encoderSignature || !startNet.Layers.SequenceEqual(layers))
                throw new ArgumentException($"Le réseau de départ n'a pas la même forme ({string.Join("x", startNet.Layers)}, empreinte {startNet.EncoderSignature}) " +
                                            $"que celui demandé ({string.Join("x", layers)}, empreinte {encoderSignature}).");
            net = startNet.Clone();
            net.Origin = settings.Origin;
        }
        else
        {
            net = new ValueNetwork(layers, encoderSignature, settings.Origin);
            FitNormalization(data, train, net);
            Initialize(net, rng);
        }

        var adam = new Adam(net);
        var grads = Enumerable.Range(0, settings.Chunks).Select(_ => new Gradient(net)).ToArray();
        var parallel = new ParallelOptions
        {
            MaxDegreeOfParallelism = settings.MaxThreads > 0 ? settings.MaxThreads : -1,
            CancellationToken = cancel,
        };

        var reports = new List<EpochReport>();
        ValueNetwork best = net.Clone();
        var bestLoss = double.MaxValue;
        var bestEpoch = 0;
        var step = 0;
        for (var epoch = 1; epoch <= settings.Epochs; epoch++)
        {
            Shuffle(train, rng);
            double trainLoss = 0;
            for (var start = 0; start < train.Length; start += settings.BatchSize)
            {
                cancel.ThrowIfCancellationRequested();
                var batch = train.AsMemory(start, Math.Min(settings.BatchSize, train.Length - start));
                var chunkSize = (batch.Length + settings.Chunks - 1) / settings.Chunks;
                Parallel.For(0, settings.Chunks, parallel, c =>
                {
                    var g = grads[c];
                    g.Clear();
                    var from = c * chunkSize;
                    var to = Math.Min(batch.Length, from + chunkSize);
                    var x = new float[dim];
                    for (var k = from; k < to; k++)
                    {
                        var i = batch.Span[k];
                        data.Row(i, x);
                        g.Loss += Backward(net, x, data.Target(i), g);
                    }
                });
                // Somme des morceaux dans un ordre fixe (même résultat d'une exécution à l'autre).
                for (var c = 1; c < grads.Length; c++) grads[0].Add(grads[c]);
                trainLoss += grads[0].Loss;
                adam.Step(net, grads[0], batch.Length, settings, ++step);
            }

            var (vLoss, vAcc) = Evaluate(net, data, validation, parallel);
            var report = new EpochReport(epoch, trainLoss / train.Length, vLoss, vAcc);
            reports.Add(report);
            progress?.Report(report);
            if (vLoss < bestLoss) { bestLoss = vLoss; bestEpoch = epoch; best = net.Clone(); }
        }
        return new TrainingResult(best, reports, bestEpoch, train.Length, validation.Length);
    }

    /// <summary>Erreur moyenne et part de vainqueurs bien devinés sur les exemples donnés.</summary>
    public static (double Loss, double Accuracy) Evaluate(ValueNetwork net, ITrainingSet data, IReadOnlyList<int> indices,
        ParallelOptions? parallel = null)
    {
        var chunks = 16;
        var size = (indices.Count + chunks - 1) / chunks;
        var loss = new double[chunks];
        var good = new int[chunks];
        var decided = new int[chunks];
        Parallel.For(0, chunks, parallel ?? new ParallelOptions(), c =>
        {
            var x = new float[data.Dimension];
            for (var k = c * size; k < Math.Min(indices.Count, (c + 1) * size); k++)
            {
                data.Row(indices[k], x);
                var y = data.Target(indices[k]);
                var p = Math.Clamp(net.Predict(x), 1e-7f, 1 - 1e-7f);
                loss[c] += -(y * Math.Log(p) + (1 - y) * Math.Log(1 - p));
                if (y is 0 or 1) { decided[c]++; if ((p > 0.5f) == (y > 0.5f)) good[c]++; }
            }
        });
        var n = Math.Max(1, indices.Count);
        var d = decided.Sum();
        return (loss.Sum() / n, d == 0 ? 0 : good.Sum() / (double)d);
    }

    public static (double Loss, double Accuracy) Evaluate(ValueNetwork net, ITrainingSet data) =>
        Evaluate(net, data, Enumerable.Range(0, data.Count).ToArray());

    // ================================================================ détails

    /// <summary>
    /// Séparation apprentissage / contrôle par <b>groupes</b> (duels), au hasard mais toujours la même pour une graine.
    /// S'il n'y a qu'un groupe, la séparation se fait exemple par exemple.
    /// </summary>
    internal static (int[] Train, int[] Validation) Split(ITrainingSet data, double share, Rng rng)
    {
        var groupOf = new int[data.Count];
        for (var i = 0; i < data.Count; i++) groupOf[i] = data.Group(i);
        var groups = groupOf.Distinct().Order().ToArray();
        if (groups.Length < 2)
        {
            groups = Enumerable.Range(0, data.Count).ToArray();
            groupOf = groups.ToArray();
        }
        Shuffle(groups, rng);
        var count = Math.Clamp((int)Math.Round(groups.Length * share), 1, groups.Length - 1);
        var held = groups[..count].ToHashSet();
        var validation = Enumerable.Range(0, data.Count).Where(i => held.Contains(groupOf[i])).ToArray();
        var train = Enumerable.Range(0, data.Count).Where(i => !held.Contains(groupOf[i])).ToArray();
        return (train, validation);
    }

    private static void Shuffle(int[] a, Rng rng)
    {
        for (var i = a.Length - 1; i > 0; i--)
        {
            var j = rng.Next(0, i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
    }

    /// <summary>Moyenne et écart type de chaque chiffre sur les exemples appris ; un chiffre constant est ignoré.</summary>
    private static void FitNormalization(ITrainingSet data, int[] train, ValueNetwork net)
    {
        var dim = data.Dimension;
        var sum = new double[dim];
        var sq = new double[dim];
        var x = new float[dim];
        foreach (var i in train)
        {
            data.Row(i, x);
            for (var k = 0; k < dim; k++) { sum[k] += x[k]; sq[k] += (double)x[k] * x[k]; }
        }
        for (var k = 0; k < dim; k++)
        {
            var mean = sum[k] / train.Length;
            var variance = Math.Max(0, sq[k] / train.Length - mean * mean);
            var std = Math.Sqrt(variance);
            net.Mean[k] = (float)mean;
            // Constant pendant l'apprentissage : le réseau n'en a rien appris, il l'ignore donc ensuite.
            net.InvStd[k] = std < 1e-6 ? 0 : (float)(1 / std);
        }
    }

    /// <summary>Poids de départ au hasard (méthode de He, adaptée à ReLU) ; biais à 0.</summary>
    internal static void Initialize(ValueNetwork net, Rng rng)
    {
        for (var l = 0; l < net.Weights.Length; l++)
        {
            var limit = (float)Math.Sqrt(6.0 / net.Layers[l]);
            var w = net.Weights[l];
            for (var i = 0; i < w.Length; i++) w[i] = (float)((rng.NextDouble() * 2 - 1) * limit);
        }
    }

    /// <summary>Passe avant puis arrière sur un exemple ; ajoute ses gradients à <paramref name="g"/> ; renvoie son erreur.</summary>
    private static double Backward(ValueNetwork net, float[] x, float y, Gradient g)
    {
        var n = net.Weights.Length;
        var acts = g.Activations;
        net.Normalize(x, acts[0]);
        for (var l = 0; l < n; l++)
        {
            net.Forward(l, acts[l], acts[l + 1]);
            if (l < n - 1) ValueNetwork.Relu(acts[l + 1]);
        }
        var z = acts[n][0];
        var p = ValueNetwork.Sigmoid(z);
        var pc = Math.Clamp(p, 1e-7f, 1 - 1e-7f);
        var loss = -(y * Math.Log(pc) + (1 - y) * Math.Log(1 - pc));

        // Dérivée de l'entropie croisée par rapport au logit : p − y.
        var delta = g.Deltas;
        delta[n][0] = p - y;
        for (var l = n - 1; l >= 0; l--)
        {
            var input = acts[l];
            var dOut = delta[l + 1];
            var inSize = net.Layers[l];
            var gw = g.Weights[l];
            var gb = g.Biases[l];
            for (var o = 0; o < dOut.Length; o++)
            {
                var d = dOut[o];
                if (d == 0) continue;
                gb[o] += d;
                ValueNetwork.Axpy(d, input, gw.AsSpan(o * inSize, inSize));
            }
            if (l == 0) break;
            // Erreur renvoyée vers la couche précédente, seulement là où ReLU laissait passer.
            var dIn = delta[l];
            Array.Clear(dIn);
            var w = net.Weights[l];
            for (var o = 0; o < dOut.Length; o++)
                if (dOut[o] != 0) ValueNetwork.Axpy(dOut[o], w.AsSpan(o * inSize, inSize), dIn);
            for (var i = 0; i < inSize; i++) if (input[i] <= 0) dIn[i] = 0;
        }
        return loss;
    }

    /// <summary>Gradients accumulés par un morceau de lot, et ses tableaux de travail.</summary>
    internal sealed class Gradient
    {
        public readonly float[][] Weights, Biases, Activations, Deltas;
        public double Loss;

        public Gradient(ValueNetwork net)
        {
            Weights = net.Weights.Select(w => new float[w.Length]).ToArray();
            Biases = net.Biases.Select(b => new float[b.Length]).ToArray();
            Activations = net.Layers.Select(n => new float[n]).ToArray();
            Deltas = net.Layers.Select(n => new float[n]).ToArray();
        }

        public void Clear()
        {
            foreach (var w in Weights) Array.Clear(w);
            foreach (var b in Biases) Array.Clear(b);
            Loss = 0;
        }

        public void Add(Gradient o)
        {
            for (var l = 0; l < Weights.Length; l++)
            {
                ValueNetwork.Axpy(1, o.Weights[l], Weights[l]);
                ValueNetwork.Axpy(1, o.Biases[l], Biases[l]);
            }
            Loss += o.Loss;
        }
    }

    /// <summary>Optimiseur AdamW : chaque poids avance selon la moyenne de ses gradients récents, freinage découplé.</summary>
    internal sealed class Adam(ValueNetwork net)
    {
        private readonly float[][] _mw = net.Weights.Select(w => new float[w.Length]).ToArray();
        private readonly float[][] _vw = net.Weights.Select(w => new float[w.Length]).ToArray();
        private readonly float[][] _mb = net.Biases.Select(b => new float[b.Length]).ToArray();
        private readonly float[][] _vb = net.Biases.Select(b => new float[b.Length]).ToArray();

        public void Step(ValueNetwork net, Gradient g, int batch, TrainerSettings s, int t)
        {
            var c1 = 1 - MathF.Pow(Beta1, t);
            var c2 = 1 - MathF.Pow(Beta2, t);
            var lr = s.LearningRate;
            for (var l = 0; l < net.Weights.Length; l++)
            {
                Update(net.Weights[l], g.Weights[l], _mw[l], _vw[l], s.WeightDecay);
                Update(net.Biases[l], g.Biases[l], _mb[l], _vb[l], 0);
            }

            void Update(float[] p, float[] grad, float[] m, float[] v, float decay)
            {
                var scale = 1f / batch;
                for (var i = 0; i < p.Length; i++)
                {
                    var gi = grad[i] * scale;
                    m[i] = Beta1 * m[i] + (1 - Beta1) * gi;
                    v[i] = Beta2 * v[i] + (1 - Beta2) * gi * gi;
                    p[i] -= lr * ((m[i] / c1) / (MathF.Sqrt(v[i] / c2) + Epsilon) + decay * p[i]);
                }
            }
        }
    }
}
