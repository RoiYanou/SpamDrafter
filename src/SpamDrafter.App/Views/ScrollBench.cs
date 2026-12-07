using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SpamDrafter.App.Views;

/// <summary>
/// Outil de mesure (développement) : si la variable d'environnement SPAMDRAFTER_BENCH contient un chemin, la première grille de cartes
/// affichée défile toute seule de haut en bas pendant ~10 s ; les durées entre deux images sont résumées dans ce fichier, puis l'application
/// se ferme. SPAMDRAFTER_BENCH_REDUCE=1 coupe les animations pour comparer.
/// </summary>
public static class ScrollBench
{
    private static bool _started;

    public static void TryStart(ScrollViewer sv, string label)
    {
        if (_started || Environment.GetEnvironmentVariable("SPAMDRAFTER_BENCH") is not { Length: > 0 } path) return;
        if (!sv.IsEffectivelyVisible || sv.Viewport.Height < 100 || sv.Extent.Height <= sv.Viewport.Height + 200) return;
        _started = true;
        if (Environment.GetEnvironmentVariable("SPAMDRAFTER_BENCH_REDUCE") == "1") Motion.Reduce = true;
        var top = TopLevel.GetTopLevel(sv)!;
        DispatcherTimer.RunOnce(() => Run(sv, top, path, label), TimeSpan.FromSeconds(double.TryParse(Environment.GetEnvironmentVariable("SPAMDRAFTER_BENCH_DELAY"), out var d) ? d : 3));
    }

    private static void Run(ScrollViewer sv, TopLevel top, string path, string label)
    {
        var dts = new List<double>();
        var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        TimeSpan? last = null;
        double dir = 1; const double speed = 1500;   // px/s : un défilement rapide de molette
        void Frame(TimeSpan t)
        {
            if (last is { } l)
            {
                var dt = (t - l).TotalSeconds;
                dts.Add(dt * 1000);
                var max = sv.Extent.Height - sv.Viewport.Height;
                var y = sv.Offset.Y + dir * speed * dt;
                if (y >= max) { y = max; dir = -1; } else if (y <= 0) { y = 0; dir = 1; }
                sv.Offset = new Avalonia.Vector(sv.Offset.X, y);
            }
            last = t;
            if (wall.Elapsed.TotalSeconds < 10) { top.RequestAnimationFrame(Frame); return; }
            var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds;
            dts.Sort();
            double P(double q) => dts[Math.Min(dts.Count - 1, (int)(q * dts.Count))];
            var text = $"{label} reduce={Motion.Reduce}\nimages={dts.Count} fps_moyen={dts.Count / wall.Elapsed.TotalSeconds:F1}\n" +
                       $"dt_ms médiane={P(0.5):F1} p95={P(0.95):F1} p99={P(0.99):F1} max={dts[^1]:F1}\n" +
                       $">33ms={dts.Count(d => d > 33.4)} >50ms={dts.Count(d => d > 50)} >100ms={dts.Count(d => d > 100)}\n" +
                       $"cpu={cpu:F1}s sur {wall.Elapsed.TotalSeconds:F1}s ({100 * cpu / wall.Elapsed.TotalSeconds:F0} %)\n" +
                       $"{LazyTile.Stats()}\n" +
                       $"fenêtre={top.ClientSize.Width:F0}x{top.ClientSize.Height:F0} extent={sv.Extent.Height:F0} viewport={sv.Viewport.Height:F0}\n";
            File.WriteAllText(path, text);
            Environment.Exit(0);
        }
        top.RequestAnimationFrame(Frame);
    }
}
