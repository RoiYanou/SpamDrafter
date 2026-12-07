namespace SpamDrafter.App.ViewModels;

/// <summary>
/// Limite les fils de calcul pendant une cuisine (mesure du 06/12/2026, docs/rapports/MESURE_LAG_GENERATION.md) : avec tous les cœurs pris
/// et le ramasse-miettes qui arrête tout, l'interface tombait à 17 images/s (pauses de 618 ms sur 2,3 s) ; avec la moitié des cœurs le calcul
/// dure autant mais les gels disparaissent. Les fils sont ceux du pool, que les moteurs utilisent via <c>Parallel.For</c>.
/// </summary>
public static class CalcLimit
{
    /// <summary>Nombre de fils de calcul : la moitié des cœurs à partir de 12, sinon 2 cœurs de moins (au moins 1) ; au plus tous les cœurs moins un.</summary>
    public static int Workers => Environment.ProcessorCount switch { >= 12 => Environment.ProcessorCount / 2, >= 6 => Environment.ProcessorCount - 2, var c => Math.Max(1, c - 1) };

    /// <summary>Applique la limite ; <see cref="IDisposable.Dispose"/> remet les réglages d'origine.</summary>
    public static IDisposable Apply()
    {
        ThreadPool.GetMaxThreads(out var maxWorkers, out var maxIo);
        ThreadPool.GetMinThreads(out var minWorkers, out var minIo);
        var cap = Workers;
        if (cap >= maxWorkers) return new Restore(null);
        ThreadPool.SetMinThreads(Math.Min(minWorkers, cap), minIo);
        ThreadPool.SetMaxThreads(cap, maxIo);
        return new Restore((maxWorkers, maxIo, minWorkers, minIo));
    }

    private sealed class Restore((int MaxW, int MaxIo, int MinW, int MinIo)? old) : IDisposable
    {
        public void Dispose()
        {
            if (old is not { } o) return;
            ThreadPool.SetMaxThreads(o.MaxW, o.MaxIo);
            ThreadPool.SetMinThreads(o.MinW, o.MinIo);
        }
    }
}
