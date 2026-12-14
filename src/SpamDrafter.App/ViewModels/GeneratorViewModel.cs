using System.Collections.ObjectModel;
using SpamDrafter.Core.Decks;
using SpamDrafter.Core.Knowledge;
using SpamDrafter.Core.Text;
using SpamDrafter.Engines;
using SpamDrafter.Engines.Analysis;
using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.History;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.App.ViewModels;

/// <summary>Une carte imposée, avec son talent (null = « Choix du chef »).</summary>
public sealed class FixedSlotViewModel : ViewModelBase
{
    private TalentOption _talent;

    public FixedSlotViewModel(CardItem card, KnowledgeBase kb, IReadOnlyList<string>? allowedTalents = null)
    {
        Card = card;
        // Phase 15 : en mode « possédés », seuls les talents possédés se proposent.
        TalentOptions = new[] { new TalentOption(null, "Choix du chef") }
            .Concat(card.Card.Talents.Select((t, i) => (t, i)).Where(x => allowedTalents is null || allowedTalents.Contains(x.t))
                .Select(x => new TalentOption(x.t, $"{x.i + 1}. {kb.TalentName(x.t)}"))).ToList();
        _talent = TalentOptions[0];
    }

    public CardItem Card { get; }
    public IReadOnlyList<TalentOption> TalentOptions { get; }
    public TalentOption Talent { get => _talent; set => Set(ref _talent, value); }
}

public sealed record EffortOption(Effort Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Une carte imposée pour une génération : son nom (et le talent utilisé s'il y en a un) ; un clic ouvre sa fiche.</summary>
public sealed record SourceCard(CardItem Card, string Label);

/// <summary>Une carte d'un deck proposé : cliquable pour l'écarter (ou la remettre).</summary>
public sealed class ProposalChip : ViewModelBase
{
    private bool _excluded;
    public ProposalChip(DeckChip chip) => Chip = chip;
    public DeckChip Chip { get; }
    public bool IsExcluded { get => _excluded; set { if (Set(ref _excluded, value)) { Raise(nameof(Tip)); Raise(nameof(Dim)); } } }
    public double Dim => _excluded ? 0.35 : 1;
    public string Tip => (Chip.TalentName.Length > 0 ? Chip.TalentName + "\n" : "")
        + (_excluded ? "Carte écartée : clique pour la remettre" : "Clique pour écarter cette carte");
}

/// <summary>Un deck proposé par le Cuisinier.</summary>
public sealed class ProposalViewModel : ViewModelBase
{
    private bool _saved;
    public ProposalViewModel(int rank, GeneratedDeck deck, IReadOnlyList<string> lines, IReadOnlyList<SourceCard>? source = null)
    {
        Deck = deck;
        Source = source ?? Array.Empty<SourceCard>();
        Rank = rank;
        Title = $"Proposition {rank}";
        Lines = lines;
        SetNote(deck);
    }

    private void SetNote(GeneratedDeck deck)
    {
        if (!deck.Measured && deck.Precomputed)
        {
            // Pré-calculée par le Studio : la note de référence est mesurée juste après (D-074), en quelques secondes.
            NoteText = "… / 100"; NoteLabel = "mesure en cours"; NoteHint = ""; WinsText = ""; NoteDetail = "La note est en cours de mesure.";
            return;
        }
        var n = DeckNote.From(deck.Score, deck.Margin95);
        // Jauge : part de 0 puis monte jusqu'à la note (la barre s'anime, voir le style « gauge » du thème).
        Avalonia.Threading.DispatcherTimer.RunOnce(() => { Gauge = n.Points; Raise(nameof(Gauge)); }, TimeSpan.FromMilliseconds(120));
        NoteText = n.Text;
        NoteLabel = n.Label;
        WinsText = DeckNote.WinsText(deck.Score);
        NoteBrush = SpamDrafter.App.Views.NoteColors.For(n.Label);
        NoteHint = n.NeedsConfirmation ? "à confirmer : peu de duels" : "";
        // Le détail de la mesure reste disponible, mais n'encombre pas l'écran (info-bulle).
        NoteDetail = $"Mesuré sur {deck.Games} duels simulés : {100 * deck.Score:0} % de victoires (marge d'erreur ± {100 * deck.Margin95:0} points). " +
                     "La note va de 0 à 100 ; 100 = niveau d'un deck de la méta.";
    }
    public GeneratedDeck Deck { get; }
    /// <summary>Les cartes de la proposition en pastilles (cadre de rareté, talent choisi), comme dans la liste des decks.</summary>
    public IReadOnlyList<ProposalChip> Chips => _chips ??= DeckChipsConverter.Build(Deck.Deck.Select(s => new SpamDrafter.Core.Decks.DeckSlot(s.CardId, s.TalentId)))
        .Select(c => new ProposalChip(c)).ToList();
    private IReadOnlyList<ProposalChip>? _chips;
    public int Rank { get; }
    /// <summary>Les cartes (et talents) imposées pour générer cette proposition, affichées à droite de la boîte.</summary>
    public IReadOnlyList<SourceCard> Source { get; }
    public bool HasSource => Source.Count > 0;
    /// <summary>« Carte imposée: » au singulier quand il n'y a qu'une carte.</summary>
    public string SourceTitle => Source.Count > 1 ? "Cartes imposées:" : "Carte imposée:";
    public string Title { get; }
    /// <summary>Note sur 100 (D-072, D-074), par exemple « 54 / 100 ».</summary>
    public string NoteText { get; private set; } = "";
    /// <summary>Couleur du niveau de la note (Parfait multicolore, Excellent bleu, Bon vert, Passable jaune, Faible orange, Intankable rouge).</summary>
    public Avalonia.Media.IBrush NoteBrush { get; private set; } = Avalonia.Media.Brushes.White;
    /// <summary>Intankable, Faible, Passable, Bon, Excellent ou Parfait.</summary>
    /// <summary>Note de 0 à 100 pour la jauge animée (0 au début, puis la note).</summary>
    public double Gauge { get; private set; }
    public string NoteLabel { get; private set; } = "";
    /// <summary>« 58 % de victoires » : visible à côté de la note (distingue deux decks à 100 / 100).</summary>
    public string WinsText { get; private set; } = "";
    public bool HasWinsText => WinsText.Length > 0;
    public string NoteHint { get; private set; } = "";
    public string NoteDetail { get; private set; } = "";
    public bool HasNoteHint => NoteHint.Length > 0;
    public IReadOnlyList<string> Lines { get; }
    public bool Saved { get => _saved; set { if (Set(ref _saved, value)) Raise(nameof(SaveLabel)); } }
    /// <summary>Le deck sauvegardé à partir de cette proposition (null tant qu'elle ne l'est pas).</summary>
    public Deck? SavedDeck { get; set; }
    public string SaveLabel => Saved ? "Sauvegardé ✓" : "Sauvegarder";
}

/// <summary>Une ligne de l'historique : une génération gardée en mémoire (sa meilleure note pour le tri).</summary>
public sealed record HistoryItem(HistoryEntry Entry, string Title, string Subtitle, string ElementsText, string ExcludedText, string Haystack)
{
    public bool HasElements => ElementsText.Length > 0;
    public bool HasExcluded => ExcludedText.Length > 0;
    public double Best => Entry.Proposals is { Count: > 0 } p ? p.Max(x => x.Score) : 0;
    public string BestText => Entry.Proposals is { Count: > 0 } p
        ? $"{p.Count} proposition(s)" : "";   // la note sur 100 ne s'affiche que dans l'onglet Tester (demande du 04/12/2026)
}

/// <summary>
/// Onglet Génération de deck (phase 8, lot D) : choisir 1 à 4 cartes, lancer le Grand Cuisinier, lire les propositions,
/// demander le rapport du Grand Analyseur, sauvegarder un deck (origine « généré », visible dans le Drafter, D-017).
/// Les calculs passent par le coordinateur, sur un fil de travail : l'interface reste utilisable et le calcul s'annule.
/// </summary>
public sealed class GeneratorViewModel : ViewModelBase
{
    private readonly KnowledgeBase _kb;
    private readonly Coordinator _coordinator;
    private readonly DeckLibrary _library;
    private readonly Dictionary<string, CardItem> _byId;
    private readonly Action<Action> _post;
    private CancellationTokenSource? _cts;
    private EffortOption _effort;
    private string _status = "Choisis 1 à 4 cartes, puis lance la cuisine.";
    private string _step = "";
    private double _progress;
    private bool _busy;
    private readonly GenerationHistory? _history;

    /// <param name="post">Exécute une action sur le fil de l'interface (par défaut, le répartiteur d'Avalonia).</param>
    public GeneratorViewModel(CardBrowser browser, IReadOnlyList<CardItem> items, KnowledgeBase kb, Coordinator coordinator,
        DeckLibrary library, Action<Action>? post = null, GenerationHistory? history = null)
    {
        Browser = browser; _kb = kb; _coordinator = coordinator; _library = library; _history = history;
        _post = post ?? (a => Avalonia.Threading.Dispatcher.UIThread.Post(a));
        _byId = items.ToDictionary(i => i.Card.Id);
        EffortOptions =
        [
            new(Engines.Effort.Rapide, "Rapide (≈ 4 fois moins de duels)"),
            new(Engines.Effort.Normal, "Normal (≈ 1 minute)"),
            new(Engines.Effort.Precis, "Précis (≈ 2 à 3 fois plus de duels)"),
        ];
        _effort = EffortOptions[1];
        AddCommand = new RelayCommand(_ => AddSelected(), _ => !IsBusy);
        RemoveCommand = new RelayCommand(p => { if (p is FixedSlotViewModel s && !IsBusy) { Fixed.Remove(s); Refresh(); } });
        OpenCardCommand = new RelayCommand(p => { if (p is SourceCard sc) OpenCardRequested?.Invoke(sc.Card); });
        RemoveProposalCommand = new RelayCommand(p => { if (p is ProposalViewModel pr) RemoveProposal(pr); });
        ClearCommand = new RelayCommand(_ => { if (!IsBusy) { Fixed.Clear(); Refresh(); } });
        GenerateCommand = new RelayCommand(_ => _ = GenerateAsync(), _ => !IsBusy && Fixed.Count is > 0 and <= Deck.MaxCards);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsBusy);
        SaveCommand = new RelayCommand(p => { if (p is ProposalViewModel pr) Save(pr); });
        TestCommand = new RelayCommand(p => { if (p is ProposalViewModel pr && !IsBusy) TestProposal(pr); }, _ => !IsBusy);
        Proposals.CollectionChanged += (_, _) => Raise(nameof(HasProposals));
        OpenHistoryCommand = new RelayCommand(p => { if (p is HistoryItem h) OpenHistory(h.Entry); }, _ => !IsBusy);
        RemoveHistoryCommand = new RelayCommand(p => { if (p is HistoryItem h) _history?.Remove(h.Entry.Id); });
        ClearHistoryCommand = new RelayCommand(_ => _history?.ClearKind(HistoryKind.Generation), _ => _historyTotal > 0);
        InitExclusion();
        // Orientation élémentaire (06/12/2026, demande de l'utilisateur) : les 6 éléments (pas l'éther), tous désélectionnés au départ.
        ElementChoices = kb.Elements.Where(e => e.Id != "divine")
            .Select(e => new ElementPick(e.Id, kb.ElementName(e.Id), Icons.Load(kb, e.Icon, 32), ElementsChanged)).ToList();
        SelectAllElementsCommand = new RelayCommand(_ => { if (!IsBusy) SetAllElements(true); });
        ClearElementsCommand = new RelayCommand(_ => { if (!IsBusy) SetAllElements(false); });
        if (_history is not null) { _history.Changed += (_, _) => RefreshHistory(); RefreshHistory(); }
    }

    private CollectionViewModel? _collection;
    /// <summary>Collection du joueur (phase 15) : en mode « possédés », le Cuisinier ne propose que ses cartes et ses talents.</summary>
    public CollectionViewModel? Collection
    {
        get => _collection;
        set
        {
            _collection = value;
            if (value is null) return;
            value.Changed += () =>
            {
                // Une carte imposée qui n'est plus possédée est retirée ; les talents imposés sont revérifiés.
                if (!IsBusy)
                {
                    foreach (var f in Fixed.Where(f => !value.Shows(f.Card)).ToList()) Fixed.Remove(f);
                    foreach (var f in Fixed.Where(f => f.Talent.Id is { } t && !value.AllowedTalents(f.Card).Contains(t) && value.OwnedOnly).ToList())
                    { var i = Fixed.IndexOf(f); Fixed[i] = new FixedSlotViewModel(f.Card, _kb, value.AllowedTalents(f.Card)); }
                    Refresh();
                }
                Raise(nameof(OwnedOnly)); Raise(nameof(ResultMode));
            };
        }
    }

    /// <summary>Le mode des propositions affichées.</summary>
    public string ResultMode => OwnedOnly ? "Avec tes cartes et talents possédés" : "Avec toutes les cartes et tous les talents";

    // ----- Résultat (02/12/2026) : seulement la cuisine des ingrédients sélectionnés, avec le mode de collection en cours. Les
    // autres cuisines sont dans l'onglet Historique. « cuisinier:liens » (04/12/2026) : les cuisines faites avant le Cuisinier
    // sans oracle ne sont pas reprises comme si elles venaient de lui.
    private string CurrentScope() => (_collection?.Scope ?? "") + (_cookType == 0 ? "|cuisinier:liens3" : "|cuisinier:oracle")
        + (Excluded.Count == 0 ? "" : "|ecartees:" + string.Join(",", Excluded.Select(c => c.Card.Id).Order(StringComparer.Ordinal)))
        + (ChosenElements.Count == 0 ? "" : "|elements:" + string.Join(",", ChosenElements.Order(StringComparer.Ordinal)));
    private List<DuelSlot> CurrentSlots() => Fixed.Select(f => new DuelSlot(f.Card.Card.Id, f.Talent.Id)).ToList();

    private void ShowCurrentResult()
    {
        if (IsBusy || _history is null) return;
        var slots = CurrentSlots();
        if (slots.Count > 0 && _history.FindGeneration(slots, SelectedEffort.Value, CurrentScope()) is { Proposals: { Count: > 0 } kept })
            ShowProposals(kept, slots);
        else Proposals.Clear();
    }

    private int _resultTab;
    /// <summary>Onglet affiché à droite : 0 = Résultat, 1 = Historique.</summary>
    public int SelectedResultTab { get => _resultTab; set => Set(ref _resultTab, value); }
    /// <summary>Le générateur est limité aux cartes et talents possédés.</summary>
    public bool OwnedOnly => _collection?.OwnedOnly == true;

    public CardBrowser Browser { get; }
    public ObservableCollection<FixedSlotViewModel> Fixed { get; } = new();
    public ObservableCollection<ProposalViewModel> Proposals { get; } = new();
    public IReadOnlyList<EffortOption> EffortOptions { get; }

    public RelayCommand AddCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand RemoveProposalCommand { get; }
    public RelayCommand OpenCardCommand { get; }
    /// <summary>Demande l'ouverture de la fiche détaillée d'une carte (un clic sur son nom).</summary>
    public event Action<CardItem>? OpenCardRequested;
    public RelayCommand ClearCommand { get; }
    public RelayCommand GenerateCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand SaveCommand { get; }
    /// <summary>« Tester ce deck → » : sauvegarde la proposition si besoin, puis l'ouvre dans l'onglet Tester.</summary>
    public RelayCommand TestCommand { get; }
    /// <summary>Demande d'ouverture d'un deck sauvegardé dans l'onglet Tester.</summary>
    public event Action<Deck>? TestRequested;
    /// <summary>Vrai quand la colonne « Résultat » a des propositions à montrer.</summary>
    public bool HasProposals => Proposals.Count > 0;
    public RelayCommand OpenHistoryCommand { get; }
    public RelayCommand RemoveHistoryCommand { get; }
    public RelayCommand ClearHistoryCommand { get; }

    /// <summary>Dernières générations et derniers rapports, du plus récent au plus ancien.</summary>
    public ObservableCollection<HistoryItem> HistoryItems { get; } = new();
    public bool HasHistory => HistoryItems.Count > 0;
    public string HistoryTitle => _historyTotal == 0 ? "Historique (vide)" : $"Historique ({_historyTotal})";

    /// <summary>Explication courte, pour quelqu'un qui découvre l'onglet.</summary>
    public string HowItWorks =>
        "• Tu choisis 1 à 4 cartes que tu veux jouer. Le Cuisinier cherche les meilleures cartes et talents pour les compléter." +
        Environment.NewLine +
        "• Il note toutes les combinaisons de cartes d'après leurs liens avec la carte imposée et entre elles, " +
        "et propose les decks qui l'exploitent le mieux." +
        Environment.NewLine +
        "• Orientation élémentaire : choisis des éléments pour que les cartes ajoutées les exploitent (aucun choisi = cuisine par défaut)." +
        Environment.NewLine +
        "• {{Prends les propositions comme des idées à essayer}}.";

    public string FixedText => $"{Fixed.Count} / {Deck.MaxCards} carte{(Fixed.Count > 1 ? "s" : "")} imposée{(Fixed.Count > 1 ? "s" : "")}";
    public EffortOption SelectedEffort { get => _effort; set => Set(ref _effort, value); }

    public string Status { get => _status; private set => Set(ref _status, value); }
    /// <summary>Le seul message affiché dans la colonne « Générateur » : un refus, une annulation ou une erreur (le reste est silencieux).</summary>
    public string Problem { get => _problem; private set { if (Set(ref _problem, value)) Raise(nameof(HasProblem)); } }
    public bool HasProblem => _problem.Length > 0;
    private string _problem = "";
    private void Warn(string text) { Status = text; Problem = text; }
    public string Step { get => _step; private set => Set(ref _step, value); }
    /// <summary>Avancement de 0 à 100.</summary>
    public double Progress
    {
        get => _progress;
        private set { if (Set(ref _progress, value)) { Raise(nameof(CookStage)); Raise(nameof(CookPercent)); } }
    }

    /// <summary>Étape de la « cuisine » selon l'avancement : épluchage, découpe, cuisson, dressage (un quart chacune).</summary>
    public string CookStage => _progress < 25 ? "Épluchage des cartes"
        : _progress < 50 ? "Découpe des cartes"
        : _progress < 75 ? "Cuisson en cours"
        : "Dressage en cours";
    /// <summary>Les trois points qui apparaissent l'un après l'autre, en boucle (voir <see cref="_dotTimer"/>).</summary>
    public string CookDots => new string('.', _dots);
    public string CookPercent => $"{_progress:0} %";
    private int _dots;
    private Avalonia.Threading.DispatcherTimer? _dotTimer;

    private void StartDots()
    {
        _dots = 1; Raise(nameof(CookDots));
        _dotTimer ??= new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _dotTimer.Tick -= DotsTick; _dotTimer.Tick += DotsTick;
        _dotTimer.Start();
    }

    private void StopDots() => _dotTimer?.Stop();

    private void DotsTick(object? sender, EventArgs e)
    {
        _dots = _dots % 3 + 1;   // . puis .. puis ... puis on recommence
        Raise(nameof(CookDots));
    }
    /// <summary>Astuce affichée pendant l'attente d'une génération.</summary>
    public string Tip { get; private set; } = Tips.Any();
    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (!Set(ref _busy, value)) return;
            if (value) { Tip = Tips.Any(); Raise(nameof(Tip)); StartDots(); Views.StarField.Paused = true; } else { StopDots(); Views.StarField.Paused = false; }
            foreach (var c in new[] { AddCommand, GenerateCommand, CancelCommand, TestCommand, OpenHistoryCommand, ToggleExcludeModeCommand })
                c.RaiseCanExecuteChanged();
        }
    }

    // ----- Type de Cuisinier (04/12/2026, demande de l'utilisateur) : 0 = « Type 1 », sans l'oracle (tri par les liens entre
    // les cartes) ; 1 = « Type 2 », avec l'oracle (tri par la force estimée). Les deux finissent par la même course de duels.
    private int _cookType;
    public int CookType
    {
        get => _cookType;
        // Type 2 désactivé pour le moment (06/12/2026, demande de l'utilisateur) : le Type 1 est la cuisine principale.
        set { if (value is 0 && !IsBusy && Set(ref _cookType, value)) { ShowCurrentResult(); } }
    }

    // ----- Ingrédients écartés (04/12/2026, refonte du Cuisinier, étape 5 ; gardés entre les sessions depuis le 06/12/2026) :
    // le Cuisinier ne les prend pas dans ses decks. Avant le 06/12, pendant
    // la session seulement (non retenues à la fermeture) ; les talents ne s'écartent pas.
    /// <summary>Cartes que le Cuisinier ne doit pas utiliser.</summary>
    public ObservableCollection<CardItem> Excluded { get; } = [];
    public bool HasExcluded => Excluded.Count > 0;
    public string ExcludedText => Excluded.Count == 0 ? "" : $"{Excluded.Count} carte{(Excluded.Count > 1 ? "s" : "")} écartée{(Excluded.Count > 1 ? "s" : "")}";
    private bool _excludeMode;
    /// <summary>Vrai : un clic sur une carte de la liste l'écarte (ou la remet) au lieu de l'imposer.</summary>
    public bool ExcludeMode
    {
        get => _excludeMode;
        set { if (Set(ref _excludeMode, value)) Raise(nameof(ExcludeModeText)); }
    }
    public string ExcludeModeText => _excludeMode
        ? "Clique sur les cartes que le Cuisinier ne doit pas utiliser (un 2ᵉ clic la remet ; elles restent écartées d'une session à l'autre). Reclique sur le bouton pour finir."
        : "";
    public RelayCommand ToggleExcludeModeCommand { get; private set; } = null!;
    public RelayCommand ReinstateCommand { get; private set; } = null!;
    public RelayCommand ClearExcludedCommand { get; private set; } = null!;

    public RelayCommand ExcludeFromProposalCommand { get; private set; } = null!;
    private bool _excludingFromProposal;
    private void MarkExcludedChips()
    {
        foreach (var chip in Proposals.SelectMany(p => p.Chips))
            chip.IsExcluded = chip.Chip.Card is { } c && Excluded.Any(x => x.Card.Id == c.Card.Id);
    }

    private void InitExclusion()
    {
        ToggleExcludeModeCommand = new RelayCommand(_ => ExcludeMode = !ExcludeMode, _ => !IsBusy);
        ReinstateCommand = new RelayCommand(p => { if (p is CardItem c && !IsBusy) { Excluded.Remove(c); } });
        ClearExcludedCommand = new RelayCommand(_ => { if (!IsBusy) Excluded.Clear(); });
        ExcludeFromProposalCommand = new RelayCommand(p =>
        {
            if (IsBusy || p is not ProposalChip { Chip.Card: { } card }) return;
            _excludingFromProposal = true;
            try { ToggleExcluded(card); }
            finally { _excludingFromProposal = false; }
        });
        Proposals.CollectionChanged += (_, _) => MarkExcludedChips();
        Excluded.CollectionChanged += (_, _) =>
        {
            Raise(nameof(HasExcluded)); Raise(nameof(ExcludedText));
            // Écarter depuis une proposition garde les propositions à l'écran.
            if (!_excludingFromProposal) ShowCurrentResult();
            MarkExcludedChips();
            if (!_restoring) ExcludedChanged?.Invoke(Excluded.Select(c => c.Card.Id).ToList());
        };
    }

    /// <summary>Les ingrédients écartés ont changé (06/12/2026 : gardés entre les sessions, dans les réglages).</summary>
    public event Action<IReadOnlyList<string>>? ExcludedChanged;
    private bool _restoring;
    /// <summary>Remet les ingrédients écartés gardés de la dernière session (cartes inconnues ignorées).</summary>
    public void RestoreExcluded(IEnumerable<string> ids)
    {
        _restoring = true;
        try { foreach (var id in ids) if (_byId.TryGetValue(id, out var c) && !Excluded.Contains(c)) Excluded.Add(c); }
        finally { _restoring = false; }
    }

    /// <summary>Carte glissée sur la zone « Cartes écartées » : elle y est ajoutée (déjà écartée : rien ne change).</summary>
    public void Exclude(CardItem item)
    {
        if (!IsBusy && !Excluded.Contains(item)) ToggleExcluded(item);
    }

    private void ToggleExcluded(CardItem item)
    {
        if (Excluded.Contains(item)) { Excluded.Remove(item); return; }
        if (Fixed.Any(f => f.Card.Card.Id == item.Card.Id)) { Warn("Cette carte est imposée : retire-la des cartes imposées pour l'écarter."); return; }
        Problem = "";
        Excluded.Add(item);
    }

    // ----- Orientation élémentaire (06/12/2026, demande de l'utilisateur) : les cartes qui complètent le deck exploitent les
    // éléments choisis (utilisés ou générés par la carte), chacune au moins un et toutes ensemble tous ; les cartes imposées ne
    // comptent pas. Aucun choisi : cuisine par défaut. Le tri se fait dans le Cuisinier (WideCookSettings.Elements).
    /// <summary>Les 6 éléments à choisir (sans l'éther).</summary>
    public IReadOnlyList<ElementPick> ElementChoices { get; }
    private IReadOnlyList<string> ChosenElements => ElementChoices.Where(c => c.IsChecked).Select(c => c.Id).ToList();
    public string ElementsText => ChosenElements.Count == 0
        ? "Aucun élément choisi : cuisine par défaut."
        : "Les cartes qui complètent le deck exploiteront (utilisent ou génèrent) : "
          + string.Join(", ", ElementChoices.Where(c => c.IsChecked).Select(c => c.Label))
          + ". Les cartes qui apportent des bonus sans rapport avec les éléments (critique, précision, protection…) restent permises ; le reste de la cuisine ne change pas.";
    public RelayCommand SelectAllElementsCommand { get; }
    public RelayCommand ClearElementsCommand { get; }
    private void ElementsChanged()
    {
        Raise(nameof(ElementsText));
        ShowCurrentResult();
    }
    private void SetAllElements(bool on)
    {
        foreach (var c in ElementChoices) c.SetSilently(on);
        ElementsChanged();
    }

    /// <summary>Cartes permises au Cuisinier : la collection (ou toutes les cartes, tous talents), moins les cartes écartées
    /// (les cartes imposées restent toujours permises). Null : aucune limite.</summary>
    private IReadOnlyDictionary<string, int>? AllowedCards(IReadOnlyDictionary<string, int>? owned)
    {
        if (Excluded.Count == 0) return owned;
        var map = owned is not null ? new Dictionary<string, int>(owned)
            : _byId.Keys.ToDictionary(id => id, _ => 99);   // toutes les cartes, tous leurs talents
        var imposed = Fixed.Select(f => f.Card.Card.Id).ToHashSet();
        foreach (var c in Excluded) if (!imposed.Contains(c.Card.Id)) map.Remove(c.Card.Id);
        return map;
    }

    private void AddSelected()
    {
        var item = Browser.Selected;
        if (item is null) { Warn("Choisis d'abord une carte dans la liste."); return; }
        if (ExcludeMode) { ToggleExcluded(item); return; }
        if (Excluded.Contains(item)) Excluded.Remove(item);   // imposer une carte écartée la remet
        if (Fixed.Count >= Deck.MaxCards) { Warn($"La sélection contient déjà {Deck.MaxCards} cartes."); return; }
        if (Fixed.Any(f => f.Card.Card.Id == item.Card.Id)) { Warn("Cette carte est déjà choisie."); return; }
        Problem = "";
        Fixed.Add(new FixedSlotViewModel(item, _kb, OwnedOnly ? _collection!.AllowedTalents(item) : null));
        Refresh();
    }

    private void Refresh()
    {
        Raise(nameof(FixedText));
        GenerateCommand.RaiseCanExecuteChanged();
        ShowCurrentResult();
        Status = Fixed.Count == 0 ? "Choisis 1 à 4 cartes, puis lance la génération."
            : Fixed.Count == Deck.MaxCards ? "4 cartes imposées : le Cuisinier choisira les talents et l'ordre."
            : Fixed.Count == 1 && !OwnedOnly && _coordinator.Opponents == OpponentSource.Synthetic && _coordinator.Synthetic.OneCard is not null
                ? "Le Cuisinier complétera avec 3 cartes. Avec le talent au choix (réglage rapide ou normal), les propositions sont " +
                  "immédiates : elles ont été calculées à l'avance."
            : $"Le Cuisinier complétera avec {Deck.MaxCards - Fixed.Count} carte(s).";
    }

    public async Task GenerateAsync()
    {
        if (IsBusy || Fixed.Count == 0) return;
        var owned = _collection?.OwnedMap;
        if (owned is not null && owned.Count < Deck.MaxCards)
        {
            Warn($"Il faut au moins {Deck.MaxCards} cartes possédées pour cuisiner un deck (tu en as {owned.Count}). Importe tes cartes (« Importer ») ou passe sur « Toutes les cartes et talents ».");
            return;
        }
        owned = AllowedCards(owned);
        if (owned is not null && owned.Count < Deck.MaxCards)
        {
            Warn($"Trop de cartes écartées : il en faut au moins {Deck.MaxCards} permises pour cuisiner un deck.");
            return;
        }
        ExcludeMode = false;
        var scope = CurrentScope();
        var selection = Fixed.Select(f => new FixedCard(f.Card.Card.Id, f.Talent.Id)).ToList();
        var asSlots = selection.Select(f => new DuelSlot(f.CardId, f.TalentId)).ToList();
        Problem = "";
        SelectedResultTab = 0;
        // Même demande déjà calculée : on la reprend en mémoire, sans attendre (les moteurs sont reproductibles).
        if (_history?.FindGeneration(asSlots, SelectedEffort.Value, scope) is { Proposals: { Count: > 0 } kept } hit)
        {
            ShowProposals(kept, asSlots);
            Status = $"Résultat retrouvé en mémoire (calculé {HistoryText.When(hit.CreatedUtc)}) : aucun nouveau calcul. " + NoteExplanation();
            return;
        }
        var effort = SelectedEffort.Value;
        var withOracle = _cookType == 1;
        var elements = ChosenElements;
        await Run("Cuisine", async (cancel, progress) =>
        {
            _coordinator.CookWithOracle = withOracle;
            _coordinator.CookElements = elements.Count > 0 ? elements : null;
            var decks = await _coordinator.GenerateAsync(selection, effort, Seed(), cancel, progress, owned);
            ShowProposals(decks, asSlots, newBatch: true);
            if (decks.Count > 0 && decks[0].Precomputed && !decks[0].Measured)
            {
                // Propositions pré-calculées par le Studio : elles s'affichent tout de suite, puis leur note est mesurée comme
                // celle de la fiche (D-074) en quelques secondes, et gardée en mémoire pour la prochaine fois.
                Status = $"{decks.Count} proposition(s) calculée(s) à l'avance par le Studio. Classement des propositions…";
                Step = "Classement des propositions…";
                decks = await _coordinator.MeasureNotesAsync(decks, Seed(), cancel, progress);
                ShowProposals(decks, asSlots, newBatch: false);   // même lot : les notes mesurées remplacent les provisoires
            }
            if (decks.Count == 0) Problem = "Aucune proposition.";
            Status = decks.Count == 0 ? "Aucune proposition."
                : $"{decks.Count} proposition(s){(decks[0].Precomputed ? ", calculées à l'avance par le Studio" : "")}. " + NoteExplanation();
            if (decks.Count > 0) _history?.AddGeneration(asSlots, effort, GenerationLabel(asSlots, effort), decks, scope);
        });
    }

    // Le Résultat montre une seule cuisine (celle des ingrédients sélectionnés) ; les autres sont dans l'Historique.

    private static string DeckKey(GeneratedDeck d) => string.Join("|", d.Deck.Select(s => s.CardId + ":" + s.TalentId).OrderBy(x => x, StringComparer.Ordinal));

    /// <param name="newBatch">Gardé pour compatibilité : la liste est toujours remplacée par cette cuisine (numérotée de 1 à n).</param>
    private void ShowProposals(IReadOnlyList<GeneratedDeck> decks, IReadOnlyList<DuelSlot> source, bool newBatch = true)
    {
        Proposals.Clear();
        var chips = source.Where(x => _byId.ContainsKey(x.CardId))
            .Select(x => { var c = _byId[x.CardId]; return new SourceCard(c, x.TalentId is null ? c.Name : $"{c.Name} · {_kb.TalentName(x.TalentId)}"); }).ToList();
        var seen = new HashSet<string>();
        var rank = 0;
        foreach (var d in decks)
            if (seen.Add(DeckKey(d))) Proposals.Add(new ProposalViewModel(++rank, d, d.Deck.Select(Describe).ToList(), chips));
    }

    private void RemoveProposal(ProposalViewModel p) => Proposals.Remove(p);

    private string NoteExplanation() => _cookType == 0
        ? "Classées de la meilleure synergie avec ta carte à la moins bonne (sans duels)."
        : DeckNote.Explanation(_coordinator.Synthetic.Meta.Count, _coordinator.Opponents == OpponentSource.Synthetic);

    private string GenerationLabel(IReadOnlyList<DuelSlot> slots, Effort effort) =>
        string.Join(" + ", slots.Select(s => _byId.TryGetValue(s.CardId, out var c) ? c.Name : s.CardId)) + " · " + EffortName(effort);

    private static string EffortName(Effort e) => e switch { Effort.Rapide => "rapide", Effort.Precis => "précis", _ => "normal" };

    // ----- Historique -----
    private string _historySearch = "";
    /// <summary>Recherche dans l'historique : le nom d'une carte (ingrédient, carte écartée ou carte d'une proposition).</summary>
    public string HistorySearch
    {
        get => _historySearch;
        set { if (Set(ref _historySearch, value ?? "") && _history is not null) RefreshHistory(); }
    }
    public bool HistoryEmptyBySearch => HasHistory is false && _historyTotal > 0;
    private int _historyTotal;

    /// <summary>La liste d'ids derrière « |nom: » dans la clé d'une cuisine (vide si absente) : orientation et cartes écartées y sont inscrites.</summary>
    private static IEnumerable<string> KeyList(string key, string name)
    {
        var tag = "|" + name + ":";
        var i = key.IndexOf(tag, StringComparison.Ordinal);
        if (i < 0) return [];
        var start = i + tag.Length;
        var end = key.IndexOf('|', start);
        var list = end < 0 ? key[start..] : key[start..end];
        return list.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    private string CardName(string id) => _byId.TryGetValue(id, out var c) ? c.Name : id;

    private void RefreshHistory()
    {
        HistoryItems.Clear();
        var all = _history!.Entries.Where(e => e.Kind == HistoryKind.Generation).ToList();   // les rapports et les confrontations sont dans l'onglet Tester
        _historyTotal = all.Count;
        foreach (var e in all)
        {
            var title = string.Join(" + ", e.Slots.Select(s => CardName(s.CardId)));
            var elements = string.Join(", ", KeyList(e.Key, "elements").Select(id => _kb.ElementName(id)));
            var excludedIds = KeyList(e.Key, "ecartees").ToList();
            var excluded = string.Join(", ", excludedIds.Select(CardName));
            var subtitle = HistoryText.When(e.CreatedUtc)
                + (e.Key.Contains("|own:", StringComparison.Ordinal) && !e.Key.Contains("|own:|", StringComparison.Ordinal) && !e.Key.EndsWith("|own:", StringComparison.Ordinal)
                    ? " · cartes possédées" : " · toutes les cartes");
            var names = e.Slots.Select(s => s.CardId).Concat(excludedIds).Concat(e.Proposals?.SelectMany(p => p.Deck.Select(s => s.CardId)) ?? []).Distinct().Select(CardName);
            var haystack = TextSearch.Normalize(string.Join(" ", names));
            if (!TextSearch.ContainsAllWords(haystack, _historySearch)) continue;
            HistoryItems.Add(new HistoryItem(e, title, subtitle, elements, excluded, haystack));
        }
        Raise(nameof(HasHistory)); Raise(nameof(HistoryTitle)); Raise(nameof(HistoryEmptyBySearch)); Raise(nameof(HistoryEmptyText));
        ClearHistoryCommand.RaiseCanExecuteChanged();
    }
    public string HistoryEmptyText => _historyTotal == 0 ? "Aucune cuisine pour l'instant." : "Aucune cuisine ne contient cette carte.";

    private void OpenHistory(HistoryEntry e)
    {
        if (IsBusy) return;
        if (e.Kind == HistoryKind.Generation && e.Proposals is { } props)
        {
            Fixed.Clear();
            foreach (var slot in e.Slots)
                if (_byId.TryGetValue(slot.CardId, out var card))
                {
                    var f = new FixedSlotViewModel(card, _kb);
                    f.Talent = f.TalentOptions.FirstOrDefault(o => o.Id == slot.TalentId) ?? f.TalentOptions[0];
                    Fixed.Add(f);
                }
            if (Enum.TryParse<Effort>(e.Effort, out var effort)) SelectedEffort = EffortOptions.First(o => o.Value == effort);
            Refresh();
            ShowProposals(props, e.Slots);
            SelectedResultTab = 0;
            Status = $"Cuisine rouverte depuis l'historique (calculée {HistoryText.When(e.CreatedUtc)}). " + NoteExplanation();
        }
    }

    /// <summary>Lance un calcul : avancement, annulation, erreurs. Le corps reprend sur le fil de l'interface.</summary>
    private async Task Run(string what, Func<CancellationToken, IProgress<WorkProgress>, Task> body)
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Progress = 0; Step = "Préparation…";
        Problem = "";
        Status = $"{what} en cours… (tu peux annuler)";
        try { using (CalcLimit.Apply()) await body(_cts.Token, new Throttled(this)); }
        catch (OperationCanceledException) { Warn($"{what} annulée."); }
        catch (Exception e) { Warn($"{what} impossible : {e.Message}"); }
        finally
        {
            IsBusy = false;
            Step = ""; Progress = 0;
            _cts.Dispose(); _cts = null;
        }
    }

    private Deck? Save(ProposalViewModel p)
    {
        if (p.Saved) return p.SavedDeck;
        var names = p.Deck.Deck.Select(s => _byId.TryGetValue(s.CardId, out var c) ? c.Name : s.CardId);
        var deck = new Deck
        {
            Name = DeckNames.MakeUnique(_library.Decks, string.Join(", ", names), Guid.Empty),
            Origin = DeckOrigin.Generated,
            GameVersion = _kb.Manifest.GameVersion,
            Slots = p.Deck.Deck.Select(s => new DeckSlot(s.CardId, s.TalentId)).ToList(),
        };
        _library.Save(deck);
        p.Saved = true;
        p.SavedDeck = deck;
        Status = $"« {deck.Name} » sauvegardé : il apparaît dans le Deck builder et le Drafter.";
        return deck;
    }

    private void TestProposal(ProposalViewModel p)
    {
        if (Save(p) is { } deck) TestRequested?.Invoke(deck);
    }

    private string Describe(DuelSlot s)
    {
        var name = _byId.TryGetValue(s.CardId, out var c) ? c.Name : s.CardId;
        var imposed = Fixed.Any(f => f.Card.Card.Id == s.CardId) ? " (imposée)" : "";
        return s.TalentId is null ? $"{name}{imposed} — aucun talent" : $"{name}{imposed} — {_kb.TalentName(s.TalentId)}";
    }


    /// <summary>Même graine à chaque fois : même sélection = mêmes propositions (reproductible).</summary>
    private static ulong Seed() => Coordinator.AppSeed;

    /// <summary>Avancement reçu des fils de calcul (très souvent) : transmis à l'interface au plus tous les 0,5 %.</summary>
    private sealed class Throttled(GeneratorViewModel vm) : IProgress<WorkProgress>
    {
        private readonly object _lock = new();
        private double _last = -1;
        private string _step = "";
        public void Report(WorkProgress value)
        {
            lock (_lock)
            {
                if (value.Step == _step && value.Fraction - _last < 0.005) return;
                _last = value.Fraction; _step = value.Step;
            }
            vm._post(() => { if (vm.IsBusy) { vm.Progress = 100 * value.Fraction; vm.Step = value.Step; } });
        }
    }
}

/// <summary>Un élément de l'orientation élémentaire du Générateur : un clic le choisit ou le retire (logo en couleur s'il est choisi).</summary>
public sealed class ElementPick : ViewModelBase
{
    private bool _checked;
    private readonly Action _changed;
    public ElementPick(string id, string label, Avalonia.Media.Imaging.Bitmap? icon, Action changed)
    {
        Id = id; Label = label; Icon = icon; IconGray = Icons.Gray(icon); _changed = changed;
        ToggleCommand = new RelayCommand(_ => { SetSilently(!_checked); _changed(); });
    }
    public string Id { get; }
    public string Label { get; }
    public Avalonia.Media.Imaging.Bitmap? Icon { get; }
    public Avalonia.Media.Imaging.Bitmap? IconGray { get; }
    public bool IsChecked => _checked;
    public Avalonia.Media.Imaging.Bitmap? ShownIcon => _checked || IconGray is null ? Icon : IconGray;
    public string Tip => Label + (_checked ? " (choisi)" : "");
    public System.Windows.Input.ICommand ToggleCommand { get; }
    internal void SetSilently(bool value)
    {
        _checked = value;
        Raise(nameof(IsChecked)); Raise(nameof(ShownIcon)); Raise(nameof(Tip));
    }
}
