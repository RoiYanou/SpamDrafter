using System.Collections.ObjectModel;
using SpamDrafter.Core.Knowledge;
using SpamDrafter.Core.Settings;

namespace SpamDrafter.App.ViewModels;

public sealed record FilterOption(string? Id, string Label, Avalonia.Media.Imaging.Bitmap? Icon = null)
{
    public override string ToString() => Label;
}

/// <summary>Une case à cocher de filtre (un élément, une rareté) : on peut en cocher plusieurs et les combiner.</summary>
public sealed class ToggleOption : ViewModelBase
{
    private bool _checked;
    private readonly Action _changed;
    public ToggleOption(string id, string label, Avalonia.Media.Imaging.Bitmap? icon, Action changed)
    {
        Id = id; Label = label; Icon = icon; _changed = changed; IconGray = Icons.Gray(icon);
        ToggleCommand = new RelayCommand(_ => Toggle());
    }
    private IReadOnlyList<ToggleOption> _group = Array.Empty<ToggleOption>();
    internal void SetGroup(IReadOnlyList<ToggleOption> group) => _group = group;
    /// <summary>Icône en noir et blanc, montrée quand le logo est désactivé.</summary>
    public Avalonia.Media.Imaging.Bitmap? IconGray { get; }
    /// <summary>Logo allumé (en couleur) : tous le sont par défaut (aucun filtre) ; sinon seuls les logos cochés le sont.</summary>
    public bool IsActive => _group.Count == 0 || !_group.Any(c => c._checked) || _checked;
    public Avalonia.Media.Imaging.Bitmap? ShownIcon => IsActive || IconGray is null ? Icon : IconGray;
    public System.Windows.Input.ICommand ToggleCommand { get; }
    internal void RefreshActive() { Raise(nameof(IsActive)); Raise(nameof(ShownIcon)); }
    /// <summary>Clic sur le logo : depuis « tous allumés », le premier clic ne garde que ce logo ; ensuite il allume ou éteint ce logo. Tous éteints ou tous allumés = aucun filtre : tout se rallume.</summary>
    private void Toggle()
    {
        if (!_group.Any(c => c._checked)) { foreach (var c in _group) c._checked = ReferenceEquals(c, this); }
        else
        {
            _checked = !_checked;
            if (!_group.Any(c => c._checked) || _group.All(c => c._checked)) foreach (var c in _group) c._checked = false;
        }
        foreach (var c in _group) { c.Raise(nameof(IsChecked)); c.RefreshActive(); }
        _changed();
    }
    public string Id { get; }
    public string Label { get; }
    public Avalonia.Media.Imaging.Bitmap? Icon { get; }
    public bool IsChecked { get => _checked; set { if (Set(ref _checked, value)) _changed(); } }
    /// <summary>Change l'état sans prévenir la liste (elle se rafraîchit une seule fois après).</summary>
    internal void SetSilently(bool value) { _checked = value; Raise(nameof(IsChecked)); }
}

/// <summary>
/// Case à cocher d'un filtre du jeu (« Effets » ou « Passifs »). Plusieurs cases cochées se cumulent : la carte doit les remplir toutes
/// (comme dans le jeu). Une case dont aucune carte listable ne relève n'est pas affichée.
/// </summary>
public sealed class EffectOption : ViewModelBase
{
    private bool _checked, _visible = true;
    private readonly Action _changed;
    private readonly HashSet<string> _cards;
    private readonly EffectFilter _filter;
    public EffectOption(EffectFilter filter, string label, Avalonia.Media.Imaging.Bitmap? icon, Action changed)
    {
        _filter = filter; Label = label; Icon = icon; _changed = changed; _cards = filter.Cards.ToHashSet();
    }
    public string Id => _filter.Id;
    public string Label { get; }
    public Avalonia.Media.Imaging.Bitmap? Icon { get; }
    public bool IsChecked { get => _checked; set { if (Set(ref _checked, value)) _changed(); } }
    public bool IsVisible { get => _visible; internal set => Set(ref _visible, value); }
    internal void SetSilently(bool value) { _checked = value; Raise(nameof(IsChecked)); }
    /// <summary>La carte relève du filtre, d'office ou grâce à l'un des talents <paramref name="talents"/>.</summary>
    internal bool Fits(CardItem c, IReadOnlyList<string> talents) =>
        _cards.Contains(c.Card.Id) || _filter.Talents.TryGetValue(c.Card.Id, out var t) && t.Any(talents.Contains);
}

/// <summary>Liste de cartes filtrable (recherche, élément, rareté), partagée par la Bibliothèque et le Deck builder.</summary>
public sealed class CardBrowser : ViewModelBase
{
    private readonly IReadOnlyList<CardItem> _all;
    private string _search = "";
    private FilterOption _element;
    private FilterOption _rarity;
    private FilterOption _species;
    private FilterOption _region;
    private FilterOption _chronology;
    private FilterOption _sort;
    private CardItem? _selected;
    private readonly KnowledgeBase _kb;

    public CardBrowser(IReadOnlyList<CardItem> all, KnowledgeBase kb)
    {
        _all = all; _kb = kb;
        ElementOptions = new[] { new FilterOption(null, "Tous les éléments") }
            .Concat(kb.Elements.Select(e => new FilterOption(e.Id, kb.ElementName(e.Id), Icons.Load(kb, e.Icon, 32)))).ToList();
        RarityOptions = new[] { new FilterOption(null, "Toutes les raretés") }
            .Concat(kb.Rarities.Select(r => new FilterOption(r.Id, kb.RarityName(r.Id), Icons.Load(kb, r.Icon, 32)))).ToList();
        ElementChoices = kb.Elements.Select(e => new ToggleOption(e.Id, kb.ElementName(e.Id), Icons.Load(kb, e.Icon, 32), ChoiceChanged)).ToList();
        RarityChoices = kb.Rarities.Select(r => new ToggleOption(r.Id, kb.RarityName(r.Id), Icons.Load(kb, r.Icon, 32), ChoiceChanged)).ToList();
        foreach (var c in ElementChoices) c.SetGroup(ElementChoices);
        foreach (var c in RarityChoices) c.SetGroup(RarityChoices);
        List<EffectOption> Game(string group) => kb.EffectFilters.Where(f => f.Group == group)
            .Select(f => new EffectOption(f, kb.Text(f.NameKey), Icons.Load(kb, f.Icon, 32), ChoiceChanged)).ToList();
        EffectChoices = Game("effect");
        PassiveChoices = Game("passive");
        UpdateGameFilters();
        _element = ElementOptions[0];
        _rarity = RarityOptions[0];
        SpeciesOptions = LoreOptions("Toutes les espèces", all.Select(i => i.Lore?.Species));
        RegionOptions = LoreOptions("Toutes les régions", all.Select(i => i.Lore?.Region));
        ChronologyOptions = LoreOptions("Toutes les périodes", all.Select(i => i.Lore?.Chronology), ChronologicalOrder);
        _species = SpeciesOptions[0]; _region = RegionOptions[0]; _chronology = ChronologyOptions[0];
        SortOptions = new FilterOption[]
        {
            new("order", "Trier par"), new("name", "Nom (A → Z)"), new("hp", "PV (du plus haut)"),
            new("income", "Spamtons (du plus haut)"), new("element", "Élément"), new("rarity", "Rareté (de la plus haute)"),
        };
        _sort = SortOptions[0];
        Items = new ObservableCollection<CardItem>(all);
    }

    /// <summary>Cases à cocher : éléments et raretés (aucune cochée = toutes).</summary>
    public IReadOnlyList<ToggleOption> ElementChoices { get; }
    public IReadOnlyList<ToggleOption> RarityChoices { get; }
    private void ChoiceChanged() => Refresh();

    /// <summary>Filtres du jeu : « Effets » et « Passifs ».</summary>
    public IReadOnlyList<EffectOption> EffectChoices { get; }
    public IReadOnlyList<EffectOption> PassiveChoices { get; }
    public bool HasEffectChoices => EffectChoices.Any(o => o.IsVisible);
    public bool HasPassiveChoices => PassiveChoices.Any(o => o.IsVisible);
    public bool HasGameFilters => HasEffectChoices || HasPassiveChoices;
    private IEnumerable<EffectOption> GameChoices => EffectChoices.Concat(PassiveChoices);
    private IReadOnlyList<string> TalentsOf(CardItem c) => _collection?.AllowedTalents(c) ?? c.Card.Talents;
    private List<EffectOption> CheckedGameChoices() => GameChoices.Where(o => o.IsChecked && o.IsVisible).ToList();
    /// <summary>N'affiche que les filtres dont au moins une carte listable (possédée, en mode « possédées ») relève.</summary>
    private void UpdateGameFilters()
    {
        var pool = _all.Where(c => _collection?.Shows(c) ?? true).ToList();
        foreach (var o in GameChoices) o.IsVisible = pool.Any(c => o.Fits(c, TalentsOf(c)));
        Raise(nameof(HasEffectChoices)); Raise(nameof(HasPassiveChoices)); Raise(nameof(HasGameFilters));
    }
    private static List<string> Checked(IEnumerable<ToggleOption> choices) => choices.Where(c => c.IsChecked).Select(c => c.Id).ToList();
    private static void SetChecks(IEnumerable<ToggleOption> choices, IEnumerable<string> ids)
    {
        var set = ids.ToHashSet();
        foreach (var c in choices) c.SetSilently(set.Contains(c.Id));
        foreach (var c in choices) c.RefreshActive();
    }
    public IReadOnlyList<FilterOption> ElementOptions { get; }
    public IReadOnlyList<FilterOption> RarityOptions { get; }
    public IReadOnlyList<FilterOption> SpeciesOptions { get; }
    public IReadOnlyList<FilterOption> RegionOptions { get; }
    public IReadOnlyList<FilterOption> ChronologyOptions { get; }
    public IReadOnlyList<FilterOption> SortOptions { get; }

    /// <summary>« Filtrer par » : choisir une famille de lore (régions, espèces, périodes), puis une valeur de cette famille.</summary>
    public IReadOnlyList<FilterOption> LoreKindOptions { get; } = new FilterOption[]
    {
        new(null, "Filtrer par"), new("region", "Régions"), new("species", "Espèces"), new("chronology", "Périodes"),
    };
    private FilterOption _loreKind = null!;
    public FilterOption LoreKind
    {
        get => _loreKind ??= LoreKindOptions[0];
        set
        {
            if (value is null || ReferenceEquals(value, _loreKind)) return;
            _loreKind = value;
            _species = SpeciesOptions[0]; _region = RegionOptions[0]; _chronology = ChronologyOptions[0];
            Raise(nameof(LoreKind)); Raise(nameof(LoreValueOptions)); Raise(nameof(LoreValue)); Raise(nameof(HasLoreKind));
            Refresh();
        }
    }
    public bool HasLoreKind => LoreKind.Id is not null;
    /// <summary>Texte du menu « Filtrer par » : « Filtrer par », ou la famille et la valeur choisies (« Régions : Aelther »).</summary>
    public string LoreSummary => LoreKind.Id is null ? "Filtrer par"
        : LoreValue is { Id: not null } v ? $"{LoreKind.Label} : {v.Label}" : LoreKind.Label;
    public IReadOnlyList<FilterOption> LoreValueOptions => LoreKind.Id switch
    {
        "region" => RegionOptions, "species" => SpeciesOptions, "chronology" => ChronologyOptions, _ => Array.Empty<FilterOption>(),
    };
    public FilterOption? LoreValue
    {
        get => LoreKind.Id switch { "region" => _region, "species" => _species, "chronology" => _chronology, _ => null };
        set
        {
            if (value is null) return;
            switch (LoreKind.Id)
            {
                case "region": Region = value; break;
                case "species": Species = value; break;
                case "chronology": Chronology = value; break;
            }
            Raise(nameof(LoreValue));
        }
    }
    private void SyncLoreKind()
    {
        _loreKind = _region.Id is not null ? LoreKindOptions[1] : _species.Id is not null ? LoreKindOptions[2]
            : _chronology.Id is not null ? LoreKindOptions[3] : LoreKindOptions[0];
        Raise(nameof(LoreKind)); Raise(nameof(LoreValueOptions)); Raise(nameof(LoreValue)); Raise(nameof(HasLoreKind));
    }

    /// <summary>Les valeurs du lore, classées sans tenir compte des accents ; une option « toutes » en tête.</summary>
    private static IReadOnlyList<FilterOption> LoreOptions(string all, IEnumerable<string?> values, IReadOnlyList<string>? order = null) =>
        new[] { new FilterOption(null, all) }.Concat(values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct()
            .OrderBy(v => Rank(v, order)).ThenBy(v => SpamDrafter.Core.Text.TextSearch.Normalize(v), StringComparer.Ordinal)
            .Select(v => new FilterOption(v, v))).ToList();

    /// <summary>
    /// Ordre des périodes, de la plus ancienne à la plus récente (indiqué par l'utilisateur, 16/11/2026 ; l'ordre n'est pas dans
    /// les données du jeu). Les noms sont comparés sans accents ni majuscules ; une période inconnue (nouvelle version du jeu)
    /// vient après les autres, par ordre alphabétique.
    /// </summary>
    internal static readonly IReadOnlyList<string> ChronologicalOrder =
        new[] { "aube primordiale", "age des divinites", "grand cataclysme", "malediction des rois", "ere prospere" };

    private static int Rank(string value, IReadOnlyList<string>? order)
    {
        if (order is null) return 0;
        var key = SpamDrafter.Core.Text.TextSearch.Normalize(value);
        for (var i = 0; i < order.Count; i++)
            if (key == order[i] || key.EndsWith(" " + order[i], StringComparison.Ordinal)) return i;
        return order.Count;
    }
    public ObservableCollection<CardItem> Items { get; }

    private CollectionViewModel? _collection;
    /// <summary>Collection du joueur (phase 15) : en mode « possédées », seules ses cartes sont listées.</summary>
    public CollectionViewModel? Collection
    {
        get => _collection;
        set { _collection = value; if (value is not null) value.Changed += Refresh; Refresh(); }
    }
    private int PoolCount => _collection is null ? _all.Count : _all.Count(c => _collection.Shows(c));

    public string Search { get => _search; set { if (Set(ref _search, value)) Refresh(); } }
    /// <summary>Un seul élément (ou « tous ») : raccourci pour le code et les réglages ; l'écran utilise les cases à cocher.</summary>
    public FilterOption Element
    {
        get => _element;
        set { if (value is null) return; _element = value; SetChecks(ElementChoices, value.Id is null ? Array.Empty<string>() : new[] { value.Id }); Raise(); Refresh(); }
    }
    public FilterOption Rarity
    {
        get => _rarity;
        set { if (value is null) return; _rarity = value; SetChecks(RarityChoices, value.Id is null ? Array.Empty<string>() : new[] { value.Id }); Raise(); Refresh(); }
    }
    public FilterOption Species { get => _species; set { if (value is not null && Set(ref _species, value)) Refresh(); } }
    public FilterOption Region { get => _region; set { if (value is not null && Set(ref _region, value)) Refresh(); } }
    public FilterOption Chronology { get => _chronology; set { if (value is not null && Set(ref _chronology, value)) Refresh(); } }
    public FilterOption Sort { get => _sort; set { if (value is not null && Set(ref _sort, value)) Refresh(); } }
    /// <summary>Réduit tout le menu de tri et de filtres pour laisser plus de place aux cartes.</summary>
    private bool _filtersCollapsed = true;   // réduit de base
    public bool FiltersCollapsed { get => _filtersCollapsed; set { if (Set(ref _filtersCollapsed, value)) { Raise(nameof(FiltersVisible)); Raise(nameof(FiltersToggleText)); } } }
    public bool FiltersVisible => !_filtersCollapsed;
    /// <summary>Au moins un filtre (recherche, élément, rareté, lore) est actif.</summary>
    public bool AnyFilterActive => _search.Trim().Length > 0 || Checked(ElementChoices).Count > 0 || Checked(RarityChoices).Count > 0 || CheckedGameChoices().Count > 0 || HasLoreFilter;
    public string FiltersToggleText => _filtersCollapsed ? "Filtres ▾" : "Filtres ▴";
    public CardItem? Selected { get => _selected; set => Set(ref _selected, value); }
    /// <summary>Retrouve les filtres élément et rareté retenus (un identifiant disparu est ignoré).</summary>
    public void ApplyFilters(BrowserSettings? saved)
    {
        if (saved is null) return;
        SetChecks(ElementChoices, (saved.Element ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(id => ElementChoices.Any(c => c.Id == id)));
        SetChecks(RarityChoices, (saved.Rarity ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(id => RarityChoices.Any(c => c.Id == id)));
        var effects = (saved.Effects ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        foreach (var o in GameChoices) o.SetSilently(effects.Contains(o.Id));
        Species = SpeciesOptions.FirstOrDefault(o => o.Id == saved.Species) ?? SpeciesOptions[0];
        Region = RegionOptions.FirstOrDefault(o => o.Id == saved.Region) ?? RegionOptions[0];
        Chronology = ChronologyOptions.FirstOrDefault(o => o.Id == saved.Chronology) ?? ChronologyOptions[0];
        Sort = SortOptions.FirstOrDefault(o => o.Id == saved.Sort) ?? SortOptions[0];
        SyncLoreKind();
        Refresh();
        FiltersCollapsed = saved.FiltersCollapsed ?? true;
    }

    public BrowserSettings CaptureFilters() => new()
    {
        Effects = GameChoices.Where(o => o.IsChecked).Select(o => o.Id).ToList() is { Count: > 0 } fx ? string.Join(",", fx) : null,
        Element = Checked(ElementChoices) is { Count: > 0 } els ? string.Join(",", els) : null,
        Rarity = Checked(RarityChoices) is { Count: > 0 } ras ? string.Join(",", ras) : null, Species = _species.Id, Region = _region.Id, Chronology = _chronology.Id, Sort = _sort.Id, FiltersCollapsed = _filtersCollapsed,
    };

    /// <summary>Remet tous les filtres à zéro (la recherche, l'élément, la rareté, le lore) ; le tri est gardé.</summary>
    public void ClearFilters()
    {
        _search = ""; _element = ElementOptions[0]; _rarity = RarityOptions[0];
        SetChecks(ElementChoices, Array.Empty<string>()); SetChecks(RarityChoices, Array.Empty<string>());
        _species = SpeciesOptions[0]; _region = RegionOptions[0]; _chronology = ChronologyOptions[0];
        foreach (var o in GameChoices) o.SetSilently(false);
        foreach (var n in new[] { nameof(Search), nameof(Element), nameof(Rarity), nameof(Species), nameof(Region), nameof(Chronology) }) Raise(n);
        SyncLoreKind();
        Refresh();
    }

    /// <summary>Au moins un filtre de lore est actif (le panneau des filtres avancés l'indique).</summary>
    public bool HasLoreFilter => _species.Id is not null || _region.Id is not null || _chronology.Id is not null;
    public string AdvancedHeader => HasLoreFilter ? "Tri et filtres supplémentaires · filtre actif" : "Tri et filtres supplémentaires";

    public string CountText => $"{Items.Count} / {PoolCount} cartes";

    /// <summary>Restriction supplémentaire sur les cartes listées (éditeur de challenge) ; null = aucune.</summary>
    public Func<CardItem, bool>? ExtraFilter { get; set; }
    public void RefreshFilter() => Refresh();

    private void Refresh()
    {
        UpdateGameFilters();
        var els = Checked(ElementChoices); var ras = Checked(RarityChoices); var game = CheckedGameChoices();
        var shown = _all.Where(c => (_collection?.Shows(c) ?? true) && (ExtraFilter?.Invoke(c) ?? true) && (els.Count == 0 || els.Contains(c.Card.Element)) && (ras.Count == 0 || ras.Contains(c.Card.Rarity))
                                    && game.All(o => o.Fits(c, TalentsOf(c)))
                                    && c.Matches(_search, null, null, _species?.Id, _region?.Id, _chronology?.Id));
        SyncItems(Sorted(shown).ToList());
        Raise(nameof(CountText)); Raise(nameof(HasLoreFilter)); Raise(nameof(AdvancedHeader)); Raise(nameof(LoreSummary)); Raise(nameof(AnyFilterActive)); Raise(nameof(FiltersToggleText));
    }

    /// <summary>
    /// Met la liste affichée à jour en ne touchant qu'à ce qui change : les cartes qui disparaissent sont retirées, celles qui apparaissent insérées,
    /// les autres gardent leur contrôle déjà construit (au lieu de tout vider puis de tout recréer carte par carte : c'était le petit freeze du filtre).
    /// </summary>
    private void SyncItems(List<CardItem> target)
    {
        var keep = target.ToHashSet();
        for (var i = Items.Count - 1; i >= 0; i--)
            if (!keep.Contains(Items[i])) Items.RemoveAt(i);
        for (var i = 0; i < target.Count; i++)
        {
            if (i < Items.Count && ReferenceEquals(Items[i], target[i])) continue;
            var at = -1;
            for (var j = i + 1; j < Items.Count; j++) if (ReferenceEquals(Items[j], target[i])) { at = j; break; }
            if (at >= 0) Items.Move(at, i); else Items.Insert(i, target[i]);
        }
    }

    /// <summary>Tri choisi. À valeur égale, l'ordre du jeu : le résultat ne dépend jamais du hasard.</summary>
    private IEnumerable<CardItem> Sorted(IEnumerable<CardItem> cards)
    {
        int ElementIndex(CardItem c) => _kb.Elements.Select((e, i) => (e, i)).FirstOrDefault(x => x.e.Id == c.Card.Element).i;
        int RarityIndex(CardItem c) => _kb.Rarities.Select((r, i) => (r, i)).FirstOrDefault(x => x.r.Id == c.Card.Rarity).i;
        return _sort.Id switch
        {
            "name" => cards.OrderBy(c => SpamDrafter.Core.Text.TextSearch.Normalize(c.Name), StringComparer.Ordinal).ThenBy(c => c.Card.Order),
            "hp" => cards.OrderByDescending(c => c.Card.Hp).ThenBy(c => c.Card.Order),
            "income" => cards.OrderByDescending(c => c.Card.GoldIncome).ThenBy(c => c.Card.Order),
            "element" => cards.OrderBy(ElementIndex).ThenBy(c => c.Card.Order),
            "rarity" => cards.OrderByDescending(RarityIndex).ThenBy(c => c.Card.Order),
            _ => cards.OrderBy(c => c.Card.Order),
        };
    }
}
