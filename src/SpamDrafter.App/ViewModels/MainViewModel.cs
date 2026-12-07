using SpamDrafter.Core.DataPackages;
using SpamDrafter.Core.Decks;
using SpamDrafter.Core.Knowledge;
using SpamDrafter.Core.Settings;

namespace SpamDrafter.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    public MainViewModel()
    {
        // SPAMDRAFTER_SETTINGS : autre fichier de réglages (essais, sans toucher à ceux du joueur).
        SettingsPath = Environment.GetEnvironmentVariable("SPAMDRAFTER_SETTINGS") is { Length: > 0 } sp ? sp : AppSettings.DefaultPath;
        var firstRun = !File.Exists(SettingsPath);
        Settings = AppSettings.Load(SettingsPath);
        SpamDrafter.App.Views.PanelLayout.Settings = Settings;
        SpamDrafter.App.Views.PanelLayout.Save = () => Settings.TrySave(SettingsPath);
        SpamDrafter.App.Views.TileScales.Settings = Settings;   // taille des cartes réglée au curseur, par endroit
        SpamDrafter.App.Views.TileScales.Save = () => Settings.TrySave(SettingsPath);
        Settings.OwnedOnly = true;   // phase 15 : on démarre TOUJOURS en mode « possédés » (le choix n'est pas retenu)
        Sounds.Enabled = Settings.SoundsEnabled; Sounds.Volume = Settings.SoundVolume;
        SpamDrafter.App.Views.Motion.Reduce = Settings.ReduceAnimations;
        SpamDrafter.App.Views.CardFrameStyle.Set(Settings.CardFrame);
        SpamDrafter.App.Views.StarSettings.Set(Settings.StarCount, Settings.StarSize, Settings.StarSpeed, Settings.StarColor);
        ApplyTheme();
        // Données du jeu installées (paquet séparé, lot B) : on retire d'abord les anciennes révisions.
        var store = new DataStore(DataStore.DefaultRoot);
        store.CleanUp();
        Updater = new UpdaterViewModel(store);
        _ = Updater.CheckAsync();   // en arrière-plan ; ne bloque pas l'ouverture
        try
        {
            var installed = store.FindActive();
            var dir = FindKnowledgeDirectory() ?? installed?.Directory
                ?? throw new DirectoryNotFoundException(
                    "Les données du jeu (textes, illustrations) ne sont pas encore installées. " +
                    (Updater.IsInstalled ? "SpamDrafter les télécharge (progression en haut à droite) ; clique ensuite sur « Redémarrer pour mettre à jour ». " : "") +
                    "Sans connexion : clique sur « Importer des données… » et choisis un fichier « SpamDrafter-donnees-<version>-r<N>.zip », " +
                    "puis sur « Redémarrer pour mettre à jour ».");
            var kb = KnowledgeBase.Load(dir);
            MusicTracks = MusicCatalog.Load(dir);
            ApplyMusic();
            var items = kb.Cards.Select(c => new CardItem(c, kb)).ToList();
            DeckChipsConverter.Register(kb, items);
            // Affichage par défaut choisi pour chaque carte (carte de base ou skin alternatif), retenu d'une fois sur l'autre.
            foreach (var item in items)
            {
                if (Settings.CardSkins.TryGetValue(item.Card.Id, out var skin)) item.SelectedSkinId = skin;
                item.SkinChanged += changed =>
                {
                    if (changed.SelectedSkinId is { } id) Settings.CardSkins[changed.Card.Id] = id; else Settings.CardSkins.Remove(changed.Card.Id);
                    Settings.TrySave(SettingsPath);
                };
            }
            // SPAMDRAFTER_DECKS : autre dossier de decks (essais, sans toucher aux decks du joueur).
            var decksDir = Environment.GetEnvironmentVariable("SPAMDRAFTER_DECKS") is { Length: > 0 } custom ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpamDrafter", "decks");

            var decks = new DeckLibrary(new DeckStore(decksDir));
            // Phase 15 : la collection du joueur (cartes et talents possédés dans le jeu officiel) et l'interrupteur qui filtre les listes.
            Collection = new CollectionViewModel(kb, items, PlayerCollectionPath, Settings, () => Settings.TrySave(SettingsPath));
            Collection.Start();
            _browsers["library"] = new CardBrowser(items, kb);
            _browsers["builder"] = new CardBrowser(items, kb);
            _browsers["drafter"] = new CardBrowser(items, kb);
            _browsers["generator"] = new CardBrowser(items, kb);
            foreach (var (name, b) in _browsers) { b.ApplyFilters(Settings.Browsers.GetValueOrDefault(name)); b.Collection = Collection; }
            Library = new LibraryViewModel(_browsers["library"], kb, decks, items) { Collection = Collection };
            var talentsTab = new TalentsViewModel(kb, items) { Collection = Collection };
            DeckDecor.Settings = Settings;   // couleurs et emojis des decks, lus par l'onglet « Decks » dès sa construction
            DecksTab = new DecksTabViewModel(decks, kb, items, Settings, () => Settings.TrySave(SettingsPath), NoteOf);
            LibraryTabs = new LibraryTabsViewModel(Library, talentsTab, new ToxViewModel(kb, items), new ArtistsViewModel(kb, items), DecksTab);
            LibraryTabs.SelectRandomRows();
            foreach (var item in items) item.PreloadThumbnail();   // miniatures décodées en arrière-plan dès le démarrage
            QuickDetail = new LibraryViewModel(new CardBrowser(items, kb), kb, decks, items) { Collection = Collection };
            LibraryTabs.CardOpener = OpenCardDetail;   // un clic sur une carte dans Talents, Tox, Artistes ou une astuce ouvre la même fiche que le clic droit
            DeckBuilder = new DeckBuilderViewModel(_browsers["builder"], items, kb, decks);
            DeckBuilder.Collection = Collection;
            DeckBuilder.ApplySettings(Settings);
            DeckBuilder.SettingsChanged += () => Settings.TrySave(SettingsPath);
            DeckBuilder.ValidationFailed += () => Sounds.Play(SoundKind.Error);
            // Onglet Challenges : la roue, ses pré-sets, et l'éditeur de deck restreint (Deck Builder).
            Challenges = new ChallengesViewModel(SpamDrafter.Core.Challenges.ChallengeBook.DefaultPath(SettingsPath));
            Challenges.OpenEditor += def => { DeckBuilder.StartChallenge(def); SelectedTab = 1; };
            // Onglet Jeux (phase 16) : jeux quotidiens (énigme du jour…) ; parties enregistrées dans daily.json.
            var dailyPath = SpamDrafter.Core.Games.DailyBook.DefaultPath(SettingsPath);
            var dailyBook = SpamDrafter.Core.Games.DailyBook.Load(dailyPath);
            var historyPath = SpamDrafter.Core.Games.DailyHistory.DefaultPath(SettingsPath);
            var dailyHistory = SpamDrafter.Core.Games.DailyHistory.Load(historyPath);
            GameHistoryViewModel HistoryOf(string game) => new(game, dailyHistory, historyPath, items);
            Games = new GamesViewModel(new RiddleViewModel(kb, items, dir, dailyBook, dailyPath, HistoryOf(SpamDrafter.Core.Games.RiddleGame.GameId)),
                new DetailViewModel(kb, items, dailyBook, dailyPath, HistoryOf(SpamDrafter.Core.Games.DetailGame.GameId)),
                new QuizViewModel(dir, items, dailyBook, dailyPath, HistoryOf(SpamDrafter.Core.Games.QuizGame.GameId)),
                new RngViewModel(kb, items, dir, dailyBook, dailyPath, SpamDrafter.Core.Games.RngHistory.Load(SpamDrafter.Core.Games.RngHistory.DefaultPath(SettingsPath)), SpamDrafter.Core.Games.RngHistory.DefaultPath(SettingsPath), deferLoad: true) { Animate = !Settings.ReduceAnimations });
            Games.Quiz.LockChanged += () => Raise(nameof(NavLocked));
            Drafter = new DrafterViewModel(_browsers["drafter"], items, kb, decks, DeckBuilder) { Collection = Collection };
            // « Quoi de neuf » (lot E) : bandeau quand les données passent à une autre version de SPAM.
            WhatsNew = new WhatsNewViewModel(kb, Settings, () => Settings.TrySave(SettingsPath), () => DeckBuilder.ImpactedDeckCount);
            WhatsNew.ShowImpactedRequested += () => { DeckBuilder.ImpactedOnly = true; SelectedTab = 1; };
            decks.Changed += (_, _) => { if (WhatsNew.IsVisible) WhatsNew.Refresh(); };
            Drafter.OpenRequested += deck => { DeckBuilder.RequestOpen(deck); SelectedTab = 1; };
            DecksTab.OpenRequested += deck => { DeckBuilder.RequestOpen(deck); SelectedTab = 1; };
            DecksTab.RateRequested += deck => { if (Tester is not null && Tester.Select(deck)) SelectedTab = 5; };
            QuickDetail.OpenDeckRequested += deck => { QuickDetail.CloseOverlayCommand.Execute(null); DeckBuilder.RequestOpen(deck); SelectedTab = 1; };
            Library.OpenDeckRequested += deck => { DeckBuilder.RequestOpen(deck); SelectedTab = 1; };
            try
            {
                // Le simulateur lit la même base ; s'il échoue, seul l'onglet Génération est indisponible.
                var sim = SpamDrafter.Simulator.Data.SimKnowledge.Load(dir);
                // Éléments d'un deck (onglet « Decks ») : ceux dont le niveau sert à une carte (un « élément aléatoire » les compte tous)
                // ET que le deck produit vraiment ; jamais l'élément du cadre.
                if (DecksTab is { } decksTab)
                {
                    var allElements = kb.Elements.Where(e => e.Id != "divine").Select(e => e.Id).ToList();   // l'éther n'est pas listé
                    decksTab.ElementsOf = deck =>
                    {
                        var sheets = deck.Slots.Select(sl => SpamDrafter.Engines.Profiles.CardSheet.Of(sim, sl.CardId, sl.TalentId)).ToList();
                        var wanted = sheets.SelectMany(sh => sh.LevelsUsed.Concat(sh.LevelWeight.Keys)).ToHashSet();
                        if (wanted.Contains("*")) wanted.UnionWith(allElements);
                        return allElements.Where(el => wanted.Contains(el) && sheets.Any(sh => sh.ProducedLevels(el) > 0 || sh.Generates.GetValueOrDefault("*") > 0 || sh.GenerationGrowth.GetValueOrDefault("*") > 0 || sh.ExtraLevelsAll > 0 || sh.OwnTox.Keys.Any(t => t.StartsWith("Metamorph", StringComparison.Ordinal)))).ToHashSet();
                    };
                    decksTab.TraitsOf = deck =>
                    {
                        var sheets = deck.Slots.Select(sl => SpamDrafter.Engines.Profiles.CardSheet.Of(sim, sl.CardId, sl.TalentId)).ToList();
                        // Précision : une carte rate des coups ET une carte (ou plus) retire des ratés. Critiques : une carte profite des critiques
                        // (dégâts critiques > 2 ou effet en cas de critique) ET une carte apporte de la chance de critique.
                        return new DeckTraits(sheets.Any(s => s.MissChance > 0) && sheets.Any(s => s.GivesAccuracy > 0),
                            sheets.Any(s => s.CritRatio > 2 || s.EffectOnCrit) && sheets.Any(s => s.GivesCrit > 0));
                    };
                }
                // Méta synthétique et pré-calcul livrés avec les données (phase 9, lot D, D-054).
                var coordinator = new SpamDrafter.Engines.Coordinator(sim, SpamDrafter.Engines.SyntheticData.Load(dir, sim));
                // Mémoire et historique des générations : à côté des réglages, valables pour ce contexte (version, méta, poids, moteurs).
                var history = new SpamDrafter.Engines.History.GenerationHistory(
                    Path.Combine(Path.GetDirectoryName(SettingsPath)!, "history.json"), coordinator.CacheContext);
                _noteHistory = history;   // l'onglet « Decks » de la Bibliothèque y lit les notes déjà mesurées
                Generator = new GeneratorViewModel(_browsers["generator"], items, kb, coordinator, decks, history: history) { Collection = Collection };
                Generator.RestoreExcluded(Settings.CookExcluded);   // ingrédients écartés gardés entre les sessions (06/12/2026)
                Generator.ExcludedChanged += ids => { Settings.CookExcluded = ids.ToList(); Settings.TrySave(SettingsPath); };
                _ = coordinator.WarmUpAsync();   // classement de référence des fiches, préparé en arrière-plan
                // Onglet Tester (phase 14) : mêmes decks, recherche et filtres que le Deck builder.
                Tester = new TesterViewModel(decks, DeckBuilder, coordinator, history);
                Tester.OpenRequested += deck => { DeckBuilder.RequestOpen(deck); SelectedTab = 1; };
                Generator.TestRequested += deck => { if (Tester.Select(deck)) SelectedTab = 5; };
                Generator.OpenCardRequested += OpenCardDetail;   // un clic sur le nom d'une carte imposée ouvre sa fiche   // « Tester ce deck → » du Générateur
            }
            catch (Exception e)
            {
                GeneratorError = "Cuisine indisponible : " + e.Message;
            }
            var revision = installed is { } i && i.Directory == dir ? $" · données révision {i.Manifest.Revision}" : "";
            Header = $"SPAM {kb.Manifest.GameVersion} · {kb.Cards.Count} cartes{revision}";
            Home = new HomeViewModel(kb, items, decks, deck => { DeckBuilder.RequestOpen(deck); SelectedTab = 1; }, card => OpenCardDetail(card));
            Home.OpenBuilder = () => SelectedTab = 1;
            Home.DeckFilter = Collection.ShowsDeck;   // le deck proposé est un deck visible dans « Mes decks »
            Home.OwnedMode = () => Collection.OwnedOnly;
            Home.NoCards = () => Collection.OwnedOnly && Collection.Data.IsEmpty;
            Home.OpenImport = () => Collection.OpenCommand.Execute(null);
            Collection.Changed += Home.Refresh;
            Home.Refresh();
            // Nom de l'illustrateur cliqué dans une fiche : l'artiste s'ouvre dans la Bibliothèque (la fiche rapide d'un autre onglet est fermée).
            Library.OpenArtistRequested += id => { LibraryTabs.ShowArtist(id); SelectedTab = 0; };
            Home.OpenArtistRequested += id => { LibraryTabs.ShowArtist(id); SelectedTab = 0; };
            QuickDetail.OpenArtistRequested += id => { QuickDetail.CloseOverlayCommand.Execute(null); LibraryTabs.ShowArtist(id); SelectedTab = 0; };
            // Noms colorés de l'astuce : carte, talent et Tox ouvrent leur fiche ; une compétence ouvre la première carte qui l'a (c'est là qu'elle est décrite).
            Home.OpenTipTarget = seg =>
            {
                switch (seg.Kind)
                {
                    case TipKind.Card: if (items.FirstOrDefault(i => i.Card.Id == seg.Id) is { } c) LibraryTabs.ShowCard(c); break;
                    case TipKind.Ability: if (items.FirstOrDefault(i => i.Card.Abilities.Contains(seg.Id!)) is { } a) LibraryTabs.ShowCard(a); break;
                    case TipKind.Talent: LibraryTabs.ShowTalent(seg.Id!); break;
                    case TipKind.Tox: LibraryTabs.ShowTox(seg.Id!); break;
                }
                SelectedTab = 0;
            };
            // Thème « selon la carte choisie » : la couleur suit l'élément de la carte ouverte dans la Bibliothèque.
            _lastWorkTab = Settings.SelectedTab is >= 0 and <= 7 && Settings.SelectedTab != 4 && (Settings.SelectedTab != 3 || HasGenerator) && (Settings.SelectedTab != 5 || HasTester) ? Settings.SelectedTab : 0;
            // Sons : sauvegarde d'un deck, fin d'une génération.
            decks.Changed += (_, _) => { if (_ready) Sounds.Play(SoundKind.Success); };
            if (Generator is { } gen)
                gen.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GeneratorViewModel.IsBusy) && !gen.IsBusy && _ready) Sounds.Play(SoundKind.Success); };
            _ready = true;
            // Toujours l'accueil au démarrage ; le travail en cours n'est pas perdu : « Reprendre là où j'en étais » ramène à l'onglet d'avant.
            SelectedTab = 4;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            LoadError = e.Message;
            Header = "Erreur de chargement";
        }
    }

    private readonly Dictionary<string, CardBrowser> _browsers = new();
    private string PlayerCollectionPath => SpamDrafter.Core.Collection.PlayerCollection.DefaultPath(SettingsPath);
    /// <summary>Collection du joueur et interrupteur « Cartes et talents possédés / Toutes les cartes et talents » (phase 15).</summary>
    public CollectionViewModel? Collection { get; private set; }
    private bool _ready;
    private int _lastWorkTab;

    /// <summary>Applique le thème de couleur choisi (un ancien réglage « selon la carte » retombe sur le thème par défaut).</summary>
    private void ApplyTheme()
    {
        var theme = Settings.ElementTheme;
        SpamDrafter.App.Views.ThemeManager.Apply(theme, Settings.HighContrast);
    }

    // ----- Thème par élément, étoiles et accessibilité (réglages) -----
    public IReadOnlyList<string> ThemeOptions { get; } = SpamDrafter.App.Views.ThemeManager.Options.Select(o => o.Label).ToList();
    public int ThemeIndex
    {
        get => Math.Max(0, SpamDrafter.App.Views.ThemeManager.Options.ToList().FindIndex(o => o.Id == Settings.ElementTheme));
        set { Settings.ElementTheme = SpamDrafter.App.Views.ThemeManager.Options[Math.Clamp(value, 0, SpamDrafter.App.Views.ThemeManager.Options.Count - 1)].Id; Raise(nameof(ThemeIndex)); ApplyTheme(); Settings.TrySave(SettingsPath); }
    }
    public bool HighContrast
    {
        get => Settings.HighContrast;
        set { Settings.HighContrast = value; Raise(nameof(HighContrast)); ApplyTheme(); Settings.TrySave(SettingsPath); }
    }
    public IReadOnlyList<string> UiScaleOptions { get; } = new[] { "100 %", "115 %", "130 %" };
    private static readonly double[] UiScales = { 1, 1.15, 1.3 };
    public int UiScaleIndex
    {
        get => Math.Max(0, Array.FindIndex(UiScales, s => Math.Abs(s - Settings.UiScale) < 0.01));
        set { Settings.UiScale = UiScales[Math.Clamp(value, 0, 2)]; Raise(nameof(UiScaleIndex)); Raise(nameof(UiTransform)); Settings.TrySave(SettingsPath); }
    }
    /// <summary>Zoom de l'interface (accessibilité : taille du texte et des commandes).</summary>
    public Avalonia.Media.ITransform UiTransform => new Avalonia.Media.ScaleTransform(Settings.UiScale, Settings.UiScale);

    private void UpdateStars()
    {
        SpamDrafter.App.Views.StarSettings.Set(Settings.StarCount, Settings.StarSize, Settings.StarSpeed, Settings.StarColor);
        Settings.TrySave(SettingsPath);
        Raise(nameof(ParticlesModified));
    }

    /// <summary>Vrai si un réglage des particules n'est pas celui par défaut : le bouton « Réglages par défaut » n'apparaît alors seulement.</summary>
    public bool ParticlesModified
    {
        get
        {
            var d = new SpamDrafter.Core.Settings.AppSettings();
            return Settings.StarCount != d.StarCount || Math.Abs(Settings.StarSize - d.StarSize) > 0.01
                || Math.Abs(Settings.StarSpeed - d.StarSpeed) > 0.01 || !string.Equals(Settings.StarColor, d.StarColor, StringComparison.OrdinalIgnoreCase);
        }
    }

    private RelayCommand? _resetParticles;
    public RelayCommand ResetParticlesCommand => _resetParticles ??= new RelayCommand(_ =>
    {
        var d = new SpamDrafter.Core.Settings.AppSettings();
        Settings.StarCount = d.StarCount; Settings.StarSize = d.StarSize; Settings.StarSpeed = d.StarSpeed; Settings.StarColor = d.StarColor;
        foreach (var n in new[] { nameof(StarCount), nameof(StarSize), nameof(StarSpeed), nameof(StarColorIndex) }) Raise(n);
        UpdateStars();
    });
    public double StarSpeed { get => Settings.StarSpeed; set { Settings.StarSpeed = Math.Round(value, 1); Raise(nameof(StarSpeed)); UpdateStars(); } }
    public double StarCount { get => Settings.StarCount; set { Settings.StarCount = (int)Math.Round(value); Raise(nameof(StarCount)); UpdateStars(); } }
    public double StarSize { get => Settings.StarSize; set { Settings.StarSize = Math.Round(value, 1); Raise(nameof(StarSize)); UpdateStars(); } }
    public IReadOnlyList<string> StarColorOptions { get; } = new[] { "Selon le thème", "Blanc", "Jaune", "Bleu", "Rose", "Vert" };
    // « auto » : chaque thème garde ses couleurs propres (pluie bleue, braises orange…) ; une autre couleur teinte les particules de TOUS les thèmes.
    private static readonly string[] StarColors = { "auto", "#FFFFFD", "#FFC93C", "#8FB8FF", "#FF9ED8", "#9BF0B5" };
    public int StarColorIndex
    {
        get => Math.Max(0, Array.FindIndex(StarColors, c => string.Equals(c, Settings.StarColor, StringComparison.OrdinalIgnoreCase)));
        set { Settings.StarColor = StarColors[Math.Clamp(value, 0, StarColors.Length - 1)]; Raise(nameof(StarColorIndex)); UpdateStars(); }
    }

    public HomeViewModel? Home { get; }

    // ----- Réglages d'ambiance (phase 13) : sons et animations, enregistrés aussitôt -----
    public bool SoundsEnabled
    {
        get => Settings.SoundsEnabled;
        set { Settings.SoundsEnabled = value; Sounds.Enabled = value; Raise(nameof(SoundsEnabled)); Settings.TrySave(SettingsPath); if (value) Sounds.Play(SoundKind.Click); }
    }
    public double SoundVolume
    {
        get => Settings.SoundVolume;
        set { Settings.SoundVolume = Math.Round(value, 2); Sounds.Volume = Settings.SoundVolume; Raise(nameof(SoundVolume)); Settings.TrySave(SettingsPath); }
    }
    // ----- Contour des cartes -----
    public IReadOnlyList<string> CardFrameOptions { get; } = SpamDrafter.App.Views.CardFrameStyle.Options.Select(o => o.Label).ToList();
    public int CardFrameIndex
    {
        get => Math.Max(0, SpamDrafter.App.Views.CardFrameStyle.Options.ToList().FindIndex(o => o.Id == Settings.CardFrame));
        set
        {
            var options = SpamDrafter.App.Views.CardFrameStyle.Options;
            Settings.CardFrame = options[Math.Clamp(value, 0, options.Count - 1)].Id;
            SpamDrafter.App.Views.CardFrameStyle.Set(Settings.CardFrame);
            Raise(nameof(CardFrameIndex)); Settings.TrySave(SettingsPath);
        }
    }

    // ----- Musique du jeu (désactivée par défaut) -----
    /// <summary>Musiques du paquet de données ; vide sans paquet ou sans musique dedans.</summary>
    public IReadOnlyList<MusicTrack> MusicTracks { get; private set; } = [];
    public bool HasMusic => MusicTracks.Count > 0;
    public IReadOnlyList<string> MusicTitles => MusicTracks.Select(t => t.Title).ToList();
    public string MusicHint => HasMusic ? "" : "Aucune musique dans les données installées.";

    private void ApplyMusic()
    {
        MusicPlayer.SetVolume(Settings.MusicVolume);
        MusicPlayer.SetTrack(MusicTracks.Count == 0 ? null : MusicTracks[MusicIndex].Path);
        MusicPlayer.SetEnabled(Settings.MusicEnabled && HasMusic);
    }
    public bool MusicEnabled
    {
        get => Settings.MusicEnabled;
        set { Settings.MusicEnabled = value; Raise(nameof(MusicEnabled)); ApplyMusic(); Settings.TrySave(SettingsPath); }
    }
    public double MusicVolume
    {
        get => Settings.MusicVolume;
        set { Settings.MusicVolume = Math.Round(value, 2); Raise(nameof(MusicVolume)); MusicPlayer.SetVolume(Settings.MusicVolume); Settings.TrySave(SettingsPath); }
    }
    public int MusicIndex
    {
        get => Math.Max(0, MusicTracks.ToList().FindIndex(t => t.Id == Settings.MusicTrack));
        set
        {
            if (MusicTracks.Count == 0 || value < 0 || value >= MusicTracks.Count) return;
            Settings.MusicTrack = MusicTracks[value].Id; Raise(nameof(MusicIndex)); ApplyMusic(); Settings.TrySave(SettingsPath);
        }
    }

    public bool ReduceAnimations
    {
        get => Settings.ReduceAnimations;
        set { Settings.ReduceAnimations = value; SpamDrafter.App.Views.Motion.Reduce = value; Raise(nameof(ReduceAnimations)); Settings.TrySave(SettingsPath); }
    }

    /// <summary>Ce que l'application retient d'une fois sur l'autre (phase 12, lot A).</summary>
    public AppSettings Settings { get; }
    public string SettingsPath { get; }

    /// <summary>Enregistre l'onglet, les filtres et le tri ; <paramref name="window"/> y ajoute la taille et la position de la fenêtre.</summary>
    public void SaveSettings(Action<AppSettings>? window = null)
    {
        if (!IsLoaded) return;
        Settings.SelectedTab = _lastWorkTab;   // l'onglet de travail, pas l'accueil : il sert à « Reprendre »
        foreach (var (name, b) in _browsers) Settings.Browsers[name] = b.CaptureFilters();
        DeckBuilder?.CaptureSettings(Settings);
        window?.Invoke(Settings);
        Settings.TrySave(SettingsPath);
    }

    public string Header { get; }
    public UpdaterViewModel Updater { get; }
    public WhatsNewViewModel? WhatsNew { get; }
    public string? LoadError { get; }
    public bool HasError => LoadError is not null;
    public bool IsLoaded => LoadError is null;
    public LibraryViewModel? Library { get; }
    /// <summary>La Bibliothèque en sous-onglets : Cartes, Talents, Tox, Artistes.</summary>
    public LibraryTabsViewModel? LibraryTabs { get; }
    public DecksTabViewModel? DecksTab { get; }

    private SpamDrafter.Engines.History.GenerationHistory? _noteHistory;

    /// <summary>Note sur 100 déjà mesurée d'un deck (mémoire des tests), sinon null : l'onglet « Decks » ne lance aucun calcul.</summary>
    private NoteInfo? NoteOf(Deck d)
    {
        if (_noteHistory is null || d.Slots.Count == 0) return null;
        var slots = d.Slots.Select(s => new SpamDrafter.Simulator.Engine.DuelSlot(s.CardId, s.TalentId)).ToList();
        var e = _noteHistory.FindReport(slots, true, SpamDrafter.Engines.Effort.Normal) ?? _noteHistory.FindReport(slots, false, SpamDrafter.Engines.Effort.Normal);
        if (e?.NoteScore is not { } v) return null;
        var n = SpamDrafter.Engines.Analysis.DeckNote.From(v, e.NoteMargin95);
        return new NoteInfo(n.Points, n.Label);
    }
    /// <summary>Fiche détaillée ouverte par un clic droit sur une carte (indépendante de la Bibliothèque).</summary>
    public LibraryViewModel? QuickDetail { get; }
    public DeckBuilderViewModel? DeckBuilder { get; }
    public DrafterViewModel? Drafter { get; }
    public GeneratorViewModel? Generator { get; }
    public string? GeneratorError { get; }
    public bool HasGenerator => Generator is not null;
    /// <summary>Onglet Tester (phase 14).</summary>
    public TesterViewModel? Tester { get; private set; }
    public bool HasTester => Tester is not null;
    /// <summary>Onglet Challenges (numéro 6).</summary>
    public ChallengesViewModel? Challenges { get; private set; }
    /// <summary>Onglet Jeux (numéro 7, phase 16).</summary>
    public GamesViewModel? Games { get; private set; }

    /// <summary>Quizz en cours : les onglets sont grisés et ne répondent plus (anti-triche).</summary>
    public bool NavLocked => Games?.Quiz.IsLocked == true;
    private bool _lockMessageVisible;
    /// <summary>Message « Pas de triche pendant le quizz du jour ! » (quelques secondes après un clic sur un onglet verrouillé).</summary>
    public bool LockMessageVisible { get => _lockMessageVisible; private set => Set(ref _lockMessageVisible, value); }
    private Avalonia.Threading.DispatcherTimer? _lockTimer;
    /// <summary>Un clic sur un onglet verrouillé : la fenêtre joue le rebond du message puis son fondu de sortie.</summary>
    public event Action? LockMessageRequested;
    /// <summary>Un clic sur une commande bloquée par le quizz (onglet, « Importer ») : affiche le message anti-triche.</summary>
    public void NotifyLocked() { if (NavLocked) ShowLockMessage(); }
    private void ShowLockMessage()
    {
        LockMessageVisible = true;
        LockMessageRequested?.Invoke();
        _lockTimer?.Stop();
        _lockTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _lockTimer.Tick += (_, _) => { _lockTimer!.Stop(); LockMessageVisible = false; };
        _lockTimer.Start();
    }

    private int _selectedTab;
    /// <summary>0 = Bibliothèque, 1 = Deck builder, 2 = Drafter, 3 = Génération de deck, 4 = Accueil, 5 = Tester, 6 = Challenges, 7 = Jeux.</summary>
    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (value != 7 && Games?.Quiz.IsLocked == true) return;   // quizz en cours : pas de changement d'onglet (anti-triche)
            if (!Set(ref _selectedTab, value)) return;
            if (value != 4) _lastWorkTab = value;
            foreach (var n in new[] { nameof(IsTab0), nameof(IsTab1), nameof(IsTab2), nameof(IsTab3), nameof(IsTab4), nameof(IsTab5), nameof(IsTab6), nameof(IsTab7) }) Raise(n);
            if (value == 7) Games?.Refresh();
            if (_ready) Sounds.Play(SoundKind.Tab);
        }
    }

    // Colonne d'icônes (phase 13) : une entrée par onglet.
    public bool IsTab0 => _selectedTab == 0;
    public bool IsTab1 => _selectedTab == 1;
    public bool IsTab2 => _selectedTab == 2;
    public bool IsTab3 => _selectedTab == 3;
    /// <summary>L'accueil (numéro 4 pour ne pas changer les numéros des autres onglets, déjà enregistrés).</summary>
    public bool IsTab4 => _selectedTab == 4;
    /// <summary>Tester (numéro 5, ajouté après l'accueil pour ne pas changer les numéros déjà enregistrés).</summary>
    public bool IsTab5 => _selectedTab == 5;
    /// <summary>Challenges (numéro 6).</summary>
    public bool IsTab6 => _selectedTab == 6;
    /// <summary>Jeux (numéro 7, phase 16).</summary>
    public bool IsTab7 => _selectedTab == 7;
    /// <summary>Choisit un onglet depuis la colonne d'icônes (le paramètre est son numéro, 0 à 3).</summary>
    /// <summary>Ouvre la fiche détaillée d'une carte (clic droit sur une carte) dans la Bibliothèque.</summary>
    public void OpenCardDetail(CardItem card)
    {
        if (QuickDetail is null) return;
        QuickDetail.Browser.Selected = null;
        QuickDetail.Browser.Selected = card;   // la fiche s'ouvre par-dessus l'onglet en cours : le joueur ne le quitte pas
    }

    /// <summary>Échap : ferme « Ma collection » si elle est ouverte, sinon la fiche d'une carte.</summary>
    public RelayCommand EscapeCommand => _escape ??= new RelayCommand(_ =>
    {
        if (Collection is { IsOpen: true }) Collection.CloseCommand.Execute(null);
        else QuickDetail?.CloseOverlayCommand.Execute(null);
    });
    private RelayCommand? _escape;

    public RelayCommand SelectTabCommand => _selectTab ??= new RelayCommand(p =>
    {
        if (p is string s && int.TryParse(s, out var i) && (i != 3 || HasGenerator) && (i != 5 || HasTester) && i is >= 0 and <= 7)
        {
            if (i != 7 && NavLocked) { ShowLockMessage(); return; }   // quizz en cours
            SelectedTab = i;
            if (i == 0 && LibraryTabs is not null) LibraryTabs.SelectedTab = 0;   // un clic sur « Biblio » ramène toujours au sous-onglet « Cartes »
        }
    });
    private RelayCommand? _selectTab;

    /// <summary>
    /// Variable d'environnement, sinon dossier knowledge/&lt;version&gt; au-dessus de l'exécutable (développement).
    /// À défaut, l'appelant prend le paquet de données installé.
    /// </summary>
    private static string? FindKnowledgeDirectory()
    {
        var env = Environment.GetEnvironmentVariable("SPAMDRAFTER_KNOWLEDGE");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var root = Path.Combine(d.FullName, "knowledge");
            if (!Directory.Exists(root)) continue;
            var latest = Directory.EnumerateDirectories(root)
                .Where(p => File.Exists(Path.Combine(p, "manifest.json")))
                .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (latest is not null) return latest;
        }
        return null;
    }
}
