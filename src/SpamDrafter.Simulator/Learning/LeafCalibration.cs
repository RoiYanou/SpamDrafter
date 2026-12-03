using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>Calage de la note à la main : échelle et biais, erreur (log-perte) et nombre de positions.</summary>
public sealed record CalibrationResult(double Scale, double Bias, double LogLoss, double Accuracy, int Positions);

/// <summary>
/// Phase 18, lot D : traduit la note de position écrite à la main en chance de gagner, d'après de vraies parties
/// (journal de la politique) : 1 / (1 + e^−(biais + note / échelle)), au début du tour du joueur actif (le type de position où
/// s'arrêtent les suites imaginées). Réglage de l'IA, pas du jeu.
/// </summary>
public static class LeafCalibration
{
    public static CalibrationResult Fit(SimKnowledge kb, IReadOnlyList<PolicyGame> games, int threads = 0)
    {
        var perGame = new List<(double Score, double Won)>[games.Count];
        Parallel.For(0, games.Count, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Environment.ProcessorCount }, g =>
        {
            var list = new List<(double, double)>();
            var starting = true;
            PolicyJournal.Replay(kb, games[g], (duel, _, chosen) =>
            {
                if (starting)
                {
                    var me = duel.CurrentPlayer;
                    var won = games[g].Winner == me ? 1.0 : games[g].Winner == 1 - me ? 0.0 : 0.5;
                    list.Add((Evaluator.Score(duel, me, kb.PlayerWeights), won));
                }
                starting = chosen == PolicyJournal.EndTurn;
            });
            perGame[g] = list;
        });
        return Fit(perGame.SelectMany(x => x).ToList());
    }

    /// <summary>Régression logistique à une variable (méthode de Newton).</summary>
    public static CalibrationResult Fit(IReadOnlyList<(double Score, double Won)> data)
    {
        if (data.Count == 0) throw new ArgumentException("Aucune position.");
        var unit = Math.Max(1e-9, Math.Sqrt(data.Average(d => d.Score * d.Score)));   // notes ramenées à l'échelle 1
        double a = 0, b = 0;
        for (var iter = 0; iter < 100; iter++)
        {
            double ga = 0, gb = 0, haa = 1e-9, hab = 0, hbb = 1e-9;
            foreach (var (s, won) in data)
            {
                var x = s / unit;
                var p = 1 / (1 + Math.Exp(-(a + b * x)));
                var w = p * (1 - p);
                ga += p - won; gb += (p - won) * x;
                haa += w; hab += w * x; hbb += w * x * x;
            }
            var det = haa * hbb - hab * hab;
            var da = (hbb * ga - hab * gb) / det;
            var db = (haa * gb - hab * ga) / det;
            a -= da; b -= db;
            if (Math.Abs(da) + Math.Abs(db) < 1e-10) break;
        }
        double loss = 0, right = 0;
        foreach (var (s, won) in data)
        {
            var p = Math.Clamp(1 / (1 + Math.Exp(-(a + b * s / unit))), 1e-12, 1 - 1e-12);
            loss -= won * Math.Log(p) + (1 - won) * Math.Log(1 - p);
            if (won == 0.5) right += 0.5; else if (p > 0.5 == won > 0.5) right++;
        }
        return new CalibrationResult(unit / b, a, loss / data.Count, right / data.Count, data.Count);
    }
}
