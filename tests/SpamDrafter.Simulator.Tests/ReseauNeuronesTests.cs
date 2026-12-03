using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Simulator.Tests;

/// <summary>Phase 17, lot C : petit réseau de neurones (<see cref="ValueNetwork"/>) et son apprentissage (<see cref="ValueTrainer"/>).</summary>
public class ReseauNeuronesTests
{
    /// <summary>
    /// Exemples d'une règle « en croix » : gagné si x0 et x1 ont le même signe. Aucune somme pondérée ne la trouve :
    /// il faut des couches cachées. x2 est constant ; les autres chiffres sont du bruit.
    /// </summary>
    private static ArrayTrainingSet Cross(int count, ulong seed, int dim = 6)
    {
        var rng = new Rng(seed);
        var rows = new float[count * dim];
        var targets = new float[count];
        for (var i = 0; i < count; i++)
        {
            for (var k = 0; k < dim; k++) rows[i * dim + k] = (float)(rng.NextDouble() * 2 - 1);
            rows[i * dim + 2] = 0.5f;
            targets[i] = rows[i * dim] * rows[i * dim + 1] > 0 ? 1 : 0;
        }
        return new ArrayTrainingSet(rows, targets, dim);
    }

    private static readonly TrainerSettings Small = new()
    {
        Hidden = [16, 8], Epochs = 40, BatchSize = 64, LearningRate = 1e-2f, WeightDecay = 0, Seed = 7, MaxThreads = 4,
    };

    [Fact]
    public void Apprend_une_regle_que_les_poids_a_la_main_ne_savent_pas_exprimer()
    {
        var result = ValueTrainer.Train(Cross(4000, 1), "test", Small);
        Assert.Equal(40, result.Epochs.Count);
        Assert.InRange(result.BestEpoch, 1, 40);
        Assert.Equal(400, result.ValidationCount);
        // Contrôle sur des exemples jamais vus.
        var (loss, accuracy) = ValueTrainer.Evaluate(result.Network, Cross(2000, 2));
        Assert.True(accuracy > 0.9, $"Réussite {accuracy:P1}, erreur {loss:0.000}.");
        Assert.True(result.Epochs[^1].TrainLoss < result.Epochs[0].TrainLoss);
    }

    [Fact]
    public void Meme_graine_meme_reseau()
    {
        var data = Cross(1500, 3);
        var settings = Small with { Epochs = 5 };
        var a = ValueTrainer.Train(data, "test", settings).Network;
        var b = ValueTrainer.Train(data, "test", settings).Network;
        for (var l = 0; l < a.Weights.Length; l++)
        {
            Assert.Equal(a.Weights[l], b.Weights[l]);
            Assert.Equal(a.Biases[l], b.Biases[l]);
        }
        var c = ValueTrainer.Train(data, "test", settings with { Seed = 8 }).Network;
        Assert.NotEqual(a.Weights[0], c.Weights[0]);
    }

    [Fact]
    public void Un_chiffre_constant_pendant_l_apprentissage_est_ignore()
    {
        var net = ValueTrainer.Train(Cross(1500, 4), "test", Small with { Epochs = 5 }).Network;
        Assert.Equal(0, net.InvStd[2]);
        float[] x = [0.3f, -0.2f, 0.5f, 0.1f, 0.4f, -0.6f];
        var p = net.Predict(x);
        x[2] = 1000;   // valeur jamais vue : sans effet
        Assert.Equal(p, net.Predict(x));
        Assert.InRange(p, 0, 1);
    }

    [Fact]
    public void Les_egalites_sont_acceptees()
    {
        var data = Cross(500, 5);
        var rows = new float[500 * 6];
        var targets = new float[500];
        for (var i = 0; i < 500; i++) { data.Row(i, rows.AsSpan(i * 6, 6)); targets[i] = i % 5 == 0 ? 0.5f : data.Target(i); }
        var result = ValueTrainer.Train(new ArrayTrainingSet(rows, targets, 6), "test", Small with { Epochs = 3 });
        Assert.All(result.Epochs, e => Assert.True(double.IsFinite(e.TrainLoss) && double.IsFinite(e.ValidationLoss)));
    }

    [Fact]
    public void Un_reseau_enregistre_se_relit_a_l_identique()
    {
        var data = Cross(800, 6);
        var net = ValueTrainer.Train(data, "abc123", Small with { Epochs = 3, Origin = "essai du 20/11/2026" }).Network;
        var path = Path.Combine(Path.GetTempPath(), $"spamdrafter-reseau-{Guid.NewGuid():N}.bin");
        try
        {
            net.Save(path);
            var back = ValueNetwork.Load(path);
            Assert.Equal(net.Layers, back.Layers);
            Assert.Equal("abc123", back.EncoderSignature);
            Assert.Equal("essai du 20/11/2026", back.Origin);
            var x = new float[6];
            for (var i = 0; i < 50; i++)
            {
                data.Row(i, x);
                Assert.Equal(net.Predict(x), back.Predict(x));
            }

            // Fichier tronqué ou étranger : refusé avec un message clair.
            var bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(path, bytes[..(bytes.Length - 10)]);
            Assert.ThrowsAny<Exception>(() => ValueNetwork.Load(path));
            File.WriteAllText(path, "pas un réseau");
            Assert.Throws<InvalidDataException>(() => ValueNetwork.Load(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>Exemples regroupés par « duel » de 10 positions.</summary>
    private sealed class Grouped(ITrainingSet inner) : ITrainingSet
    {
        public int Count => inner.Count;
        public int Dimension => inner.Dimension;
        public void Row(int index, Span<float> into) => inner.Row(index, into);
        public float Target(int index) => inner.Target(index);
        public int Group(int index) => index / 10;
    }

    [Fact]
    public void Les_positions_d_un_meme_duel_restent_du_meme_cote()
    {
        var data = new Grouped(Cross(1000, 10));
        var (train, validation) = ValueTrainer.Split(data, 0.2, new Rng(1));
        Assert.Equal(1000, train.Length + validation.Length);
        Assert.Equal(200, validation.Length);   // 20 groupes de 10
        Assert.Empty(train.Select(i => i / 10).Intersect(validation.Select(i => i / 10)));
        // Même graine → même séparation.
        Assert.Equal(validation, ValueTrainer.Split(data, 0.2, new Rng(1)).Validation);
    }

    [Fact]
    public void Couches_invalides_refusees()
    {
        Assert.Throws<ArgumentException>(() => ValueTrainer.Train(Cross(100, 9), "t", Small with { Hidden = [0] }));
        Assert.Throws<ArgumentException>(() => ValueTrainer.Train(Cross(1, 9), "t", Small));
    }
}
