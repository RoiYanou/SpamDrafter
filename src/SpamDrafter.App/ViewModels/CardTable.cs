using System.Collections.ObjectModel;
using System.Globalization;

namespace SpamDrafter.App.ViewModels;

/// <summary>Un diagramme circulaire : « 96 / 151 ».</summary>
public sealed record Donut(string Label, long Done, long Total, string Color)
{
    public string Text => $"{Done:N0} / {Total:N0}";
    public double Sweep => Total <= 0 ? 0 : Math.Clamp(360.0 * Done / Total, 0, 359.9);
    public string Percent => Total <= 0 ? "—" : $"{Math.Floor(100.0 * Done / Total):0} %";
}

public sealed record CardRow(string Name, long Games, long Wins)
{
    /// <summary>La carte et sa maîtrise (expérience donnée par le serveur).</summary>
    public string Id { get; init; } = "";
    public long Xp { get; init; }
    public int Level => SpamDrafter.Core.Account.Mastery.Level(Xp);
    public double LevelFraction => (Xp % SpamDrafter.Core.Account.Mastery.XpPerLevel) / (double)SpamDrafter.Core.Account.Mastery.XpPerLevel;
    public string LevelText => $"Niv. {Level} · {Xp % SpamDrafter.Core.Account.Mastery.XpPerLevel} XP";
    public double? Rate => Games > 0 ? (double)Wins / Games : null;
    public string RateText => Rate is { } r ? $"{Math.Round(r * 100):0} %" : "—";
    public string GamesText => Games.ToString("N0");
}

/// <summary>Le tableau des cartes : recherche par nom, tri par colonne, cinq lignes puis dix de plus à chaque fois.</summary>
public sealed class CardTable : ViewModelBase
{
    private const int First = 5, Step = 10;
    private IReadOnlyList<CardRow> _all = [];
    private int _shown = First;
    private string _sort = "games", _query = "";
    private bool _ascending;

    public ObservableCollection<CardRow> Rows { get; } = new();
    public bool HasMore { get; private set; }
    public bool NoResult => Rows.Count == 0;
    public string Query { get => _query; set { if (Set(ref _query, value)) { _shown = First; Apply(); } } }
    public string NameHeader => Header("Nom de la carte", "name");
    public string GamesHeader => Header("Parties", "games");
    public string RateHeader => Header("Taux de victoire", "rate");
    public string MasteryHeader => Header("Maîtrise", "mastery");
    private string Header(string text, string key) => _sort == key ? text + (_ascending ? " ▲" : " ▼") : text;

    private RelayCommand? _sortCommand, _moreCommand;
    public RelayCommand SortCommand => _sortCommand ??= new RelayCommand(p =>
    {
        if (p is not string key) return;
        _ascending = _sort == key ? !_ascending : key == "name";
        _sort = key; _shown = First; Apply();
    });
    public RelayCommand MoreCommand => _moreCommand ??= new RelayCommand(_ => { _shown += Step; Apply(); });

    public void Set(IReadOnlyList<CardRow> rows) { _all = rows; Apply(); }

    private void Apply()
    {
        var q = Query.Trim();
        var found = q.Length == 0 ? _all : _all.Where(r => CultureInfo.InvariantCulture.CompareInfo
            .IndexOf(r.Name, q, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToList();
        var sorted = _sort switch
        {
            "name" => _ascending ? found.OrderBy(r => r.Name, StringComparer.CurrentCulture) : found.OrderByDescending(r => r.Name, StringComparer.CurrentCulture),
            // Les cartes jamais jouées restent en bas, dans un sens comme dans l'autre.
            "rate" => _ascending ? found.OrderBy(r => r.Rate is null).ThenBy(r => r.Rate).ThenByDescending(r => r.Games)
                                 : found.OrderBy(r => r.Rate is null).ThenByDescending(r => r.Rate).ThenByDescending(r => r.Games),
            "mastery" => (_ascending ? found.OrderBy(r => r.Xp) : found.OrderByDescending(r => r.Xp)).ThenBy(r => r.Name, StringComparer.CurrentCulture),
            _ => (_ascending ? found.OrderBy(r => r.Games) : found.OrderByDescending(r => r.Games)).ThenBy(r => r.Name, StringComparer.CurrentCulture),
        };
        var list = sorted.ToList();
        Rows.Clear();
        foreach (var r in list.Take(_shown)) Rows.Add(r);
        HasMore = list.Count > Rows.Count;
        foreach (var n in new[] { nameof(HasMore), nameof(NoResult), nameof(NameHeader), nameof(GamesHeader), nameof(RateHeader), nameof(MasteryHeader) }) Raise(n);
    }
}
