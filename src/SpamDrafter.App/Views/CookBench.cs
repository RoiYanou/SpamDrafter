using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

/// <summary>
/// Outil de mesure (développement) : si SPAMDRAFTER_COOKBENCH contient un chemin, l'onglet Cuisine impose 2 cartes, lance une génération
/// et mesure la fluidité de l'interface (durée entre deux images) pendant ce calcul, au repos avant, puis écrit le résumé dans ce fichier
/// et ferme l'application. SPAMDRAFTER_COOKBENCH_CARDS (défaut 2) : nombre de cartes imposées.
/// </summary>
public static class CookBench
{
    private static bool _started;

    public static void TryStart(GeneratorView view)
    {
        if (_started || Environment.GetEnvironmentVariable("SPAMDRAFTER_COOKBENCH") is not { Length: > 0 } path) return;
        if (!view.IsEffectivelyVisible || view.DataContext is not GeneratorViewModel vm || vm.Browser.Items.Count < 10) return;
        _started = true;
        var top = TopLevel.GetTopLevel(view)!;
        DispatcherTimer.RunOnce(() => _ = Run(vm, top, path), TimeSpan.FromSeconds(6));
    }

    private static List<double> Record(TopLevel top, Func<bool> stop, TaskCompletionSource done)
    {
        var dts = new List<double>();
        TimeSpan? last = null;
        void Frame(TimeSpan t)
        {
            if (last is { } l) dts.Add((t - l).TotalMilliseconds);
            last = t;
            if (stop()) { done.TrySetResult(); return; }
            top.RequestAnimationFrame(Frame);
        }
        top.RequestAnimationFrame(Frame);
        return dts;
    }

    private static string Summary(string name, List<double> dts, double seconds)
    {
        if (dts.Count == 0) return $"{name}: aucune image\n";
        var s = dts.OrderBy(x => x).ToList();
        double P(double q) => s[Math.Min(s.Count - 1, (int)(q * s.Count))];
        return $"{name}: images={dts.Count} fps_moyen={dts.Count / seconds:F1} dt_ms médiane={P(0.5):F1} p95={P(0.95):F1} p99={P(0.99):F1} max={s[^1]:F0}\n" +
               $"   >33ms={dts.Count(d => d > 33.4)} >100ms={dts.Count(d => d > 100)} >250ms={dts.Count(d => d > 250)} >500ms={dts.Count(d => d > 500)}\n";
    }

    private static async Task Run(GeneratorViewModel vm, TopLevel top, string path, bool exit = true)
    {
        var n = int.TryParse(Environment.GetEnvironmentVariable("SPAMDRAFTER_COOKBENCH_CARDS"), out var k) ? k : 2;
        // 1. Au repos pendant 3 s.
        var idleDone = new TaskCompletionSource();
        var sw = Stopwatch.StartNew();
        var idle = Record(top, () => sw.Elapsed.TotalSeconds >= 3, idleDone);
        await idleDone.Task;
        var idleSeconds = sw.Elapsed.TotalSeconds;
        // 2. Génération.
        // Essai : SPAMDRAFTER_COOKBENCH_THREADS=n limite les fils de calcul du pool (les autres cœurs restent à l'interface).
        if (int.TryParse(Environment.GetEnvironmentVariable("SPAMDRAFTER_COOKBENCH_THREADS"), out var th) && th > 0)
        {
            ThreadPool.GetMinThreads(out _, out var minIo);
            ThreadPool.SetMinThreads(Math.Min(th, Environment.ProcessorCount), minIo);
            ThreadPool.SetMaxThreads(th, 1000);
        }
        vm.ClearHistoryCommand.Execute(null);   // sinon une demande déjà calculée est reprise en mémoire, sans calcul
        foreach (var item in vm.Browser.Items.Skip(7).Take(n)) { vm.Browser.Selected = item; vm.AddCommand.Execute(null); vm.Browser.Selected = null; }
        var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        var gcPause0 = GC.GetTotalPauseDuration(); var gc0 = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)); var alloc0 = GC.GetTotalAllocatedBytes();
        var busyDone = new TaskCompletionSource();
        var gen = Stopwatch.StartNew();
        var busy = new List<double>();
        var running = true;
        var frames = Record(top, () => !running, busyDone);
        await vm.GenerateAsync();
        running = false;
        var genSeconds = gen.Elapsed.TotalSeconds;
        var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds;
        await busyDone.Task;
        var text = $"threads={Environment.GetEnvironmentVariable("SPAMDRAFTER_COOKBENCH_THREADS") ?? "tous"} cartes imposées={vm.Fixed.Count} coeurs={Environment.ProcessorCount} reduce={Motion.Reduce}\n" +
                   Summary("repos", idle, idleSeconds) + Summary("génération", frames, genSeconds) +
                   $"durée génération={genSeconds:F1}s cpu={cpu:F1}s ({100 * cpu / genSeconds / Environment.ProcessorCount:F0} % de la machine)\n" +
                   $"gc: pauses={(GC.GetTotalPauseDuration() - gcPause0).TotalMilliseconds:F0} ms, collections g0={GC.CollectionCount(0) - gc0.Item1} g1={GC.CollectionCount(1) - gc0.Item2} g2={GC.CollectionCount(2) - gc0.Item3}, alloué={(GC.GetTotalAllocatedBytes() - alloc0) / 1048576} Mo, serveur={System.Runtime.GCSettings.IsServerGC}\n" +
                   $"état={vm.Status}\n";
        File.WriteAllText(path, text);
        if (exit) Environment.Exit(0);
    }
}
