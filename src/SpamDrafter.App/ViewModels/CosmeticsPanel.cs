using System.Collections.ObjectModel;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.ViewModels;

public sealed record CosmeticItem(Cosmetic Cosmetic, bool Owned, bool Selected)
{
    public string Name => Cosmetic.Name;
    public string How => (Owned ? "Obtention : " : "🔒 Pour le débloquer : ") + Cosmetic.Unlock;
    public string Description => Cosmetic.Description;
    /// <summary>La carte d'un titre de carte.</summary>
    public string CardName => Cosmetic.Description.Replace("Le titre des maîtres de ", "").TrimEnd('.');
    public string State => Selected ? "✓ Utilisé" : Owned ? "Choisir" : "Non possédé";
    public bool CanChoose => Owned && !Selected;
}

/// <summary>Une catégorie de cosmétiques (onglet).</summary>
public sealed class CosmeticTab(string category, string name) : ViewModelBase
{
    public string Category { get; } = category;
    public string Name { get; } = name;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    private bool _selected;
}

/// <summary>Les cosmétiques du joueur : ce qu'il possède, ce qu'il montre, et le choix dans « Gérer mon compte ».</summary>
public sealed class CosmeticsPanel(AccountClient client, Func<string?> token) : ViewModelBase
{
    private IReadOnlyList<string> _owned = Cosmetics.Granted;
    private Look _look = new();

    private const int PerPage = 18;
    public IReadOnlyList<CosmeticTab> Tabs { get; } =
    [
        new(Cosmetics.Title, "🏷️ Titres") { IsSelected = true }, new(Cosmetics.Frame, "⭕ Contours"),
        new(Cosmetics.Banner, "🚩 Bannières"), new(Cosmetics.Showcase, "📌 Vitrines"),
    ];
    private string _category = Cosmetics.Title;
    /// <summary>Les cosmétiques de la catégorie choisie (titres de cartes à part).</summary>
    public ObservableCollection<CosmeticItem> Items { get; } = new();
    /// <summary>La page affichée des titres de cartes obtenus.</summary>
    public ObservableCollection<CosmeticItem> CardTitles { get; } = new();
    public bool HasCardTitles => _category == Cosmetics.Title && _owned.Any(o => Cosmetics.All.Any(c => c.Code == o && Cosmetics.IsCardTitle(c)));
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) { _page = 0; ShowCardTitles(); } } }
    private string _search = "";
    private int _page, _pages = 1;
    public string PageText { get; private set; } = "";
    public bool HasPages => _pages > 1;

    private RelayCommand? _select, _previous, _next;
    public RelayCommand SelectCommand => _select ??= new RelayCommand(p => { if (p is CosmeticTab t) { _category = t.Category; Rebuild(); } });
    public RelayCommand PreviousCommand => _previous ??= new RelayCommand(_ => { _page = (_page + _pages - 1) % _pages; ShowCardTitles(); });
    public RelayCommand NextCommand => _next ??= new RelayCommand(_ => { _page = (_page + 1) % _pages; ShowCardTitles(); });

    private CosmeticItem Item(Cosmetic c) => new(c, _owned.Contains(c.Code), Cosmetics.Chosen(_look, c.Category) == c.Id);

    private void ShowCardTitles()
    {
        var found = Cosmetics.All.Where(c => Cosmetics.IsCardTitle(c) && _owned.Contains(c.Code)
                && (Search.Length == 0 || c.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || c.Description.Contains(Search, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();
        _pages = Math.Max(1, (found.Count + PerPage - 1) / PerPage);
        _page = Math.Clamp(_page, 0, _pages - 1);
        CardTitles.Clear();
        foreach (var c in found.Skip(_page * PerPage).Take(PerPage)) CardTitles.Add(Item(c));
        PageText = found.Count == 0 ? "Aucun titre ne correspond." : $"{found.Count} titre{(found.Count > 1 ? "s" : "")} · page {_page + 1} / {_pages}";
        Raise(nameof(PageText));
        Raise(nameof(HasPages));
    }
    /// <summary>Les cosmétiques possédés viennent d'être lus.</summary>
    public Action<IReadOnlyList<string>>? OwnedRead { get; set; }
    public string TitleText => Cosmetics.TitleName(_look);
    /// <summary>Au survol du titre : comment il s'obtient.</summary>
    public string? TitleHint => Cosmetics.Find(Cosmetics.Title, Cosmetics.Chosen(_look, Cosmetics.Title)) is { } c ? "Obtention : " + c.Unlock : null;
    public bool IsRainbowFrame => Cosmetics.Chosen(_look, Cosmetics.Frame) == "discord";
    public bool IsElementBanner => Cosmetics.Chosen(_look, Cosmetics.Banner) == "elementaire";
    private string _status = "";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private RelayCommand? _choose;
    public RelayCommand ChooseCommand => _choose ??= new RelayCommand(p => { if (p is CosmeticItem i) _ = ChooseAsync(i.Cosmetic); });

    public async Task LoadAsync()
    {
        if (token() is not { } t) return;
        var r = await client.MyCosmeticsAsync(t);
        if (r.Ok && r.Value is not null) { _owned = r.Value.Owned; _look = r.Value.Chosen; Status = ""; OwnedRead?.Invoke(_owned); }
        else Status = "Cosmétiques indisponibles pour le moment.";
        Rebuild();
    }

    private async Task ChooseAsync(Cosmetic c)
    {
        if (token() is not { } t) return;
        if (!(await client.SetCosmeticAsync(t, c.Category, c.Id)).Ok) { Status = "Le changement n'a pas pu être enregistré."; return; }
        await LoadAsync();
    }

    /// <summary>L'apparence choisie par un autre joueur (son profil se montre comme le sien).</summary>
    public void Show(Look? look) { _look = look ?? new(); Rebuild(); }

    public void Clear() { _owned = Cosmetics.Granted; _look = new(); Status = ""; Rebuild(); }

    private void Rebuild()
    {
        foreach (var t in Tabs) t.IsSelected = t.Category == _category;
        Items.Clear();
        foreach (var x in Cosmetics.All.Where(x => x.Category == _category && !Cosmetics.IsCardTitle(x))) Items.Add(Item(x));
        ShowCardTitles();
        Raise(nameof(HasCardTitles));
        Raise(nameof(TitleText));
        Raise(nameof(TitleHint));
        Raise(nameof(IsRainbowFrame));
        Raise(nameof(IsElementBanner));
    }
}
