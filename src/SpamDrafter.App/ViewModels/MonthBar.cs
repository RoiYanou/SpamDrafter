using System.Globalization;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.ViewModels;

/// <summary>Une colonne du graphique « Parties par mois ».</summary>
public sealed record MonthBar(string Label, int Total, double WinHeight, double OtherHeight, string Tip)
{
    private const double Tallest = 100;

    /// <summary>Du premier mois connu (douze au plus) à celui d'aujourd'hui, les mois sans partie compris.</summary>
    public static IEnumerable<MonthBar> Build(IReadOnlyList<MatchRecord> matches, DateTime today)
    {
        if (matches.Count == 0) return [];
        var french = CultureInfo.GetCultureInfo("fr-FR");
        var current = new DateTime(today.Year, today.Month, 1);
        var byMonth = matches.GroupBy(m => { var d = m.Date.ToLocalTime(); return new DateTime(d.Year, d.Month, 1); })
            .ToDictionary(g => g.Key, g => (Total: g.Count(), Wins: g.Count(m => m.Result == "victoire")));
        var first = byMonth.Keys.Min();
        if (first < current.AddMonths(-11)) first = current.AddMonths(-11);
        var months = new List<DateTime>();
        for (var m = first; m <= current; m = m.AddMonths(1)) months.Add(m);
        var max = Math.Max(1, months.Max(m => byMonth.GetValueOrDefault(m).Total));
        return months.Select(m =>
        {
            var (total, wins) = byMonth.GetValueOrDefault(m);
            var label = m.ToString("MMM", french) + (m.Month == 1 || m == first ? " " + m.ToString("yy", french) : "");
            var tip = $"{m.ToString("MMMM yyyy", french)} : {total} partie{(total > 1 ? "s" : "")}, {wins} victoire{(wins > 1 ? "s" : "")}";
            return new MonthBar(label, total, Tallest * wins / max, Tallest * (total - wins) / max, tip);
        }).ToList();
    }
}
