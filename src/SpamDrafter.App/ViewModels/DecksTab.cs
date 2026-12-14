using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SpamDrafter.Core.Decks;
using SpamDrafter.Core.Knowledge;
using SpamDrafter.Core.Settings;
using SpamDrafter.Core.Text;
using SpamDrafter.Core.Versions;

namespace SpamDrafter.App.ViewModels;

/// <summary>Note sur 100 déjà mesurée d'un deck (jamais calculée ici : elle vient de la mémoire de l'onglet Tester).</summary>
public sealed record NoteInfo(int Points, string Label);

/// <summary>Un deck tel que l'affiche l'onglet « Decks » : le deck, ses cartes, sa version de création, sa note, ses tags et collections.</summary>
public sealed class DeckRow : ViewModelBase
{
    private readonly Action<DeckRow> _selectionChanged;
    private bool _selected;

    public DeckRow(Deck deck, Action<DeckRow> selectionChanged) { Deck = deck; _selectionChanged = selectionChanged; }

    public Deck Deck { get; }
    public Guid Id => Deck.Id;
    public string Name => Deck.Name;
    public bool Favorite => Deck.Favorite;
    public bool IsGenerated => Deck.IsGenerated;
    public bool IsChallenge => Deck.IsChallenge;
    public string ChallengeTip => Deck.ChallengeTip;
    public IReadOnlyList<DeckChip> Chips { get; init; } = Array.Empty<DeckChip>();
    public IReadOnlyList<Bitmap> Elements { get; init; } = Array.Empty<Bitmap>();
    public string SearchText { get; init; } = "";

    // Version de SPAM de création et différences avec la version actuelle.
    public string Version { get; init; } = "";
    public string VersionText { get; init; } = "";
    public bool IsCurrentVersion { get; init; }
    public bool VersionImpacted { get; init; }
    public bool VersionBroken { get; init; }
    public bool VersionUnknown { get; init; }
    /// <summary>D'une ancienne version, encore valide et hors corbeille : le joueur peut le marquer vérifié depuis l'aperçu.</summary>
    public bool CanMarkChecked { get; init; }
    public IReadOnlyList<string> VersionLines { get; init; } = Array.Empty<string>();
    /// <summary>Les différences avec la version actuelle, prêtes à afficher : vert = buff, rouge = nerf, gris = mixte.</summary>
    public IReadOnlyList<VersionLine> VersionItems { get; init; } = Array.Empty<VersionLine>();
    public bool HasVersionItems => VersionItems.Count > 0;
    /// <summary>Emoji devant la version : ⚠️ touché par une mise à jour, 🔄 version différente sans conséquence, vide si version actuelle.</summary>
    public string VersionIcon { get; init; } = "";
    public bool HasVersionIcon => VersionIcon.Length > 0;
    private double _dragOpacity = 1;
    /// <summary>Pendant un glisser, les decks emportés sont en transparence.</summary>
    public double DragOpacity { get => _dragOpacity; set => Set(ref _dragOpacity, value); }
    public string VersionSummary { get; init; } = "";
    public string VersionTip => VersionLines.Count == 0 ? VersionSummary : VersionSummary + "\n• " + string.Join("\n• ", VersionLines.Take(8)) + (VersionLines.Count > 8 ? $"\n… et {VersionLines.Count - 8} autre(s)" : "");
    /// <summary>« ≠ » : la version de création n'est pas la version actuelle.</summary>
    public bool DiffersFromCurrent => !IsCurrentVersion;
    /// <summary>Couleur de la pastille de version : vert = version actuelle, ocre = autre version sans conséquence, orange = touché, rouge = n'est plus valide, gris = inconnu.</summary>
    public IBrush VersionBrush { get; init; } = Brushes.Gray;
    /// <summary>Texte de la pastille : « SPAM 1.30 », « ≠ SPAM 1.29 » ou « ⚠ SPAM 1.29 ».</summary>
    public string VersionLabel { get; init; } = "";

    // Note.
    public string NoteText { get; set; } = "—";
    public bool HasNote { get; set; }
    public string NoteLabel { get; set; } = "";
    public IBrush NoteBrush { get; set; } = Brushes.Gray;
    public int NotePoints { get; set; } = -1;

    // Décor, tags, collections, notes.
    public string Emoji { get; init; } = "";
    public IBrush ColorBrush { get; init; } = Brushes.Transparent;
    public IReadOnlyList<TagChip> Tags { get; init; } = Array.Empty<TagChip>();
    public bool HasTags => Tags.Count > 0;
    public IReadOnlyList<string> CollectionNames { get; init; } = Array.Empty<string>();
    public string CollectionsLabel => CollectionNames.Count == 0 ? "" : string.Join(" · ", CollectionNames);
    public bool HasCollections => CollectionNames.Count > 0;
    public string Modified => Deck.ModifiedUtc is { } m ? m.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("fr-FR")) : "";
    public IReadOnlyList<string> NearNames { get; init; } = Array.Empty<string>();
    public string NearText => NearNames.Count == 0 ? "" : "Proche de : " + string.Join(", ", NearNames);
    public bool HasNear => NearNames.Count > 0;
    /// <summary>Les decks proches avec leurs illustrations ; les cartes en commun sont mises en avant.</summary>
    public IReadOnlyList<NearDeck> NearDecks { get; init; } = Array.Empty<NearDeck>();
    /// <summary>Éléments utilisés par les cartes du deck (identifiants).</summary>
    public IReadOnlyCollection<string> ElementIds { get; init; } = Array.Empty<string>();
    public bool HasElements => Elements.Count > 0;
    /// <summary>« Éléments utilisés » (au singulier s'il n'y en a qu'un).</summary>
    public string ElementsLabel => Elements.Count == 1 ? "Élément utilisé :" : "Éléments utilisés :";
    /// <summary>Le deck joue sur la précision / sur les critiques (voir <see cref="DeckTraits"/>).</summary>
    public bool IsPrecision { get; init; }
    public bool IsCrit { get; init; }
    public IReadOnlyList<TraitChip> Traits { get; init; } = Array.Empty<TraitChip>();
    /// <summary>« ≈ 2 decks proches » (colonne d'infos de la liste).</summary>
    public string NearBadge => NearNames.Count == 0 ? "" : $"{NearNames.Count} {(NearNames.Count == 1 ? "deck proche" : "decks proches")}";
    /// <summary>Ma note personnelle sur une ligne.</summary>
    public string NoteLine => PersonalNote.Length == 0 ? "" : "📝 " + PersonalNote.Replace("\r", "").Replace("\n", " ");
    public string PersonalNote { get; init; } = "";
    public bool HasPersonalNote => PersonalNote.Length > 0;
    public bool InTrash { get; init; }
    public string DeletedText { get; init; } = "";

    public bool IsSelected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) _selectionChanged(this); }
    }

    internal void SetSelectedSilently(bool value) { if (_selected == value) return; _selected = value; Raise(nameof(IsSelected)); }
}

/// <summary>Une différence de version : titre (la carte), détail, couleur selon le sens du changement et repère.</summary>
public sealed record VersionLine(string Title, string Detail, IBrush Brush, string Marker, string ToneName)
{
    private int Colon => Detail.IndexOf(" : ", StringComparison.Ordinal);
    private int Arrow => Detail.IndexOf(" → ", StringComparison.Ordinal);
    /// <summary>Vrai pour une capacité ou un talent modifié : « avant » et « après » sont affichés sur deux lignes.</summary>
    public bool IsSplit => Colon > 0 && Arrow > Colon && (Detail.Contains("modifiée", StringComparison.Ordinal) || Detail.Contains("modifié", StringComparison.Ordinal));
    public string Head => IsSplit ? Detail[..Colon] : Detail;
    public string Before => IsSplit ? Detail[(Colon + 3)..Arrow] : "";
    public string After => IsSplit ? Detail[(Arrow + 3)..] : "";
    public bool HasHead => Head.Length > 0;
}

/// <summary>Une carte d'un deck proche : en pleine couleur si elle est aussi dans le deck aperçu, estompée sinon.</summary>
public sealed record NearChip(DeckChip Chip, bool Shared)
{
    public double Fade => Shared ? 1 : 0.38;
    public Avalonia.Thickness Edge => Shared ? new Avalonia.Thickness(2) : new Avalonia.Thickness(0);
}

public sealed record NearDeck(string Name, IReadOnlyList<NearChip> Chips, int SharedCount)
{
    public string Info => SharedCount == 1 ? "1 carte en commun" : $"{SharedCount} cartes en commun";
}

/// <summary>Une mention sur un deck (précision, critiques) : icône, mot, info-bulle.</summary>
public sealed record TraitChip(Bitmap? Icon, string Label, string Tip);

/// <summary>Ce qu'un deck joue : précision (une carte rate des coups ET le deck en apporte), critiques (une carte en profite ET le deck apporte de la chance de critique).</summary>
public sealed record DeckTraits(bool Precision, bool Crit);

/// <summary>Un élément du filtre « éléments utilisés ».</summary>
public sealed class ElementChoice : ViewModelBase
{
    private bool _on;
    public ElementChoice(string id, string name, Bitmap? icon) { Id = id; Name = name; Icon = icon; }
    public string Id { get; }
    public string Name { get; }
    public Bitmap? Icon { get; }
    public bool IsOn { get => _on; set => Set(ref _on, value); }
}

public sealed record TagChip(string Name, IBrush Brush)
{
    public string Label => "# " + Name;
}

/// <summary>Une ligne de la colonne de gauche : collection automatique ou collection du joueur.</summary>
public sealed class SideEntry : ViewModelBase
{
    private int _count;
    private bool _isSelected;
    private bool _isExpanded;
    private bool _isDropHover;

    public SideEntry(string key, string title) { Key = key; Title = title; }

    public string Key { get; }
    public string Title { get; set; }
    public string Icon { get; set; } = "";
    public IBrush Accent { get; set; } = Brushes.Transparent;
    public int Depth { get; set; }
    public bool IsGroup { get; set; }
    public bool IsHeader { get; set; }
    public bool IsPinned { get; set; }
    public bool IsSmart { get; set; }
    public bool IsWarning { get; set; }
    /// <summary>Icône dessinée (toque de chef, comme dans le Deck builder) au lieu d'un emoji.</summary>
    public bool IsChefIcon { get; set; }
    public bool IsEmojiIcon => !IsChefIcon;
    /// <summary>Collection du joueur (rangement à la main) : on peut y déposer des decks.</summary>
    public Guid? CollectionId { get; set; }
    public bool AcceptsDrop { get; set; }
    public Func<DeckRow, bool>? Matches { get; set; }
    public List<SideEntry> Children { get; } = new();

    public int Count { get => _count; set { if (Set(ref _count, value)) Raise(nameof(CountText)); } }
    public string CountText => IsHeader ? "" : Count.ToString(CultureInfo.InvariantCulture);
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public bool IsExpanded { get => _isExpanded; set { if (Set(ref _isExpanded, value)) Raise(nameof(Arrow)); } }
    public bool IsDropHover { get => _isDropHover; set => Set(ref _isDropHover, value); }
    private bool _dropBefore, _dropAfter, _isMoving;
    /// <summary>Pendant le déplacement d'une collection : trait jaune au-dessus ou au-dessous de cette ligne.</summary>
    public bool DropBefore { get => _dropBefore; set => Set(ref _dropBefore, value); }
    public bool DropAfter { get => _dropAfter; set => Set(ref _dropAfter, value); }
    /// <summary>La collection qu'on est en train de déplacer (estompée).</summary>
    public bool IsMoving { get => _isMoving; set { if (Set(ref _isMoving, value)) Raise(nameof(RowOpacity)); } }
    public double RowOpacity => _isMoving ? 0.4 : 1;
    /// <summary>Flèche à droite : vers le bas pour déplier, vers le haut pour replier.</summary>
    public string Arrow => !IsGroup ? "" : _isExpanded ? "▴" : "▾";
    public bool IsChild => Depth > 0;
    public bool ShowIcon => !IsChefIcon && !IsChild;
    public bool ShowChef => IsChefIcon && !IsChild;
    public double TitleSize => IsChild ? 12 : 13;
    public Avalonia.Thickness RowMargin => new(Depth * 20, 2, 0, 2);
    public string Indent => new string(' ', Depth * 3);
    public double IndentWidth => Depth * 16;
}

/// <summary>Un tag dans la gestion des tags.</summary>
public sealed class TagRow : ViewModelBase
{
    private bool _filtered;
    private string _editName;
    public TagRow(string name, int count, IBrush brush, string? color) { Name = name; Count = count; Brush = brush; Color = color; _editName = name; }
    public string Name { get; }
    public int Count { get; }
    public IBrush Brush { get; }
    public string? Color { get; }
    public string CountText => Count == 1 ? "1 deck" : $"{Count} decks";
    /// <summary>Texte du champ de renommage (valider avec Entrée).</summary>
    public string EditName { get => _editName; set => Set(ref _editName, value); }
    /// <summary>Vrai quand le tag sert de filtre dans la liste.</summary>
    public bool IsFiltered { get => _filtered; set => Set(ref _filtered, value); }
}

public sealed record CollectionChoice(Guid Id, string Name);

/// <summary>
/// Onglet « Decks » de la Bibliothèque : gestion des decks créés. Collections (un deck peut être dans plusieurs, sans copie), collections
/// automatiques, tags, multi-sélection, glisser-déposer, annuler / rétablir, corbeille et quatre modes d'affichage.
/// </summary>
public sealed class DecksTabViewModel : ViewModelBase
{
    public const string ModeList = "list", ModeLarge = "large", ModeCompact = "compact", ModeTable = "table";
    private static readonly string[] DefaultTagColors = { "#E05A4F", "#F2A33A", "#4CC38A", "#4F9BE0", "#A66BE0", "#E06BB0" };

    private readonly DeckLibrary _lib;
    private readonly KnowledgeBase _kb;
    private readonly Dictionary<string, CardItem> _items;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Func<Deck, NoteInfo?>? _noteLookup;
    private readonly Dictionary<string, DeckImpact> _impactCache = new();
    private readonly List<(string Label, Snap Before, Snap After)> _undo = new();
    private readonly List<(string Label, Snap Before, Snap After)> _redo = new();

    private List<DeckRow> _all = new();
    private Dictionary<Guid, List<Deck>> _near = new();
    private SideEntry? _current;
    private string _search = "";
    private DeckListOption _sort, _origin, _versionFilter;
    private bool _unfiledOnly, _precisionOnly, _critOnly;

    /// <summary>Critères d'une collection intelligente que seule l'application sait évaluer (recherche, éléments, précision, critiques).</summary>
    private bool _inExtra;
    private bool InManualCollection(Deck d) => _lib.Organizer.Data.Collections.Any(c => !c.IsSmart && c.Contains(d));

    private bool ExtraMatch(SmartRule rule, Deck d)
    {
        if (_inExtra) return true;   // MakeRow lit les collections : évite de tourner en rond
        if (rule.Unfiled && InManualCollection(d)) return false;
        _inExtra = true;
        DeckRow row;
        try { row = _all.FirstOrDefault(r => r.Id == d.Id) ?? MakeCountRow(d); } finally { _inExtra = false; }
        if (rule.Precision && !row.IsPrecision) return false;
        if (rule.Crit && !row.IsCrit) return false;
        if (rule.Elements.Count > 0 && !rule.Elements.All(row.ElementIds.Contains)) return false;
        if (rule.Search.Length > 0 && !TextSearch.Query(rule.Search).Matches(row.SearchText, (f, op, v) => RowField(row, f, op, v))) return false;
        return true;
    }
    private readonly HashSet<string> _elementFilter = new();
    private bool _favOnly, _impactedOnly, _tagAll = true, _tagPanel, _restoring;
    private readonly HashSet<string> _tagFilter = new();
    private DeckRow? _preview;
    private string _status = "";
    private string _confirmText = "";
    private Action? _confirmAction;
    private string _newTag = "", _newCollection = "";
    private string _previewName = "", _previewNote = "", _collectionName = "";

    public DecksTabViewModel(DeckLibrary library, KnowledgeBase kb, IReadOnlyList<CardItem> items, AppSettings settings, Action saveSettings,
        Func<Deck, NoteInfo?>? noteLookup = null)
    {
        _lib = library; _kb = kb; _items = items.ToDictionary(i => i.Card.Id); _settings = settings; _saveSettings = saveSettings; _noteLookup = noteLookup;
        SortOptions = new DeckListOption[]
        {
            new("name", "Nom (A → Z)"), new("recent", "Modifiés récemment"), new("favorites", "Favoris d'abord"),
            new("note", "Note (la meilleure d'abord)"), new("version", "Version de création (la plus ancienne d'abord)"),
        };
        OriginOptions = new DeckListOption[]
        {
            new("all", "Toutes les origines"), new("manual", "Faits à la main"), new("generated", "Du chef"), new("challenge", "Restreints par un challenge"),
        };
        var s = settings.DecksTab;
        _sort = SortOptions.FirstOrDefault(o => o.Id == s.Sort) ?? SortOptions[0];
        _origin = OriginOptions[0];
        _versionFilter = VersionOptions[0];
        _viewMode = s.ViewMode is ModeList or ModeLarge or ModeCompact or ModeTable ? s.ViewMode : ModeList;
        _tagAll = s.TagModeAll;

        library.Changed += (_, _) => { if (!_restoring) Rebuild(); };
        library.OrganizerChanged += (_, _) => { if (!_restoring) Rebuild(); };
        InitCommands();
        SmartRule.Extra = ExtraMatch;
        _currentKey = s.Entry;
        Rebuild();
    }

    private string _viewMode;
    private string _currentKey;

    /// <summary>
    /// Éléments dont le niveau sert aux cartes d'un deck (jamais l'élément du cadre ; un élément seulement produit et utilisé par aucune
    /// carte n'est pas compté). Branché une fois le simulateur chargé ; sans lui, aucun élément n'est affiché.
    /// </summary>
    public Func<Deck, IReadOnlyCollection<string>>? ElementsOf
    {
        get => _elementsOf;
        set { _elementsOf = value; if (_all.Count > 0) Rebuild(); }
    }
    private Func<Deck, IReadOnlyCollection<string>>? _elementsOf;
    /// <summary>Précision et critiques d'un deck, branchés avec les éléments.</summary>
    public Func<Deck, DeckTraits>? TraitsOf { get; set; }
    public Bitmap? PrecisionIcon => Icons.Load(_kb, "images/icons/stats/accuracy.webp", 32);
    public Bitmap? CritIcon => Icons.Load(_kb, "images/icons/stats/critical.webp", 32);

    // ---------------------------------------------------------------- Listes exposées

    /// <summary>Decks affichés (après collection ouverte, recherche, tri et filtres).</summary>
    public ObservableCollection<DeckRow> Rows { get; } = new();
    /// <summary>Colonne de gauche : ce qui est affiché (les groupes repliés cachent leurs enfants).</summary>
    public ObservableCollection<SideEntry> Sidebar { get; } = new();
    public ObservableCollection<TagRow> TagRows { get; } = new();
    public ObservableCollection<CollectionChoice> CollectionChoices { get; } = new();
    public ObservableCollection<DeckListOption> VersionOptions { get; } = new() { new DeckListOption("", "Toutes les versions") };
    public IReadOnlyList<DeckListOption> SortOptions { get; }
    public IReadOnlyList<DeckListOption> OriginOptions { get; }
    public IReadOnlyList<string> Emojis => DeckDecor.Emojis;
    public IReadOnlyList<string> Colors => DeckDecor.Colors;

    public event Action? SettingsChanged;
    /// <summary>Le joueur veut ouvrir ce deck dans le Deck builder.</summary>
    public event Action<Deck>? OpenRequested;
    /// <summary>Le joueur veut mesurer la note de ce deck (l'onglet Tester s'en charge).</summary>
    public event Action<Deck>? RateRequested;
    /// <summary>Texte à mettre dans le presse-papiers.</summary>
    public event Action<string>? CopyRequested;
    /// <summary>Decks (et collection) à écrire dans un fichier à partager : la vue demande l'emplacement puis appelle <see cref="ExportTo"/>.</summary>
    public event Action<IReadOnlyList<Deck>, DeckCollection?>? ExportRequested;
    /// <summary>La vue doit mettre le nom du deck aperçu au premier plan (F2).</summary>
    public event Action? RenameRequested;

    // ---------------------------------------------------------------- Mode d'affichage et taille

    public string ViewMode
    {
        get => _viewMode;
        set
        {
            if (!Set(ref _viewMode, value)) return;
            _settings.DecksTab.ViewMode = value; Persist();
            foreach (var n in new[] { nameof(IsList), nameof(IsLarge), nameof(IsCompact), nameof(IsTable), nameof(ViewModeName), nameof(IsRows), nameof(IsTiles), nameof(ListSource), nameof(TableSource), nameof(LargeSource), nameof(CompactSource), nameof(ScaleValue), nameof(ChipWidth), nameof(ChipHeight), nameof(TileWidth), nameof(ScaleText), nameof(IsScaleDefault) }) Raise(n);
            ResetScaleCommand?.RaiseCanExecuteChanged();
        }
    }
    private static readonly IReadOnlyList<DeckRow> NoRows = Array.Empty<DeckRow>();
    // Une seule liste est construite à la fois : les autres sont vides tant que leur mode n'est pas choisi (pas de vignettes inutiles).
    public IReadOnlyList<DeckRow> ListSource => IsList ? Rows : NoRows;
    public IReadOnlyList<DeckRow> TableSource => IsTable ? Rows : NoRows;
    public IReadOnlyList<DeckRow> LargeSource => IsLarge ? Rows : NoRows;
    public IReadOnlyList<DeckRow> CompactSource => IsCompact ? Rows : NoRows;
    public string ViewModeName => _viewMode switch { ModeLarge => "Grandes vignettes", ModeCompact => "Grille compacte", ModeTable => "Tableau", _ => "Liste détaillée" };
    public bool IsList => _viewMode == ModeList;
    public bool IsLarge => _viewMode == ModeLarge;
    public bool IsCompact => _viewMode == ModeCompact;
    public bool IsTable => _viewMode == ModeTable;
    /// <summary>Liste ou tableau : une ligne par deck (liste virtualisée) ; sinon vignettes.</summary>
    public bool IsRows => IsList || IsTable;
    public bool IsTiles => IsLarge || IsCompact;
    public void SetMode(string mode) => ViewMode = mode;

    private string ScaleKey => "decks." + _viewMode;
    /// <summary>Taille des cartes, propre à chaque mode d'affichage ; gardée entre les sessions.</summary>
    public double ScaleValue
    {
        get => _settings.TileScales.TryGetValue(ScaleKey, out var v) ? v : 1.0;
        set
        {
            value = Math.Round(Math.Clamp(value, 0.6, 1.8), 2);
            if (Math.Abs(value - ScaleValue) < 0.001) return;
            if (Math.Abs(value - 1.0) < 0.001) _settings.TileScales.Remove(ScaleKey); else _settings.TileScales[ScaleKey] = value;
            Persist();
            foreach (var n in new[] { nameof(ScaleValue), nameof(ChipWidth), nameof(ChipHeight), nameof(TileWidth), nameof(ScaleText), nameof(IsScaleDefault) }) Raise(n);
            ResetScaleCommand?.RaiseCanExecuteChanged();
        }
    }
    public bool IsScaleDefault => Math.Abs(ScaleValue - 1.0) < 0.001;
    public string ScaleText => $"{(int)Math.Round(ScaleValue * 100)} %";

    private double BaseChipWidth => _viewMode switch { ModeLarge => 104, ModeCompact => 50, ModeTable => 30, _ => 56 };
    private double _available;
    /// <summary>Largeur disponible pour les vignettes (donnée par la vue) : les vignettes la remplissent sans trou à droite.</summary>
    public double AvailableWidth
    {
        get => _available;
        set { if (Math.Abs(_available - value) < 1) return; _available = value; foreach (var n in new[] { nameof(TileWidth), nameof(ChipWidth), nameof(ChipHeight) }) Raise(n); }
    }
    // Vignettes : marge à droite de chaque vignette, remplissage interne (2 côtés + cadre) et espace entre cartes.
    private double TileMargin => _viewMode == ModeLarge ? 10 : 8;
    private double TilePad => (_viewMode == ModeLarge ? 20 : 16) + 2;
    private double TileGap => _viewMode == ModeLarge ? 8 : 6;
    private bool Tiled => _viewMode is ModeLarge or ModeCompact;
    private double TargetTile => (_viewMode == ModeLarge ? 4 * 104 + 3 * 8 + 24 : 4 * 50 + 3 * 6 + 20) * ScaleValue;
    /// <summary>Largeur d'une vignette : le curseur règle la taille voulue, puis les vignettes s'élargissent pour remplir la ligne.</summary>
    public double TileWidth
    {
        get
        {
            if (_available < 80) return Math.Round(TargetTile, 1);
            var cols = Math.Max(1, (int)Math.Round((_available + TileMargin) / (TargetTile + TileMargin), MidpointRounding.AwayFromZero));
            return Math.Max(120, Math.Floor(_available / cols) - TileMargin);
        }
    }
    public double ChipWidth => Tiled && _available >= 80 ? Math.Round((TileWidth - TilePad - 3 * TileGap) / 4, 1) : Math.Round(BaseChipWidth * ScaleValue, 1);
    public double ChipHeight => Math.Round(ChipWidth * 1.42, 1);
    public RelayCommand ResetScaleCommand { get; private set; } = null!;

    private void Persist() { _saveSettings(); SettingsChanged?.Invoke(); }

    // ---------------------------------------------------------------- Recherche, tri, filtres

    public string Search { get => _search; set { if (Set(ref _search, value)) ApplyFilters(); } }
    public DeckListOption Sort { get => _sort; set { if (value is not null && Set(ref _sort, value)) { _settings.DecksTab.Sort = value.Id; Persist(); ApplyFilters(); } } }
    public DeckListOption OriginFilter { get => _origin; set { if (value is not null && Set(ref _origin, value)) ApplyFilters(); } }
    public DeckListOption VersionFilter { get => _versionFilter; set { if (value is not null && Set(ref _versionFilter, value)) ApplyFilters(); } }
    public bool FavoritesOnly { get => _favOnly; set { if (Set(ref _favOnly, value)) ApplyFilters(); } }
    /// <summary>Filtre « Sans collection » : decks qui ne sont dans aucune collection.</summary>
    public bool PrecisionOnly { get => _precisionOnly; set { if (Set(ref _precisionOnly, value)) { Raise(nameof(FilterCount)); ApplyFilters(); } } }
    public bool CritOnly { get => _critOnly; set { if (Set(ref _critOnly, value)) { Raise(nameof(FilterCount)); ApplyFilters(); } } }
    public bool UnfiledOnly { get => _unfiledOnly; set { if (Set(ref _unfiledOnly, value)) ApplyFilters(); } }
    /// <summary>Filtre « éléments utilisés » : le deck doit utiliser tous les éléments cochés.</summary>
    public ObservableCollection<ElementChoice> ElementChoices { get; } = new();
    public RelayCommand ToggleElementFilterCommand { get; private set; } = null!;
    public bool ImpactedOnly { get => _impactedOnly; set { if (Set(ref _impactedOnly, value)) ApplyFilters(); } }
    /// <summary>Tags : le deck doit avoir TOUS les tags cochés (vrai) ou AU MOINS UN (faux).</summary>
    public bool TagModeAll { get => _tagAll; set { if (Set(ref _tagAll, value)) { _settings.DecksTab.TagModeAll = value; Persist(); Raise(nameof(TagModeText)); ApplyFilters(); } } }
    public string TagModeText => _tagAll ? "tous ces tags" : "au moins un de ces tags";
    public IReadOnlyCollection<string> ActiveTagFilters => _tagFilter;

    public bool FiltersActive => FilterCount > 0;
    public int FilterCount => (_search.Trim().Length > 0 ? 1 : 0) + (_favOnly ? 1 : 0) + (_unfiledOnly ? 1 : 0) + (_precisionOnly ? 1 : 0) + (_critOnly ? 1 : 0) + (_elementFilter.Count > 0 ? 1 : 0) + (_impactedOnly ? 1 : 0) + (_origin.Id != "all" ? 1 : 0)
                              + (_versionFilter.Id.Length > 0 ? 1 : 0) + (_tagFilter.Count > 0 ? 1 : 0);
    public string FiltersHeader => FilterCount == 0 ? "Tri et filtres" : FilterCount == 1 ? "Tri et filtres  ● 1 filtre actif" : $"Tri et filtres  ● {FilterCount} filtres actifs";

    public bool HasImpacted => _all.Any(r => r.VersionImpacted);

    private void InitCommands()
    {
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());
        ToggleElementFilterCommand = new RelayCommand(p => { if (p is ElementChoice c) { c.IsOn = !c.IsOn; if (c.IsOn) _elementFilter.Add(c.Id); else _elementFilter.Remove(c.Id); Raise(nameof(FilterCount)); ApplyFilters(); } });
        ResetScaleCommand = new RelayCommand(_ => ScaleValue = 1.0, _ => !IsScaleDefault);
        SelectAllCommand = new RelayCommand(_ => SelectAll());
        InvertSelectionCommand = new RelayCommand(_ => InvertSelection());
        ClearSelectionCommand = new RelayCommand(_ => ClearSelection());
        UndoCommand = new RelayCommand(_ => Undo(), _ => _undo.Count > 0);
        RedoCommand = new RelayCommand(_ => Redo(), _ => _redo.Count > 0);
        NewCollectionCommand = new RelayCommand(_ => NewCollection());
        NewSmartCollectionCommand = new RelayCommand(_ => NewSmartCollection(), _ => CanSaveFilterAsCollection);
        DeleteCollectionCommand = new RelayCommand(_ => DeleteCurrentCollection(), _ => CurrentCollection is not null);
        TogglePinCommand = new RelayCommand(_ => TogglePin(), _ => CurrentCollection is not null);
        MoveCollectionUpCommand = new RelayCommand(_ => MoveCollection(-1), _ => CurrentCollection is not null);
        MoveCollectionDownCommand = new RelayCommand(_ => MoveCollection(1), _ => CurrentCollection is not null);
        SetEmojiCommand = new RelayCommand(p => SetCollectionStyle(p as string, null, true), _ => CurrentCollection is not null);
        SetColorCommand = new RelayCommand(p => SetCollectionStyle(null, p as string, false), _ => CurrentCollection is not null);
        AddToCollectionCommand = new RelayCommand(p => { if (p is CollectionChoice c) AddSelectionToCollection(c.Id); }, _ => HasSelection);
        RemoveFromCollectionCommand = new RelayCommand(_ => RemoveSelectionFromCurrent(), _ => HasSelection && CanRemoveFromCurrent);
        AddTagCommand = new RelayCommand(p => { if (p is string t) AddTagToSelection(t); }, _ => HasSelection);
        AddNewTagCommand = new RelayCommand(_ => { AddTagToSelection(_newTag); NewTag = ""; }, _ => HasSelection && DeckTags.Clean(_newTag).Length > 0);
        RemoveTagCommand = new RelayCommand(p => { if (p is string t) RemoveTagFromSelection(t); }, _ => HasSelection);
        ToggleFavoriteCommand = new RelayCommand(_ => ToggleFavoriteOfSelection(), _ => HasSelection);
        DeleteCommand = new RelayCommand(_ => DeleteSelection(), _ => HasSelection && !IsTrash);
        RestoreCommand = new RelayCommand(_ => RestoreSelection(), _ => HasSelection && IsTrash);
        PurgeCommand = new RelayCommand(_ => AskPurge(Selected.ToList()), _ => HasSelection && IsTrash);
        EmptyTrashCommand = new RelayCommand(_ => AskPurge(_all.ToList()), _ => IsTrash && _all.Count > 0);
        MarkCheckedCommand = new RelayCommand(_ => MarkChecked(), _ => !IsTrash && Selected.Any(r => !r.IsCurrentVersion && !r.VersionBroken));
        CheckPreviewCommand = new RelayCommand(_ => { if (_preview is { CanMarkChecked: true } r) MarkChecked(_lib.Decks.Where(d => d.Id == r.Id).ToList()); });
        OpenCommand = new RelayCommand(p => { if (p is DeckRow r) OpenRequested?.Invoke(r.Deck); else if (_preview is not null) OpenRequested?.Invoke(_preview.Deck); });
        RateCommand = new RelayCommand(p => { if ((p as DeckRow ?? _preview) is { } r) RateRequested?.Invoke(r.Deck); });
        CopyTextCommand = new RelayCommand(_ => CopyText(), _ => HasSelection);
        ExportCommand = new RelayCommand(_ => ExportRequested?.Invoke(Selected.Select(r => r.Deck).ToList(), null), _ => HasSelection);
        ExportAllCommand = new RelayCommand(_ => ExportRequested?.Invoke(_lib.Decks.ToList(), null), _ => _lib.Decks.Count > 0);
        ExportCollectionCommand = new RelayCommand(p =>
        {
            if (p is CollectionChoice c && _lib.Organizer.Find(c.Id) is { } col) ExportRequested?.Invoke(_lib.Decks.Where(col.Contains).ToList(), col);
        });
        PreviewCommand = new RelayCommand(p => { if (p is DeckRow r) Preview = r; });
        ClosePreviewCommand = new RelayCommand(_ => Preview = null);
        CommitNameCommand = new RelayCommand(_ => CommitName());
        ToggleTagPanelCommand = new RelayCommand(_ => TagPanelOpen = !TagPanelOpen);
        CreateTagCommand = new RelayCommand(_ => CreateTag(), _ => DeckTags.Clean(_newTag).Length > 0);
        RenameTagCommand = new RelayCommand(p => { if (p is TagRow t) RenameTag(t); });
        DeleteTagCommand = new RelayCommand(p => { if (p is TagRow t) AskDeleteTag(t); });
        CycleTagColorCommand = new RelayCommand(p => { if (p is TagRow t) CycleTagColor(t); });
        ToggleTagFilterCommand = new RelayCommand(p => { if (p is TagRow t) ToggleTagFilter(t.Name); });
        ConfirmYesCommand = new RelayCommand(_ => { var a = _confirmAction; EndConfirm(); a?.Invoke(); });
        ConfirmNoCommand = new RelayCommand(_ => EndConfirm());
        ToggleExpandCommand = new RelayCommand(p => { if (p is SideEntry e && e.IsGroup) { e.IsExpanded = !e.IsExpanded; RefreshSidebar(); } });
        SelectEntryCommand = new RelayCommand(p => { if (p is SideEntry e) OpenEntry(e); });
        SetModeCommand = new RelayCommand(p => { if (p is string m) SetMode(m); });
    }

    public RelayCommand ClearFiltersCommand { get; private set; } = null!;
    public RelayCommand SelectAllCommand { get; private set; } = null!;
    public RelayCommand InvertSelectionCommand { get; private set; } = null!;
    public RelayCommand ClearSelectionCommand { get; private set; } = null!;
    public RelayCommand UndoCommand { get; private set; } = null!;
    public RelayCommand RedoCommand { get; private set; } = null!;
    public RelayCommand NewCollectionCommand { get; private set; } = null!;
    public RelayCommand NewSmartCollectionCommand { get; private set; } = null!;
    public RelayCommand DeleteCollectionCommand { get; private set; } = null!;
    public RelayCommand TogglePinCommand { get; private set; } = null!;
    public RelayCommand MoveCollectionUpCommand { get; private set; } = null!;
    public RelayCommand MoveCollectionDownCommand { get; private set; } = null!;
    public RelayCommand SetEmojiCommand { get; private set; } = null!;
    public RelayCommand SetColorCommand { get; private set; } = null!;
    public RelayCommand AddToCollectionCommand { get; private set; } = null!;
    public RelayCommand RemoveFromCollectionCommand { get; private set; } = null!;
    public RelayCommand AddTagCommand { get; private set; } = null!;
    public RelayCommand AddNewTagCommand { get; private set; } = null!;
    public RelayCommand RemoveTagCommand { get; private set; } = null!;
    public RelayCommand ToggleFavoriteCommand { get; private set; } = null!;
    public RelayCommand DeleteCommand { get; private set; } = null!;
    public RelayCommand RestoreCommand { get; private set; } = null!;
    public RelayCommand PurgeCommand { get; private set; } = null!;
    public RelayCommand EmptyTrashCommand { get; private set; } = null!;
    public RelayCommand MarkCheckedCommand { get; private set; } = null!;
    /// <summary>Marque vérifié le deck montré dans l'aperçu, coché ou non.</summary>
    public RelayCommand CheckPreviewCommand { get; private set; } = null!;
    public RelayCommand OpenCommand { get; private set; } = null!;
    public RelayCommand RateCommand { get; private set; } = null!;
    public RelayCommand CopyTextCommand { get; private set; } = null!;
    public RelayCommand ExportCommand { get; private set; } = null!;
    public RelayCommand ExportAllCommand { get; private set; } = null!;
    public RelayCommand ExportCollectionCommand { get; private set; } = null!;
    /// <summary>Collections proposées à l'export : celle qui est ouverte d'abord, puis les autres.</summary>
    public ObservableCollection<CollectionChoice> ExportChoices { get; } = new();
    public bool HasExportChoices => ExportChoices.Count > 0;
    public RelayCommand PreviewCommand { get; private set; } = null!;
    public RelayCommand ClosePreviewCommand { get; private set; } = null!;
    public RelayCommand CommitNameCommand { get; private set; } = null!;
    public RelayCommand ToggleTagPanelCommand { get; private set; } = null!;
    public RelayCommand CreateTagCommand { get; private set; } = null!;
    public RelayCommand RenameTagCommand { get; private set; } = null!;
    public RelayCommand DeleteTagCommand { get; private set; } = null!;
    public RelayCommand CycleTagColorCommand { get; private set; } = null!;
    public RelayCommand ToggleTagFilterCommand { get; private set; } = null!;
    public RelayCommand ConfirmYesCommand { get; private set; } = null!;
    public RelayCommand ConfirmNoCommand { get; private set; } = null!;
    public RelayCommand ToggleExpandCommand { get; private set; } = null!;
    public RelayCommand SelectEntryCommand { get; private set; } = null!;
    public RelayCommand SetModeCommand { get; private set; } = null!;

    // ---------------------------------------------------------------- État affiché

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string ConfirmText { get => _confirmText; private set { if (Set(ref _confirmText, value)) Raise(nameof(HasConfirm)); } }
    public bool HasConfirm => _confirmText.Length > 0;
    public string NewTag { get => _newTag; set { if (Set(ref _newTag, value)) { AddNewTagCommand.RaiseCanExecuteChanged(); CreateTagCommand.RaiseCanExecuteChanged(); } } }
    public string NewCollectionName { get => _newCollection; set => Set(ref _newCollection, value); }
    public bool TagPanelOpen { get => _tagPanel; set => Set(ref _tagPanel, value); }

    public string CountText => IsTrash
        ? (_all.Count == 0 ? "La corbeille est vide" : $"{Rows.Count} deck(s) à la corbeille (supprimés pour de bon au bout de 30 jours)")
        : Rows.Count == _all.Count ? $"{_all.Count} deck(s)" : $"{Rows.Count} / {_all.Count} deck(s)";
    public bool IsEmptyList => Rows.Count == 0;
    public string EmptyText => IsTrash ? "La corbeille est vide."
        : _lib.Decks.Count == 0 ? "Tu n'as pas encore de deck. Crée-en dans le Deck builder ou le Générateur."
        : "Aucun deck ne correspond. Essaie d'enlever un filtre.";

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string UndoTip => _undo.Count > 0 ? "Annuler : " + _undo[^1].Label + " (Ctrl+Z)" : "Rien à annuler";
    public string RedoTip => _redo.Count > 0 ? "Rétablir : " + _redo[^1].Label + " (Ctrl+Y)" : "Rien à rétablir";

    // ---------------------------------------------------------------- Sélection

    public IReadOnlyList<DeckRow> Selected => _all.Where(r => r.IsSelected).ToList();
    public int SelectedCount => _all.Count(r => r.IsSelected);
    public bool HasSelection => _all.Any(r => r.IsSelected);
    public string SelectionText => SelectedCount <= 1 ? $"{SelectedCount} deck sélectionné" : $"{SelectedCount} decks sélectionnés";
    public bool AllShownSelected => Rows.Count > 0 && Rows.All(r => r.IsSelected);

    private bool _suspendSel;
    private void OnRowSelection(DeckRow row)
    {
        if (_suspendSel) return;
        RaiseSelection();
    }

    private void RaiseSelection()
    {
        foreach (var n in new[] { nameof(SelectedCount), nameof(HasSelection), nameof(SelectionText), nameof(AllShownSelected) }) Raise(n);
        foreach (var c in new[] { AddToCollectionCommand, RemoveFromCollectionCommand, AddTagCommand, AddNewTagCommand, RemoveTagCommand, ToggleFavoriteCommand, DeleteCommand,
                     RestoreCommand, PurgeCommand, MarkCheckedCommand, CopyTextCommand, ExportCommand }) c.RaiseCanExecuteChanged();
    }

    public void SelectAll() { _suspendSel = true; foreach (var r in Rows) r.SetSelectedSilently(true); _suspendSel = false; RaiseSelection(); }
    public void ClearSelection() { _suspendSel = true; foreach (var r in _all) r.SetSelectedSilently(false); _suspendSel = false; RaiseSelection(); }
    public void InvertSelection() { _suspendSel = true; foreach (var r in Rows) r.SetSelectedSilently(!r.IsSelected); _suspendSel = false; RaiseSelection(); }

    /// <summary>Coche ou décoche tous les decks affichés (case « tout » de l'en-tête).</summary>
    public void SetAllShown(bool value) { if (value) SelectAll(); else ClearSelection(); }

    /// <summary>Sélection par Maj + clic : tous les decks affichés entre l'ancre et ce deck.</summary>
    public void SelectRange(DeckRow from, DeckRow to)
    {
        var a = Rows.IndexOf(from); var b = Rows.IndexOf(to);
        if (a < 0 || b < 0) return;
        _suspendSel = true;
        for (var i = Math.Min(a, b); i <= Math.Max(a, b); i++) Rows[i].SetSelectedSilently(true);
        _suspendSel = false; RaiseSelection();
    }

    /// <summary>Les decks sur lesquels agit un glisser : la sélection si le deck tenu en fait partie, sinon ce deck seul.</summary>
    /// <summary>Pendant un glisser, les decks emportés deviennent transparents ; à la fin ils redeviennent pleins.</summary>
    public void SetDragging(IReadOnlyCollection<Guid> ids, bool on)
    {
        foreach (var r in _all) r.DragOpacity = on && ids.Contains(r.Id) ? 0.35 : 1;
    }

    public void ClearDragging() { foreach (var r in _all) r.DragOpacity = 1; }

    public IReadOnlyList<Guid> DragIds(DeckRow held) => (held.IsSelected ? Selected.Select(r => r.Id) : new[] { held.Id }).ToList();

    /// <summary>Clic gauche sur un deck : le coche ou le décoche.</summary>
    public void ToggleSelect(DeckRow row) => row.IsSelected = !row.IsSelected;

    // ---------------------------------------------------------------- Aperçu rapide

    public DeckRow? Preview
    {
        get => _preview;
        set
        {
            if (!Set(ref _preview, value)) return;
            _previewName = value?.Name ?? ""; _previewNote = value?.PersonalNote ?? "";
            foreach (var n in new[] { nameof(HasPreview), nameof(PreviewName), nameof(PreviewNote) }) Raise(n);
        }
    }
    public bool HasPreview => _preview is not null;
    public string PreviewName { get => _previewName; set => Set(ref _previewName, value); }
    public string PreviewNote
    {
        get => _previewNote;
        set
        {
            if (!Set(ref _previewNote, value) || _preview is null) return;
            _lib.Organizer.SetNote(_preview.Id, value);
            _lib.Organizer.Save();   // pas d'événement : la zone de texte ne doit pas être reconstruite pendant la frappe
        }
    }
    public void RequestRename() { if (_preview is null && Selected.Count == 1) Preview = Selected[0]; RenameRequested?.Invoke(); }

    private void CommitName()
    {
        if (_preview is null) return;
        var name = _previewName.Trim();
        if (name.Length == 0 || name == _preview.Name) { PreviewName = _preview.Name; return; }
        if (_lib.NameTaken(name, _preview.Id)) { Status = $"Un autre deck s'appelle déjà « {name} »."; PreviewName = _preview.Name; return; }
        var id = _preview.Id;
        // Le nom fait partie de l'état d'un deck : l'annulation ne le suit pas, on garde l'action simple (renommer à nouveau).
        var deck = _lib.Decks.First(d => d.Id == id);
        deck.Name = name;
        _lib.SaveQuiet(new[] { deck });
        Status = $"Deck renommé en « {name} ».";
        Preview = _all.FirstOrDefault(r => r.Id == id);
    }

    // ---------------------------------------------------------------- Collection ouverte

    public SideEntry? CurrentEntry => _current;
    public bool IsTrash => _current?.Key == "trash";
    public bool IsUserCollection => CurrentCollection is not null;
    /// <summary>Collection du joueur ouverte (normale ou intelligente) ; null pour une collection automatique.</summary>
    public DeckCollection? CurrentCollection => _current?.CollectionId is { } id ? _lib.Organizer.Find(id) : null;
    public string CurrentTitle => _current?.Title ?? "Tous les decks";
    public bool CanSaveFilterAsCollection => FilterCount > 0 && (_tagFilter.Count > 0 || _origin.Id != "all" || _versionFilter.Id.Length > 0 || _favOnly
                                                                                         || _search.Trim().Length > 0 || _unfiledOnly || _precisionOnly || _critOnly || _elementFilter.Count > 0);
    public string CollectionName
    {
        get => _collectionName;
        set
        {
            // Le renommage est validé à la fin de la saisie (RenameCurrentCollection), pas à chaque lettre.
            Set(ref _collectionName, value);
        }
    }

    public void RenameCurrentCollection()
    {
        if (CurrentCollection is not { } c || _collectionName.Trim().Length == 0 || _collectionName.Trim() == c.Name) { CollectionName = CurrentCollection?.Name ?? ""; return; }
        var name = _collectionName.Trim();
        Do($"Renommer la collection en « {name} »", () => _lib.Organizer.Rename(c.Id, name));
        CollectionName = CurrentCollection?.Name ?? "";
    }

    public void OpenEntry(SideEntry e)
    {
        if (e.IsHeader) return;
        var wasTrash = IsTrash;
        _current = e; _currentKey = e.Key;
        _settings.DecksTab.Entry = e.Key; Persist();
        foreach (var s in AllEntries()) s.IsSelected = ReferenceEquals(s, e);
        _collectionName = CurrentCollection?.Name ?? "";
        RebuildExportChoices();
        if (wasTrash != IsTrash) Rebuild(); else RebuildRows();
        foreach (var n in new[] { nameof(CurrentEntry), nameof(IsTrash), nameof(IsUserCollection), nameof(CurrentCollection), nameof(CurrentTitle), nameof(CollectionName), nameof(CanSaveFilterAsCollection), nameof(IsSmartCollection), nameof(CurrentPinned), nameof(CurrentEmoji), nameof(CanRemoveFromCurrent) })
            Raise(n);
        foreach (var c in new[] { RemoveFromCollectionCommand, DeleteCollectionCommand, TogglePinCommand, MoveCollectionUpCommand, MoveCollectionDownCommand, SetEmojiCommand, SetColorCommand,
                     DeleteCommand, RestoreCommand, PurgeCommand, EmptyTrashCommand }) c.RaiseCanExecuteChanged();
    }

    public bool IsSmartCollection => CurrentCollection?.IsSmart == true;
    public bool CurrentPinned => CurrentCollection?.Pinned == true;
    public string CurrentEmoji => CurrentCollection?.Emoji ?? "";

    private IEnumerable<SideEntry> AllEntries()
    {
        foreach (var e in _entries) { yield return e; foreach (var c in e.Children) yield return c; }
    }

    private List<SideEntry> _entries = new();

    // ---------------------------------------------------------------- Construction des lignes

    private static string SlotsKey(Deck d) => d.Id + "|" + d.GameVersion + "|" + string.Join(",", d.Slots.Select(s => s.CardId + ":" + s.TalentId));

    private DeckImpact ImpactOf(Deck d)
    {
        if (d.GameVersion == _kb.Manifest.GameVersion || string.IsNullOrEmpty(d.GameVersion)) return DeckImpact.None;
        var key = SlotsKey(d);
        if (!_impactCache.TryGetValue(key, out var imp)) _impactCache[key] = imp = ChangeText.ImpactOf(d, _kb);
        return imp;
    }

    private IBrush TagBrush(string tag)
    {
        var c = _lib.Organizer.TagColor(tag);
        return c is not null && Color.TryParse(c, out var col) ? new SolidColorBrush(col) : new SolidColorBrush(Color.Parse("#7A5CC8"));
    }

    private static VersionLine MakeVersionLine(string line, ChangeTone tone)
    {
        var cut = line.IndexOf(" — ", StringComparison.Ordinal);
        var (title, detail) = cut > 0 ? (line[..cut], line[(cut + 3)..]) : (line, "");
        return tone switch
        {
            ChangeTone.Buff => new VersionLine(title, detail, new SolidColorBrush(Color.Parse("#5FD68F")), "▲", "buff"),
            ChangeTone.Nerf => new VersionLine(title, detail, new SolidColorBrush(Color.Parse("#FF7A7A")), "▼", "nerf"),
            _ => new VersionLine(title, detail, new SolidColorBrush(Color.Parse("#B8B3C9")), "◆", "mixte"),
        };
    }

    private DeckRow MakeRow(Deck d, bool trashed)
    {
        var current = _kb.Manifest.GameVersion;
        var created = string.IsNullOrEmpty(d.GameVersion) ? current : d.GameVersion;
        var same = created == current;
        var impact = trashed ? DeckImpact.None : ImpactOf(d);
        var unknown = !same && _kb.ChangesFrom(created) is null;
        var summary = same ? $"Créé avec SPAM {created} (version actuelle)"
            : unknown ? $"Créé avec SPAM {created} · version actuelle {current} : différences non disponibles"
            : impact.Broken ? $"⚠ Créé avec SPAM {created} : n'est plus valide dans SPAM {current}"
            : impact.IsImpacted ? $"⚠ Créé avec SPAM {created} : {impact.Lines.Count} différence(s) touchent ce deck dans SPAM {current}"
            : $"Créé avec SPAM {created} : aucune différence avec SPAM {current} ne touche ce deck";
        var cards = d.Slots.Select(s => _items.GetValueOrDefault(s.CardId)).Where(i => i is not null).Select(i => i!).ToList();
        IReadOnlyCollection<string> used = Array.Empty<string>();
        try { if (_elementsOf is not null) used = _elementsOf(d); } catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException) { }
        var elements = _kb.Elements.Where(e => used.Contains(e.Id)).Select(e => Icons.Element(_kb, e.Id, 24)).Where(b => b is not null).Select(b => b!).ToList();
        var traits = new DeckTraits(false, false);
        try { if (TraitsOf is not null) traits = TraitsOf(d); } catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException) { }
        var traitChips = new List<TraitChip>();
        if (traits.Precision) traitChips.Add(new TraitChip(PrecisionIcon, "Précision", "Joue sur la précision : au moins une carte rate des coups et le deck apporte de la précision"));
        if (traits.Crit) traitChips.Add(new TraitChip(CritIcon, "Critiques", "Joue sur les critiques : au moins une carte en profite et le deck apporte de la chance de critique"));
        var note = _noteLookup?.Invoke(d);
        var org = _lib.Organizer;
        var colls = org.CollectionsOf(d).Select(c => (c.Emoji is { Length: > 0 } e ? e + " " : "") + c.Name).ToList();
        var style = DeckDecor.StyleOf(d.Id);
        var personal = org.NoteOf(d.Id);
        var searchText = TextSearch.Normalize(d.Name + " " + string.Join(" ", d.Tags) + " " + string.Join(" ", colls) + " " + personal + " " + string.Join(" ",
            d.Slots.Select(s => (_items.TryGetValue(s.CardId, out var it) ? it.Name : s.CardId) + " " + (s.TalentId is null ? "" : _kb.TalentName(s.TalentId)))));
        var row = new DeckRow(d, OnRowSelection)
        {
            CanMarkChecked = !trashed && !same && !impact.Broken,
            Chips = DeckChipsConverter.Build(d.Slots),
            Elements = elements,
            ElementIds = used.ToList(), IsPrecision = traits.Precision, IsCrit = traits.Crit, Traits = traitChips,
            NearDecks = !trashed && _near.TryGetValue(d.Id, out var nd)
                ? nd.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x =>
                {
                    var mine = d.Slots.Select(sl => sl.CardId).ToHashSet();
                    var chips = DeckChipsConverter.Build(x.Slots).Select((c, i) => new NearChip(c, i < x.Slots.Count && mine.Contains(x.Slots[i].CardId))).ToList();
                    return new NearDeck(x.Name, chips, chips.Count(c => c.Shared));
                }).ToList()
                : new List<NearDeck>(),
            SearchText = searchText,
            Version = created, VersionText = "SPAM " + created, IsCurrentVersion = same,
            VersionBrush = new SolidColorBrush(Color.Parse(same ? "#2E7D5B" : impact.Broken ? "#B03A3A" : impact.IsImpacted ? "#C77B1E" : unknown ? "#5A5A6A" : "#8A7A2E")),
            VersionLabel = "SPAM " + created,
            VersionIcon = same ? "" : impact.Broken || impact.IsImpacted ? "⚠️" : "🔄",
            VersionItems = impact.Lines.Select((l, i) => MakeVersionLine(l, impact.ToneOf(i))).ToList(),
            VersionImpacted = impact.IsImpacted, VersionBroken = impact.Broken, VersionUnknown = unknown,
            VersionLines = impact.Lines, VersionSummary = summary,
            Emoji = style?.Emoji ?? "",
            ColorBrush = style?.Color is { } hex && Color.TryParse(hex, out var col) ? new SolidColorBrush(col) : Brushes.Transparent,
            Tags = d.Tags.Select(t => new TagChip(t, TagBrush(t))).ToList(),
            CollectionNames = colls,
            PersonalNote = personal,
            NearNames = !trashed && _near.TryGetValue(d.Id, out var nearDecks) ? nearDecks.Select(x => x.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList() : new List<string>(),
            InTrash = trashed,
            DeletedText = trashed ? "supprimé le " + _lib.DeletedAt(d.Id).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("fr-FR")) : "",
        };
        if (note is not null)
        {
            row.HasNote = true; row.NotePoints = note.Points; row.NoteText = note.Points + " / 100"; row.NoteLabel = note.Label;
            row.NoteBrush = SpamDrafter.App.Views.NoteColors.For(note.Label);
        }
        return row;
    }

    /// <summary>Recalcule tout (decks, collections, tags) après un changement ; la sélection et le deck aperçu sont conservés.</summary>
    public void Rebuild()
    {
        var keepSel = _all.Where(r => r.IsSelected).Select(r => r.Id).ToHashSet();
        var keepPreview = _preview?.Id;
        var trashView = _current?.Key == "trash";
        var source = trashView ? _lib.Trashed : _lib.Decks;
        _near = DeckSimilarity.Near(_lib.Decks.ToList());   // avant les lignes : chacune montre ses decks proches
        _suspendSel = true;
        _all = source.Select(d => MakeRow(d, trashView)).ToList();
        foreach (var r in _all) r.SetSelectedSilently(keepSel.Contains(r.Id));
        _suspendSel = false;

        // Le deck aperçu suit son deck rechargé.
        var newPreview = keepPreview is { } pid ? _all.FirstOrDefault(r => r.Id == pid) : null;
        if (!ReferenceEquals(newPreview, _preview))
        {
            _preview = newPreview;
            _previewName = newPreview?.Name ?? ""; _previewNote = newPreview?.PersonalNote ?? "";
            foreach (var n in new[] { nameof(Preview), nameof(HasPreview), nameof(PreviewName), nameof(PreviewNote) }) Raise(n);
        }

        RebuildSidebar();
        RebuildVersionOptions();
        RebuildElementChoices();
        RebuildChoices();
        RebuildTags();
        RebuildRows();
        RaiseSelection();
        Raise(nameof(HasImpacted));
    }

    private void RebuildSidebar()
    {
        var expanded = AllEntries().Where(e => e.IsGroup && e.IsExpanded).Select(e => e.Key).ToHashSet();
        if (_entries.Count == 0) { expanded.Add("challenges"); }
        var normal = _lib.Decks.ToList();
        var org = _lib.Organizer;
        var current = _kb.Manifest.GameVersion;
        var list = new List<SideEntry>();

        SideEntry Auto(string key, string title, string icon, Func<DeckRow, bool> match, bool warning = false) =>
            new(key, title) { Icon = icon, Matches = match, IsWarning = warning };

        list.Add(new SideEntry("h-auto", "COLLECTIONS PAR DÉFAUT") { IsHeader = true });
        list.Add(Auto("all", "Tous les decks", "🗂️", _ => true));
        list.Add(Auto("fav", "Favoris", "⭐", r => r.Favorite));
        list.Add(new SideEntry("cuisine", "Decks de la cuisine") { IsChefIcon = true, Matches = r => r.IsGenerated });

        var challenges = Auto("challenges", "Decks Challenges", "🏆", r => r.IsChallenge);
        challenges.IsGroup = true;
        foreach (var title in normal.Where(d => d.Challenge is not null).Select(d => d.Challenge!.Title).Distinct().OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase))
        {
            var t = title;
            challenges.Children.Add(new SideEntry("ch:" + t, t) { Depth = 1, Matches = r => r.Deck.Challenge?.Title == t });
        }
        if (challenges.Children.Count == 0) challenges.IsGroup = false;
        list.Add(challenges);

        list.Add(Auto("check", "À vérifier (mise à jour)", "⚠️", r => r.VersionImpacted, warning: true));
        list.Add(new SideEntry("trash", "Corbeille") { Icon = "🗑", AcceptsDrop = true });

        list.Add(new SideEntry("h-mine", "MES COLLECTIONS") { IsHeader = true });
        var mine = org.Data.Collections.OrderByDescending(c => c.Pinned).ToList();   // l'ordre choisi est gardé à l'intérieur de chaque groupe (tri stable)
        foreach (var c in mine)
        {
            var cc = c;
            list.Add(new SideEntry("col:" + c.Id, c.Name)
            {
                CollectionId = c.Id, AcceptsDrop = !c.IsSmart, IsSmart = c.IsSmart, IsPinned = c.Pinned,
                Icon = c.Emoji ?? (c.IsSmart ? "✨" : "📁"),
                Accent = c.Color is { } hex && Color.TryParse(hex, out var col) ? new SolidColorBrush(col) : Brushes.Transparent,
                Matches = r => cc.Contains(r.Deck),
            });
        }

        // Chaque ligne garde son état déplié ; les décomptes sont calculés sur les decks (pas la corbeille).
        var rowsForCount = _current?.Key == "trash" ? _lib.Decks.Select(d => MakeCountRow(d)).ToList() : _all;
        foreach (var e in list.Concat(list.SelectMany(x => x.Children)))
        {
            if (e.IsHeader) continue;
            if (e.Key == "trash") { e.Count = _lib.Trashed.Count; continue; }
            e.Count = rowsForCount.Count(r => e.Matches?.Invoke(r) ?? false);
            if (expanded.Contains(e.Key)) e.IsExpanded = true;
        }
        // Les groupes ne montrent que la somme sans doublon : « Decks Challenges » compte ses decks.
        _entries = list;
        var target = AllEntries().FirstOrDefault(e => e.Key == _currentKey && !e.IsHeader) ?? AllEntries().First(e => e.Key == "all");
        _current = target; _currentKey = target.Key;
        foreach (var e in AllEntries()) e.IsSelected = ReferenceEquals(e, target);
        _collectionName = CurrentCollection?.Name ?? "";
        RefreshSidebar();
        foreach (var n in new[] { nameof(CurrentEntry), nameof(IsTrash), nameof(IsUserCollection), nameof(CurrentCollection), nameof(CurrentTitle), nameof(CollectionName), nameof(IsSmartCollection), nameof(CurrentPinned), nameof(CurrentEmoji), nameof(CanRemoveFromCurrent) }) Raise(n);
        foreach (var c in new[] { RemoveFromCollectionCommand, DeleteCollectionCommand, TogglePinCommand, MoveCollectionUpCommand, MoveCollectionDownCommand, SetEmojiCommand, SetColorCommand,
                     DeleteCommand, RestoreCommand, PurgeCommand, EmptyTrashCommand }) c.RaiseCanExecuteChanged();
    }

    // Quand la corbeille est ouverte, _all contient les decks supprimés : les décomptes se font alors sur les vrais decks.
    private DeckRow MakeCountRow(Deck d) => MakeRow(d, false);

    private void RefreshSidebar()
    {
        Sidebar.Clear();
        foreach (var e in _entries)
        {
            Sidebar.Add(e);
            if (e.IsGroup && e.IsExpanded) foreach (var c in e.Children) Sidebar.Add(c);
        }
    }

    private void RebuildElementChoices()
    {
        if (ElementChoices.Count > 0 || _kb.Elements.Count == 0) return;
        foreach (var e in _kb.Elements.Where(e => e.Id != "divine").OrderBy(e => e.Order))
            ElementChoices.Add(new ElementChoice(e.Id, _kb.ElementName(e.Id), Icons.Element(_kb, e.Id, 22)));
    }

    private void RebuildVersionOptions()
    {
        var keep = _versionFilter.Id;
        var current = _kb.Manifest.GameVersion;
        var groups = _lib.Decks.GroupBy(d => string.IsNullOrEmpty(d.GameVersion) ? current : d.GameVersion).OrderByDescending(g => g.Key, StringComparer.Ordinal).ToList();
        VersionOptions.Clear();
        VersionOptions.Add(new DeckListOption("", "Toutes les versions"));
        foreach (var g in groups)
        {
            var impacted = g.Count(d => ImpactOf(d).IsImpacted);
            VersionOptions.Add(new DeckListOption(g.Key, $"SPAM {g.Key}{(g.Key == current ? " (actuelle)" : "")} · {g.Count()} deck(s)" + (impacted > 0 ? $" · ⚠ {impacted} touché(s)" : g.Key == current ? "" : " · aucune différence ne les touche")));
        }
        _versionFilter = VersionOptions.FirstOrDefault(o => o.Id == keep) ?? VersionOptions[0];
        Raise(nameof(VersionFilter));
    }

    private void RebuildChoices()
    {
        CollectionChoices.Clear();
        foreach (var c in _lib.Organizer.Data.Collections.Where(c => !c.IsSmart)) CollectionChoices.Add(new CollectionChoice(c.Id, (c.Emoji is { Length: > 0 } e ? e + " " : "") + c.Name));
        RebuildExportChoices();
        Raise(nameof(HasCollectionChoices));
    }

    private void RebuildExportChoices()
    {
        ExportChoices.Clear();
        var cur = CurrentCollection?.Id;
        foreach (var c in _lib.Organizer.Data.Collections.OrderByDescending(c => c.Id == cur))
            ExportChoices.Add(new CollectionChoice(c.Id, (c.Emoji is { Length: > 0 } e ? e + " " : "") + c.Name + (c.Id == cur ? "  (ouverte)" : "")));
        Raise(nameof(HasExportChoices));
    }

    private void RebuildTags()
    {
        var all = _lib.Decks.ToList();
        var names = DeckTags.All(all, _lib.Organizer.Data);
        _tagFilter.RemoveWhere(t => !names.Any(n => TextSearch.Normalize(n) == t));
        TagRows.Clear();
        foreach (var n in names)
        {
            var color = _lib.Organizer.TagColor(n);
            TagRows.Add(new TagRow(n, DeckTags.Count(all, n), TagBrush(n), color) { IsFiltered = _tagFilter.Contains(TextSearch.Normalize(n)) });
        }
        Raise(nameof(HasTagRows));
    }

    public bool HasTagRows => TagRows.Count > 0;
    public bool HasCollectionChoices => CollectionChoices.Count > 0;

    private void RebuildRows() => ApplyFilters();

    private bool Passes(DeckRow r)
    {
        if (_current is { Matches: { } m } && !IsTrash && !m(r)) return false;
        if (_favOnly && !r.Favorite) return false;
        if (_unfiledOnly && InManualCollection(r.Deck)) return false;
        if (_precisionOnly && !r.IsPrecision) return false;
        if (_critOnly && !r.IsCrit) return false;
        if (_elementFilter.Count > 0 && !_elementFilter.All(r.ElementIds.Contains)) return false;
        if (_impactedOnly && !r.VersionImpacted) return false;
        if (_versionFilter.Id.Length > 0 && r.Version != _versionFilter.Id) return false;
        switch (_origin.Id)
        {
            case "manual": if (!(r.Deck.Origin == DeckOrigin.Manual && r.Deck.Challenge is null)) return false; break;
            case "generated": if (!r.IsGenerated) return false; break;
            case "challenge": if (!r.IsChallenge) return false; break;
        }
        if (_tagFilter.Count > 0)
        {
            var mine = r.Deck.Tags.Select(TextSearch.Normalize).ToHashSet();
            if (_tagAll ? !_tagFilter.All(mine.Contains) : !_tagFilter.Any(mine.Contains)) return false;
        }
        if (!TextSearch.Query(_search).Matches(r.SearchText, (f, op, v) => RowField(r, f, op, v))) return false;
        return true;
    }

    /// <summary>Champs de la recherche avancée des decks : nom, tag, carte, talent, collection, version, element, note.</summary>
    private bool? RowField(DeckRow r, string field, string op, string value)
    {
        var v = TextSearch.Normalize(value);
        bool Has(string? t) => t is not null && TextSearch.Normalize(t).Contains(v, StringComparison.Ordinal);
        switch (field)
        {
            case "nom": return Has(r.Name);
            case "tag": return r.Deck.Tags.Any(Has);
            case "collection": return r.CollectionNames.Any(Has);
            case "version": return Has(r.Version);
            case "carte": return r.Deck.Slots.Any(sl => Has(_items.TryGetValue(sl.CardId, out var it) ? it.Name : sl.CardId));
            case "talent": return r.Deck.Slots.Any(sl => sl.TalentId is not null && Has(_kb.TalentName(sl.TalentId)));
            case "precision": return r.IsPrecision;
            case "critique": return r.IsCrit;
            case "element": return r.ElementIds.Any(e => Has(_kb.ElementName(e)));
            case "note": return r.HasNote ? SearchQuery.Compare(r.NotePoints, op, value) : false;
            default: return null;
        }
    }

    private void ApplyFilters()
    {
        IEnumerable<DeckRow> q = _all.Where(Passes);
        q = _sort.Id switch
        {
            "recent" => q.OrderByDescending(r => r.Deck.ModifiedUtc ?? DateTime.MinValue).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
            "favorites" => q.OrderByDescending(r => r.Favorite).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
            "note" => q.OrderByDescending(r => r.NotePoints).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
            "version" => q.OrderBy(r => r.Version, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => q.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var list = q.ToList();
        Rows.Clear();
        foreach (var r in list) Rows.Add(r);
        foreach (var n in new[] { nameof(CountText), nameof(IsEmptyList), nameof(EmptyText), nameof(FiltersActive), nameof(FilterCount), nameof(FiltersHeader), nameof(CanSaveFilterAsCollection), nameof(AllShownSelected) }) Raise(n);
        NewSmartCollectionCommand?.RaiseCanExecuteChanged();
    }

    public void ClearFilters()
    {
        _search = ""; _favOnly = false; _unfiledOnly = false; _precisionOnly = false; _critOnly = false; _elementFilter.Clear(); foreach (var ec in ElementChoices) ec.IsOn = false; _impactedOnly = false; _origin = OriginOptions[0]; _versionFilter = VersionOptions[0]; _tagFilter.Clear();
        foreach (var t in TagRows) t.IsFiltered = false;
        foreach (var n in new[] { nameof(Search), nameof(FavoritesOnly), nameof(UnfiledOnly), nameof(PrecisionOnly), nameof(CritOnly), nameof(ImpactedOnly), nameof(OriginFilter), nameof(VersionFilter) }) Raise(n);
        ApplyFilters();
    }

    public void ToggleTagFilter(string tag)
    {
        var key = TextSearch.Normalize(tag);
        if (!_tagFilter.Remove(key)) _tagFilter.Add(key);
        foreach (var t in TagRows) t.IsFiltered = _tagFilter.Contains(TextSearch.Normalize(t.Name));
        Raise(nameof(ActiveTagFilters));
        ApplyFilters();
    }

    // ---------------------------------------------------------------- Annuler / rétablir

    private sealed record Snap(string Org, Dictionary<Guid, (string Tags, bool Fav, string Version)> Decks, HashSet<Guid> Trash)
    {
        public bool SameAs(Snap o) => Org == o.Org && Trash.SetEquals(o.Trash) && Decks.Count == o.Decks.Count
                                      && Decks.All(kv => o.Decks.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    private Snap Capture() => new(_lib.Organizer.Snapshot(),
        _lib.Decks.ToDictionary(d => d.Id, d => (string.Join("\u001f", d.Tags), d.Favorite, d.GameVersion)),
        _lib.Trashed.Select(d => d.Id).ToHashSet());

    private void Apply(Snap s)
    {
        _restoring = true;
        try
        {
            var toTrash = _lib.Decks.Where(d => s.Trash.Contains(d.Id)).Select(d => d.Id).ToList();
            if (toTrash.Count > 0) _lib.Trash(toTrash);
            var toRestore = _lib.Trashed.Where(d => !s.Trash.Contains(d.Id)).Select(d => d.Id).ToList();
            if (toRestore.Count > 0) _lib.RestoreFromTrash(toRestore);
            var changed = new List<Deck>();
            foreach (var d in _lib.Decks)
            {
                if (!s.Decks.TryGetValue(d.Id, out var v)) continue;
                var tags = string.Join("\u001f", d.Tags);
                if (tags == v.Tags && d.Favorite == v.Fav && d.GameVersion == v.Version) continue;
                d.Tags = v.Tags.Length == 0 ? new List<string>() : v.Tags.Split('\u001f').ToList();
                d.Favorite = v.Fav; d.GameVersion = v.Version;
                changed.Add(d);
            }
            if (changed.Count > 0) _lib.SaveQuiet(changed);
            _lib.Organizer.RestoreSnapshot(s.Org);
            _lib.Organizer.Save();
        }
        finally { _restoring = false; }
        Rebuild();
    }

    /// <summary>Exécute une action de gestion en gardant de quoi l'annuler.</summary>
    private void Do(string label, Action action)
    {
        var before = Capture();
        _restoring = true;
        try { action(); }
        finally { _restoring = false; }
        // Les décks ont pu être rechargés pendant l'action : un seul recalcul à la fin.
        var after = Capture();
        if (!before.SameAs(after))
        {
            _undo.Add((label, before, after)); _redo.Clear();
            if (_undo.Count > 100) _undo.RemoveAt(0);
            _lib.Organizer.Save();
            Status = label;
        }
        Rebuild();
        RaiseUndo();
    }

    private void RaiseUndo()
    {
        foreach (var n in new[] { nameof(CanUndo), nameof(CanRedo), nameof(UndoTip), nameof(RedoTip) }) Raise(n);
        UndoCommand.RaiseCanExecuteChanged(); RedoCommand.RaiseCanExecuteChanged();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var a = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        Apply(a.Before); _redo.Add(a);
        Status = "Annulé : " + a.Label; RaiseUndo();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var a = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        Apply(a.After); _undo.Add(a);
        Status = "Rétabli : " + a.Label; RaiseUndo();
    }

    // ---------------------------------------------------------------- Actions de gestion

    private List<Deck> SelectedDecks() => Selected.Select(r => _lib.Decks.FirstOrDefault(d => d.Id == r.Id)).Where(d => d is not null).Select(d => d!).ToList();

    private static string Plural(int n, string one, string many) => n == 1 ? one : many;

    private void NewCollection()
    {
        var name = _newCollection.Trim().Length > 0 ? _newCollection.Trim() : "Nouvelle collection";
        DeckCollection? made = null;
        var ids = Selected.Select(r => r.Id).ToList();
        Do($"Créer la collection « {name} »", () => { made = _lib.Organizer.Create(name); if (ids.Count > 0) _lib.Organizer.Add(made.Id, ids); });
        NewCollectionName = "";
        if (made is not null && AllEntries().FirstOrDefault(e => e.CollectionId == made.Id) is { } e) OpenEntry(e);
    }

    private void NewSmartCollection()
    {
        var rule = new SmartRule { FavoriteOnly = _favOnly, Origin = _origin.Id == "all" ? "" : _origin.Id, Version = _versionFilter.Id,
            Search = _search.Trim(), Unfiled = _unfiledOnly, Precision = _precisionOnly, Crit = _critOnly };
        rule.Elements.AddRange(_elementFilter);
        var tags = _tagFilter.Select(k => TagRows.FirstOrDefault(t => TextSearch.Normalize(t.Name) == k)?.Name ?? k).ToList();
        if (_tagAll) rule.TagsAll.AddRange(tags); else rule.TagsAny.AddRange(tags);
        var name = _newCollection.Trim().Length > 0 ? _newCollection.Trim() : "Collection intelligente";
        DeckCollection? made = null;
        Do($"Créer la collection intelligente « {name} »", () => made = _lib.Organizer.Create(name, rule));
        NewCollectionName = "";
        if (made is not null && AllEntries().FirstOrDefault(e => e.CollectionId == made.Id) is { } e) { ClearFilters(); OpenEntry(e); }
    }

    private void DeleteCurrentCollection()
    {
        if (CurrentCollection is not { } c) return;
        var id = c.Id; var name = c.Name;
        var n = _lib.Decks.Count(d => c.Contains(d));
        _confirmAction = () =>
        {
            _currentKey = "all";
            Do($"Supprimer la collection « {name} » (ses decks restent)", () => _lib.Organizer.Delete(id));
        };
        ConfirmText = c.IsSmart ? $"Supprimer la collection intelligente « {name} » ? Aucun deck n'est supprimé (tu pourras annuler)."
            : $"Supprimer la collection « {name} » ? Ses {n} {Plural(n, "deck", "decks")} ne sont pas supprimés, ils restent dans « Tous les decks » (tu pourras annuler).";
    }

    private void TogglePin()
    {
        if (CurrentCollection is not { } c) return;
        Do(c.Pinned ? $"Désépingler « {c.Name} »" : $"Épingler « {c.Name} »", () => c.Pinned = !c.Pinned);
    }

    /// <summary>Glisser-déposer d'une collection : elle prend la place juste avant ou juste après une autre (collections créées seulement).</summary>
    public void ReorderCollection(Guid id, Guid targetId, bool after)
    {
        if (id == targetId || _lib.Organizer.Find(id) is not { } c) return;
        var list = _lib.Organizer.Data.Collections;
        if (list.FindIndex(x => x.Id == targetId) < 0) return;
        Do($"Déplacer « {c.Name} »", () =>
        {
            var from = list.FindIndex(x => x.Id == id);
            list.RemoveAt(from);
            var t = list.FindIndex(x => x.Id == targetId);
            list.Insert(after ? t + 1 : t, c);
        });
    }

    private void MoveCollection(int delta)
    {
        if (CurrentCollection is not { } c) return;
        var i = _lib.Organizer.Data.Collections.FindIndex(x => x.Id == c.Id);
        Do($"Déplacer « {c.Name} »", () => _lib.Organizer.Move(c.Id, i + delta));
    }

    private void SetCollectionStyle(string? emoji, string? color, bool emojiMode)
    {
        if (CurrentCollection is not { } c) return;
        if (emojiMode) Do($"Changer l'emoji de « {c.Name} »", () => c.Emoji = string.IsNullOrEmpty(emoji) || c.Emoji == emoji ? null : emoji);
        else Do($"Changer la couleur de « {c.Name} »", () => c.Color = string.IsNullOrEmpty(color) || c.Color == color ? null : color);
    }

    public void AddSelectionToCollection(Guid collectionId) => AddToCollection(collectionId, Selected.Select(r => r.Id).ToList());

    public void AddToCollection(Guid collectionId, IReadOnlyList<Guid> ids)
    {
        if (_lib.Organizer.Find(collectionId) is not { IsSmart: false } c) return;
        var added = 0;
        Do($"Ajouter {ids.Count} {Plural(ids.Count, "deck", "decks")} à « {c.Name} »", () => added = _lib.Organizer.Add(collectionId, ids));
        if (added < ids.Count) Status = added == 0 ? $"Déjà dans « {c.Name} » : rien n'a été dupliqué." : $"{added} ajouté(s) à « {c.Name} » ({ids.Count - added} y étaient déjà).";
    }

    /// <summary>Vrai dans une collection du joueur (rangée à la main) et dans « Favoris » : on peut en retirer des decks.</summary>
    public bool CanRemoveFromCurrent => CurrentCollection is { IsSmart: false } || _current?.Key == "fav";

    private void RemoveSelectionFromCurrent()
    {
        if (_current?.Key == "fav") { SetFavorite(Selected.Select(r => r.Id).ToList(), false); return; }
        if (CurrentCollection is not { IsSmart: false } c) return;
        var ids = Selected.Select(r => r.Id).ToList();
        Do($"Retirer {ids.Count} {Plural(ids.Count, "deck", "decks")} de « {c.Name} »", () => _lib.Organizer.Remove(c.Id, ids));
    }

    /// <summary>Un glisser-déposer sur une ligne de la colonne de gauche. Renvoie faux si la ligne n'accepte rien.</summary>
    public bool Drop(SideEntry target, IReadOnlyList<Guid> ids, bool copy)
    {
        if (ids.Count == 0) return false;
        if (target.Key == "trash")
        {
            if (IsTrash) return false;
            DeleteIds(ids); return true;
        }
        if (IsTrash && target.Key == "all") { RestoreIds(ids); return true; }
        if (target.Key == "fav") { SetFavorite(ids, true); return true; }
        if (target.CollectionId is not { } cid || !target.AcceptsDrop) return false;
        var from = CurrentCollection is { IsSmart: false } cur && cur.Id != cid ? cur : null;
        var name = _lib.Organizer.Find(cid)?.Name ?? "";
        Do((copy || from is null ? "Ajouter" : "Déplacer") + $" {ids.Count} {Plural(ids.Count, "deck", "decks")} vers « {name} »", () =>
        {
            _lib.Organizer.Add(cid, ids);
            if (!copy && from is not null) _lib.Organizer.Remove(from.Id, ids);
        });
        return true;
    }

    /// <summary>Un glisser-déposer sur un tag de la gestion des tags.</summary>
    public void DropOnTag(TagRow tag, IReadOnlyList<Guid> ids)
    {
        var decks = _lib.Decks.Where(d => ids.Contains(d.Id)).ToList();
        Do($"Ajouter le tag « {tag.Name} » à {decks.Count} {Plural(decks.Count, "deck", "decks")}", () => _lib.SaveQuiet(DeckTags.Add(decks, tag.Name)));
    }

    private void AddTagToSelection(string tag)
    {
        tag = DeckTags.Clean(tag);
        if (tag.Length == 0) return;
        var decks = SelectedDecks();
        Do($"Ajouter le tag « {tag} » à {decks.Count} {Plural(decks.Count, "deck", "decks")}", () => _lib.SaveQuiet(DeckTags.Add(decks, tag)));
    }

    private void RemoveTagFromSelection(string tag)
    {
        var decks = SelectedDecks();
        Do($"Retirer le tag « {tag} » de {decks.Count} {Plural(decks.Count, "deck", "decks")}", () => _lib.SaveQuiet(DeckTags.Remove(decks, tag)));
    }

    /// <summary>Tags portés par au moins un deck sélectionné (pour proposer de les retirer).</summary>
    public IReadOnlyList<string> SelectedTags => Selected.SelectMany(r => r.Deck.Tags).DistinctBy(TextSearch.Normalize).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();

    private void ToggleFavoriteOfSelection()
    {
        var ids = Selected.Select(r => r.Id).ToList();
        SetFavorite(ids, !Selected.All(r => r.Favorite));
    }

    private void SetFavorite(IReadOnlyList<Guid> ids, bool value)
    {
        var decks = _lib.Decks.Where(d => ids.Contains(d.Id) && d.Favorite != value).ToList();
        if (decks.Count == 0) { Status = value ? "Déjà en favoris." : "Aucun favori à retirer."; return; }
        Do((value ? "Mettre en favori " : "Retirer des favoris ") + $"{decks.Count} {Plural(decks.Count, "deck", "decks")}", () =>
        {
            foreach (var d in decks) d.Favorite = value;
            _lib.SaveQuiet(decks);
        });
    }

    private void DeleteSelection() => DeleteIds(Selected.Select(r => r.Id).ToList());

    private void DeleteIds(IReadOnlyList<Guid> ids)
    {
        var list = _lib.Decks.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToList();
        if (list.Count == 0) return;
        Do($"Mettre {list.Count} {Plural(list.Count, "deck", "decks")} à la corbeille", () => _lib.Trash(list));
        Status = $"{list.Count} {Plural(list.Count, "deck mis", "decks mis")} à la corbeille : « Annuler » ou la corbeille permettent de les récupérer.";
    }

    private void RestoreSelection() => RestoreIds(Selected.Select(r => r.Id).ToList());

    private void RestoreIds(IReadOnlyList<Guid> ids)
    {
        var list = _lib.Trashed.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToList();
        if (list.Count == 0) return;
        Do($"Restaurer {list.Count} {Plural(list.Count, "deck", "decks")}", () => _lib.RestoreFromTrash(list));
    }

    private void AskPurge(List<DeckRow> rows)
    {
        if (rows.Count == 0) return;
        var ids = rows.Select(r => r.Id).ToList();
        _confirmAction = () =>
        {
            _undo.Clear(); _redo.Clear();   // une suppression définitive ne s'annule pas : l'historique ne doit plus y toucher
            _lib.PurgeFromTrash(ids);
            Status = $"{ids.Count} {Plural(ids.Count, "deck supprimé", "decks supprimés")} pour de bon.";
            RaiseUndo();
        };
        ConfirmText = $"Supprimer pour de bon {ids.Count} {Plural(ids.Count, "deck", "decks")} ? Cette action ne peut pas être annulée.";
    }

    private void EndConfirm() { ConfirmText = ""; _confirmAction = null; }

    private void MarkChecked() => MarkChecked(SelectedDecks());

    private void MarkChecked(IEnumerable<Deck> chosen)
    {
        var current = _kb.Manifest.GameVersion;
        var decks = chosen.Where(d => d.GameVersion != current && ImpactOf(d) is { Broken: false }).ToList();
        if (decks.Count == 0) return;
        Do($"Marquer {decks.Count} {Plural(decks.Count, "deck", "decks")} comme vérifié(s) pour SPAM {current}", () =>
        {
            foreach (var d in decks) d.GameVersion = current;
            _lib.SaveQuiet(decks);
        });
    }

    private void CopyText()
    {
        var text = string.Join(Environment.NewLine + Environment.NewLine, SelectedDecks().Select(d => DeckText.Format(d, _kb)));
        CopyRequested?.Invoke(text);
        Status = $"{SelectedCount} {Plural(SelectedCount, "deck copié", "decks copiés")} dans le presse-papiers.";
    }

    /// <summary>Écrit les decks choisis (et leur collection) dans un fichier .zip à partager.</summary>
    public void ExportTo(string path, IReadOnlyList<Deck> decks, DeckCollection? collection)
    {
        try
        {
            DeckBackup.CreateFor(decks, collection, path);
            Status = $"{decks.Count} {Plural(decks.Count, "deck exporté", "decks exportés")} dans {System.IO.Path.GetFileName(path)}. Pour les importer : « Restaurer… » du Deck builder.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = "Export impossible : " + e.Message; }
    }

    // ---------------------------------------------------------------- Gestion des tags

    private void CreateTag()
    {
        var name = DeckTags.Clean(_newTag);
        if (name.Length == 0) return;
        if (TagRows.Any(t => TextSearch.Normalize(t.Name) == TextSearch.Normalize(name))) { Status = $"Le tag « {name} » existe déjà."; return; }
        Do($"Créer le tag « {name} »", () => DeckTags.Create(_lib.Decks.ToList(), _lib.Organizer.Data, name));
        NewTag = "";
    }

    private void RenameTag(TagRow t)
    {
        var name = DeckTags.Clean(t.EditName);
        if (name.Length == 0 || name == t.Name) { t.EditName = t.Name; return; }
        var all = _lib.Decks.ToList();
        var merge = TagRows.Any(x => x.Name != t.Name && TextSearch.Normalize(x.Name) == TextSearch.Normalize(name));
        Do(merge ? $"Fusionner le tag « {t.Name} » dans « {name} »" : $"Renommer le tag « {t.Name} » en « {name} »",
            () => _lib.SaveQuiet(DeckTags.Rename(all, _lib.Organizer.Data, t.Name, name)));
    }

    private void AskDeleteTag(TagRow t)
    {
        _confirmAction = () =>
        {
            var all = _lib.Decks.ToList();
            Do($"Supprimer le tag « {t.Name} »", () => _lib.SaveQuiet(DeckTags.Delete(all, _lib.Organizer.Data, t.Name)));
        };
        ConfirmText = t.Count == 0 ? $"Supprimer le tag « {t.Name} » ?"
            : $"Supprimer le tag « {t.Name} » ? Il sera retiré de {t.Count} {Plural(t.Count, "deck", "decks")} (tu pourras annuler).";
    }

    private void CycleTagColor(TagRow t)
    {
        var palette = DefaultTagColors;
        var i = t.Color is null ? -1 : Array.IndexOf(palette, t.Color);
        var next = i + 1 >= palette.Length ? null : palette[i + 1];
        Do($"Changer la couleur du tag « {t.Name} »", () => _lib.Organizer.SetTagColor(t.Name, next));
    }

    /// <summary>Tags qui existent mais qu'aucun deck ne porte (pour les nettoyer).</summary>
    public int UnusedTagCount => TagRows.Count(t => t.Count == 0);

    // ---------------------------------------------------------------- Divers

    /// <summary>Remet à jour la colonne de gauche après le dépliage d'un groupe.</summary>
    public void RefreshSidebarPublic() => RefreshSidebar();

    /// <summary>Ajoute les decks (et collections) d'un .zip, sans rien supprimer.</summary>
    public void ImportFrom(string path)
    {
        var r = _lib.RestoreFrom(path);
        Status = r.Problems.Count > 0 && r.Added + r.Updated + r.Skipped == 0 ? r.Problems[0]
            : $"Import terminé : {r.Added} ajouté(s), {r.Updated} mis à jour, {r.Skipped} déjà à jour" + (r.Problems.Count > 0 ? $", {r.Problems.Count} problème(s)." : ".");
    }

    /// <summary>Le joueur arrive sur l'onglet : les notes (mesurées dans Tester) et la corbeille sont relues.</summary>
    public void Refresh() => Rebuild();
}
