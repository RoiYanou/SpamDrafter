using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class MainWindow : Window
{
    private bool _allowClose;

    /// <summary>Sons : un petit clic à chaque bouton, un « pop » à chaque choix dans une liste (phase 13).</summary>
    /// <summary>Ctrl+F : le curseur va dans la recherche de l'onglet visible.</summary>
    private void FocusSearch()
    {
        var box = this.GetVisualDescendants().OfType<TextBox>()
            .FirstOrDefault(t => t.IsEffectivelyVisible && t.PlaceholderText?.StartsWith("Rechercher", StringComparison.Ordinal) == true);
        if (box is null) return;
        box.Focus(); box.SelectAll();
    }

    /// <summary>
    /// Préchargement : une fois la fenêtre affichée, chaque page (et chaque sous-onglet de la Bibliothèque) est affichée une fraction de seconde,
    /// invisible, pour que ses contrôles soient construits, mesurés et dessinés avant le premier clic du joueur (plus de latence au premier changement d'onglet).
    /// Si le joueur va sur une page pendant ce temps, elle est laissée affichée et rien d'autre n'est touché.
    /// </summary>
    private async Task PrewarmAsync()
    {
        try
        {
            if (DataContext is not MainViewModel { IsLoaded: true } vm) return;
            await Task.Delay(300);
            PageFx.Suppress = true;
            var pages = new (Control Page, int Tab)[] { (PageLibrary, 0), (PageBuilder, 1), (PageDrafter, 2), (PageGenerator, 3), (PageTester, 5), (PageChallenges, 6), (PageGames, 7) };
            foreach (var (page, tab) in pages)
            {
                if (vm.SelectedTab == tab || page.IsVisible) continue;
                if (tab == 3 && !vm.HasGenerator) continue;
                if (tab == 5 && !vm.HasTester) continue;
                page.Opacity = 0; page.IsHitTestVisible = false;
                page.SetCurrentValue(IsVisibleProperty, true);
                await Task.Delay(40);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                await WaitImagesAsync();
                if (tab == 0 && vm.LibraryTabs is { } tabs)
                {
                    // Sous-onglets Decks, Talents, Tox, Artistes : construits à leur première sélection, donc on les parcourt une fois.
                    var original = tabs.SelectedTab;
                    for (var i = 1; i <= 4 && vm.SelectedTab != 0; i++)
                    {
                        tabs.SelectedTab = i;
                        await Task.Delay(40);
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                        await WaitImagesAsync();
                    }
                    tabs.SelectedTab = original;
                }
                if (vm.SelectedTab != tab) page.SetCurrentValue(IsVisibleProperty, false);
                page.Opacity = 1; page.IsHitTestVisible = true;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException) { }
        finally
        {
            await Task.Delay(100);
            PageFx.Suppress = false;
            // Sécurité : toute page restée affichée sans que le joueur l'ait choisie est recachée.
            if (DataContext is MainViewModel vm2)
                foreach (var (p, tab) in new (Control Page, int Tab)[] { (PageLibrary, 0), (PageBuilder, 1), (PageDrafter, 2), (PageGenerator, 3), (PageTester, 5), (PageChallenges, 6), (PageGames, 7) })
                {
                    if (vm2.SelectedTab != tab && p.IsVisible) p.SetCurrentValue(IsVisibleProperty, false);
                    p.Opacity = 1; p.IsHitTestVisible = true;
                }
            // Le voile s'efface en fondu, puis ne gêne plus rien.
            PrewarmCover.Opacity = 0;
            await Task.Delay(350);
            PrewarmCover.IsVisible = false;
        }
    }

    /// <summary>Attend (au plus 2,5 s) que les images de cartes demandées soient chargées, pour qu'elles ne tombent pas toutes d'un coup au premier clic.</summary>
    private static async Task WaitImagesAsync()
    {
        var until = Environment.TickCount64 + 2500;
        while (CardItem.PendingLoads > 0 && Environment.TickCount64 < until) await Task.Delay(40);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Si l'application a planté la dernière fois, montre le rapport (une seule fois) peu après l'ouverture.
    /// SPAMDRAFTER_CRASH_TEST=1 provoque un plantage d'essai, pour vérifier toute la chaîne.
    /// </summary>
    private void ShowCrashReport()
    {
        if (Environment.GetEnvironmentVariable("SPAMDRAFTER_CRASH_TEST") == "1")
            _ = Task.Delay(3000).ContinueWith(_ => Dispatcher.UIThread.Post(() => throw new InvalidOperationException("Plantage d'essai (SPAMDRAFTER_CRASH_TEST)")));
        if (CrashReport.TakePending() is not var (path, text)) return;
        DispatcherTimer.RunOnce(() => new CrashWindow(path, text).ShowDialog(this), TimeSpan.FromMilliseconds(800));
    }

    /// <summary>Contact : copie dans le presse-papiers le texte porté par le bouton.</summary>
    private async void Copy_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string text } button || Clipboard is null) return;
        try { await Clipboard.SetTextAsync(text); button.Content = new IcoLabel { Label = "Copié ✓" }; } catch (Exception) { }
    }

    /// <summary>Contact : ouvre l'adresse portée par le bouton (navigateur ou logiciel de courrier).</summary>
    private async void OpenLink_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string link }) return;
        if (link.Contains("discord.gg", StringComparison.Ordinal)) (DataContext as MainViewModel)?.DiscordClicked();
        try { await Launcher.LaunchUriAsync(new Uri(link)); } catch (Exception) { }
    }

    /// <summary>
    /// Transition entre « Toutes les cartes et talents » et « Cartes et talents possédés » : les listes se reconstruisent d'un coup ;
    /// l'écran est mis à 0 puis revient en fondu, au lieu d'un saut brutal. Sans effet avec « Désactiver les animations ».
    /// </summary>
    private void HookModeTransition()
    {
        if (DataContext is not MainViewModel vm) return;
        void Hook()
        {
            if (vm.Collection is not { } c) return;
            c.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(c.OwnedOnly) || Motion.Reduce) return;
                PagesHost.Transitions = null;
                PagesHost.Opacity = 0;
                Dispatcher.UIThread.Post(() =>
                {
                    PagesHost.Transitions = new Avalonia.Animation.Transitions
                    {
                        new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
                    };
                    PagesHost.Opacity = 1;
                }, DispatcherPriority.Render);
            };
        }
        if (vm.IsLoaded) Hook();
        else vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IsLoaded) && vm.IsLoaded) Hook(); };
    }

    private void WireSounds()
    {
        ContactButton.Flyout!.Opened += (_, _) => Rail.Classes.Set("pinned", true);
        ContactButton.Flyout!.Closed += (_, _) => Rail.Classes.Set("pinned", false);
        AutoScroll.Install(this);   // clic molette : défilement automatique, comme sur une page web
        // Clic droit sur une carte, dans n'importe quel onglet : sa fiche détaillée s'ouvre dans la Bibliothèque.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
            if ((e.Source as Visual)?.FindAncestorOfType<CardFace>() is { Item: { } card } && DataContext is MainViewModel vm)
            {
                vm.OpenCardDetail(card);
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        // Pendant une cuisine, le clavier est bloqué lui aussi (raccourcis, saisie, Entrée sur un bouton) : seule la fenêtre de progression répond.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (Cook.IsShown && !(e.Source is Visual src && src.GetSelfAndVisualAncestors().Any(v => ReferenceEquals(v, Cook)))) e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.F && e.KeyModifiers == Avalonia.Input.KeyModifiers.Control) { FocusSearch(); e.Handled = true; }
            if (e.Key == Avalonia.Input.Key.F11) { SetFullScreen(WindowState != Avalonia.Controls.WindowState.FullScreen); e.Handled = true; }
        };
        // Titre de l'application : un clic le fait rebondir et joue l'un de trois petits sons voisins, au hasard.
        BrandBox.PointerPressed += (_, _) => { Bounce.Run(BrandBox); Sounds.PlayAnyTitle(); };
        // Logo de la barre latérale : animé tant que la barre est survolée (ou que le menu Contact est ouvert).
        var brand = new BrandAnimator(PinkPath, YellowPath, GlyphPath, PinkBox, LettersClip, LettersRow, RaysBox, RaysPath, CrownPath);
        var icons = new NavIconAnimator();
        icons.AddBook(NavLibrary, BookGlyph);
        icons.AddBuilder(NavBuilder, BuilderSq1, BuilderSq2, BuilderSq3, BuilderSq4);
        icons.AddDrafter(NavDrafter, DrafterCanvas, DrafterPink, DrafterHeadPink, DrafterPurpleA, DrafterPurpleB, DrafterHeadPurple);
        icons.AddWheel(NavChallenges, WheelSpin);
        icons.AddDice(NavGames, DiceBody, new[] { DicePipTL, DicePipTR, DicePipML, DicePipC, DicePipMR, DicePipBL, DicePipBR });
        icons.AddStats(NavStats, new Avalonia.Controls.Shapes.Shape[] { StatsBar1, StatsBar2, StatsBar3 });
        icons.AddStar(NavAchievements, StarBody, StarGlow);
        icons.AddPin(NavPins, PinBody, PinSpark);
        icons.AddContact(ContactButton, ContactDot1, ContactDot2, ContactDot3);
        icons.Kick();   // état de départ (livre ouvert si son onglet est celui choisi)
        Rail.PointerEntered += (_, _) => { brand.Hover = true; brand.Kick(); };
        Rail.PointerExited += (_, _) => { brand.Hover = Rail.Classes.Contains("pinned"); brand.Kick(); };
        ContactButton.Flyout!.Opened += (_, _) => { brand.Hover = true; brand.Kick(); };
        ContactButton.Flyout!.Closed += (_, _) => { brand.Hover = Rail.IsPointerOver; brand.Kick(); };
        // Premier clic ou première touche : les sons s'activent (silence au lancement, voir Sounds.StartupQuiet).
        AddHandler(PointerPressedEvent, (_, _) => Sounds.StartupQuiet = false, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => Sounds.StartupQuiet = false, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(Button.ClickEvent, (_, _) => Sounds.Play(SoundKind.Click), handledEventsToo: true);
        AddHandler(SelectingItemsControl.SelectionChangedEvent, (_, e) =>
        {
            if (e.Source is ListBox && e.AddedItems.Count > 0) Sounds.Play(SoundKind.Select);
        });
    }

    /// <summary>Reprend la taille, la position et l'état de la fenêtre de la dernière fois (sans sortir de l'écran).</summary>
    private void RestoreWindow()
    {
        if (DataContext is not MainViewModel { IsLoaded: true } vm) return;
        var s = vm.Settings;
        if (s.WindowWidth is > 400 and < 10000 && s.WindowHeight is > 300 and < 10000)
        {
            Width = s.WindowWidth.Value; Height = s.WindowHeight.Value;
        }
        if (s.WindowX is { } x && s.WindowY is { } y
            && Screens.All.Any(sc => sc.WorkingArea.Contains(new PixelPoint(x + 60, y + 20))))
            Position = new PixelPoint(x, y);
        if (s.Maximized) WindowState = Avalonia.Controls.WindowState.Maximized;
        _beforeFullScreen = WindowState;
        // Un instant après : Windows doit d'abord avoir donné à la fenêtre la taille qu'elle reprendra en sortant.
        if (s.FullScreen) Dispatcher.UIThread.Post(() => WindowState = Avalonia.Controls.WindowState.FullScreen, DispatcherPriority.Background);
    }

    private void SaveWindow()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.SaveSettings(s =>
        {
            s.FullScreen = WindowState == Avalonia.Controls.WindowState.FullScreen;
            s.Maximized = (s.FullScreen ? _beforeFullScreen : WindowState) == Avalonia.Controls.WindowState.Maximized;
            if (WindowState == Avalonia.Controls.WindowState.Normal)
            {
                s.WindowWidth = Width; s.WindowHeight = Height;
                s.WindowX = Position.X; s.WindowY = Position.Y;
            }
        });
    }

    private bool _quitAsked, _watchingConfirm;

    // Résolution : tailles proposées (en pixels), seulement celles qui tiennent sur l'écran.
    private static readonly PixelSize[] Resolutions = [new(1280, 720), new(1366, 768), new(1600, 900), new(1920, 1080), new(2560, 1440)];
    private readonly List<PixelSize> _offered = [];
    private Avalonia.Controls.WindowState _beforeFullScreen;
    private bool _syncingDisplay;

    private void SetFullScreen(bool full)
    {
        if (full == (WindowState == Avalonia.Controls.WindowState.FullScreen)) return;
        if (full) { _beforeFullScreen = WindowState; SaveWindow(); }   // la taille à reprendre en sortant
        WindowState = full ? Avalonia.Controls.WindowState.FullScreen : _beforeFullScreen;
    }

    private void FullScreen_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_syncingDisplay) SetFullScreen(FullScreenBox.IsChecked == true);
    }

    /// <summary>La liste et la case reflètent la fenêtre telle qu'elle est.</summary>
    private void SyncDisplaySettings()
    {
        _syncingDisplay = true;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        _offered.Clear();
        if (screen is not null)
            _offered.AddRange(Resolutions.Where(r => r.Width <= screen.WorkingArea.Width && r.Height <= screen.WorkingArea.Height - (int)(32 * screen.Scaling)));
        var items = new List<string> { "Personnalisée", "Maximisée" };
        items.AddRange(_offered.Select(r => $"{r.Width} × {r.Height}"));
        if (ResolutionBox.ItemsSource is not List<string> old || !old.SequenceEqual(items)) ResolutionBox.ItemsSource = items;
        var current = PixelSize.FromSize(ClientSize, RenderScaling);
        ResolutionBox.SelectedIndex = WindowState switch
        {
            Avalonia.Controls.WindowState.Maximized => 1,
            Avalonia.Controls.WindowState.Normal => _offered.FindIndex(r => Math.Abs(r.Width - current.Width) < 3 && Math.Abs(r.Height - current.Height) < 3) is >= 0 and var i ? i + 2 : 0,
            _ => 0,
        };
        FullScreenBox.IsChecked = WindowState == Avalonia.Controls.WindowState.FullScreen;
        _syncingDisplay = false;
    }

    private void Resolution_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingDisplay || ResolutionBox.SelectedIndex < 1) return;
        if (ResolutionBox.SelectedIndex == 1) { WindowState = Avalonia.Controls.WindowState.Maximized; return; }
        var size = _offered[ResolutionBox.SelectedIndex - 2];
        WindowState = Avalonia.Controls.WindowState.Normal;
        // Après le retour à une fenêtre ordinaire : la taille, puis le centrage sur l'écran.
        Dispatcher.UIThread.Post(() =>
        {
            Width = size.Width / RenderScaling; Height = size.Height / RenderScaling;
            if (Screens.ScreenFromWindow(this) is { } screen)
                Position = new PixelPoint(screen.WorkingArea.X + (screen.WorkingArea.Width - size.Width) / 2,
                    screen.WorkingArea.Y + Math.Max(0, (screen.WorkingArea.Height - size.Height - (int)(32 * screen.Scaling)) / 2));
        }, DispatcherPriority.Background);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == WindowStateProperty || change.Property == ClientSizeProperty) && ResolutionBox is not null)
            Dispatcher.UIThread.Post(SyncDisplaySettings, DispatcherPriority.Background);
    }
    private SpamLink? _spam;

    private void HotKey_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        vm.CapturingHotKey = true;
        (sender as Button)?.Focus();
    }

    private void HotKey_KeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (DataContext is not MainViewModel { CapturingHotKey: true } vm) return;
        e.Handled = true;
        if (e.Key == Avalonia.Input.Key.Escape) { vm.CapturingHotKey = false; return; }
        var name = e.Key.ToString();
        if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) name = name[1..];   // rangée des chiffres : « D1 » → « 1 »
        var m = e.KeyModifiers;
        var key = new SpamDrafter.Core.Overlay.HotKey(m.HasFlag(Avalonia.Input.KeyModifiers.Control),
            m.HasFlag(Avalonia.Input.KeyModifiers.Alt), m.HasFlag(Avalonia.Input.KeyModifiers.Shift), name);
        if (!key.IsValid) return;   // Ctrl ou Alt seul : on attend la touche
        vm.OverlayHotKey = key.ToString();
        vm.CapturingHotKey = false;
    }

    private void HotKey_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.CapturingHotKey = false;
    }

    private int _toastGeneration;

    private void LockedControl_Pressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.NotifyLocked();
        e.Handled = true;
    }

    public MainWindow()
    {
        InitializeComponent();
        DustHarvest.Target = BannerDust;
        // Retour sur SpamDrafter (après une partie, par exemple) : les succès sont relus tout de suite.
        Activated += (_, _) => { if (DataContext is MainViewModel vm) _ = vm.Account.RefreshNowAsync(); };
        // Les particules réagissent à la souris (voir MouseWind).
        AddHandler(PointerMovedEvent, (_, e) => MouseWind.Move(e.GetPosition(this)), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerExited += (_, _) => MouseWind.Leave();
        DragScroll.Attach(this);   // toutes les listes défilent en glissant la souris (bouton gauche enfoncé)
        // Bouton « Réinitialiser les dimensions » du bandeau : il suit la page affichée (et le sous-onglet Decks de la Bibliothèque).
        ResetDimensions.Click += (_, _) => PanelLayout.ResetActive();
        PanelLayout.ActiveChanged += () => ResetDimensions.IsVisible = PanelLayout.ActiveModified;
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            void Which() => PanelLayout.ActiveKey = vm.SelectedTab switch
            {
                0 => vm.LibraryTabs?.IsDecksTab == true ? "decks" : null, 1 => "builder", 2 => "drafter.columns", 3 => "generator", 5 => "tester", _ => null,
            };
            vm.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(vm.SelectedTab)) Which(); };
            void HookLibrary() { if (vm.LibraryTabs is { } lt) lt.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(lt.IsDecksTab)) Which(); }; Which(); }
            if (vm.LibraryTabs is not null) HookLibrary();
            else vm.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(vm.IsLoaded) && vm.IsLoaded) HookLibrary(); };
            Which();
            // Message « Pas de triche pendant le quizz du jour ! » : il rebondit en apparaissant, puis disparaît en fondu.
            vm.Account.RestartRequested += Restart;
            if (vm.Updater is { } updater)
            {
                updater.DataReady += Restart;
                if (updater.RestartPending) Dispatcher.UIThread.Post(Restart);
            }
            vm.LockMessageRequested += () =>
            {
                PopIn.Play(LockToast, 0.55);
                var gen = ++_toastGeneration;
                DispatcherTimer.RunOnce(() => { if (gen == _toastGeneration) PopIn.FadeOut(LockToast, 0.7); }, TimeSpan.FromSeconds(2.3));
            };
        };
        WireSounds();
        // Boutons utilisés (journal des usages) : leur nom dans le code, avec la taille de l'écran une fois la fenêtre ouverte.
        AddHandler(Avalonia.Controls.Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Avalonia.Controls.Button { Command: { } command } b && DataContext is MainViewModel vm
                && SpamDrafter.App.ViewModels.UsageLog.CommandName(command, b.DataContext, vm) is { } name)
                vm.Usage?.Add("bouton", name);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        Opened += (_, _) =>
        {
            if (DataContext is MainViewModel vm && Screens.ScreenFromWindow(this) is { } screen)
                vm.Usage?.Add("ecran", $"{screen.Bounds.Width}x{screen.Bounds.Height}; echelle={screen.Scaling}");
        };
        Closed += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            vm.NoteTab(vm.SelectedTab);
            vm.Usage?.Add("fermeture");
            vm.Usage?.FlushOnClose();
        };
        // Les onglets se resserrent selon la place qu'ils prennent vraiment (et non selon une hauteur fixée d'avance,
        // fausse dès qu'on ajoute un onglet) : on repart du format normal à chaque changement, puis on serre tant que ça dépasse.
        Rail.SizeChanged += (_, _) => { Rail.Classes.Set("compact", false); Rail.Classes.Set("tiny", false); };
        NavScroll.ScrollChanged += (_, _) =>
        {
            if (NavScroll.Extent.Height <= NavScroll.Viewport.Height + 0.5) return;
            if (!Rail.Classes.Contains("compact")) Rail.Classes.Set("compact", true);
            else Rail.Classes.Set("tiny", true);
        };
        Opened += (_, _) => { RestoreWindow(); _ = Task.Run(Sounds.Warm); _ = PrewarmAsync(); HookModeTransition(); ShowCrashReport(); StartSpamLink(); SyncDisplaySettings(); };
        Closed += (_, _) => { if (OperatingSystem.IsWindows()) _spam?.Stop(); SaveWindow(); SpamDrafter.App.ViewModels.MusicPlayer.Shutdown(); if (_restart && Environment.ProcessPath is { } exe) System.Diagnostics.Process.Start(exe); };
        // Phase 12, lot A : fermer la fenêtre avec un deck modifié et non sauvegardé demande d'abord confirmation.
        Closing += (_, e) =>
        {
            if (_allowClose || DataContext is not MainViewModel { DeckBuilder: { IsDirty: true } builder } vm) return;
            // Deuxième clic sur la croix alors que la question « Quitter SpamDrafter » est toujours affichée : le joueur abandonne ses modifications.
            if (_quitAsked && builder.ConfirmVisible) { _allowClose = true; return; }
            e.Cancel = true;
            vm.SelectedTab = 1;
            if (!_watchingConfirm)
            {
                _watchingConfirm = true;
                builder.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(builder.ConfirmVisible) && !builder.ConfirmVisible) _quitAsked = false; };
            }
            builder.RequestLeave(() => { _allowClose = true; Close(); }, "Quitter SpamDrafter");
            _quitAsked = builder.ConfirmVisible;
        };
    }

    private bool _restart;

    /// <summary>Redémarrage demandé depuis la page Compte, pour retrouver les données reçues. La fermeture garde ses confirmations.</summary>
    private void Restart()
    {
        _restart = true;
        Close();
        if (IsVisible) _restart = false;
    }

    private void StartSpamLink()
    {
        if (!OperatingSystem.IsWindows()) return;
        SpamButton.IsVisible = true;
        _spam = new SpamLink(this, SpamButton, SpamIcon, SpamFallback, SpamLabel, SpamMessage);
    }

    /// <summary>Bouton « Importer des données… » (D-060) : le joueur choisit un paquet SpamDrafter-donnees-….zip.</summary>
    private async void ImportData_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Updater: { } updater } || !updater.CanImport) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choisir un paquet de données SpamDrafter",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Paquet de données SpamDrafter (.zip)") { Patterns = ["*.zip"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        await updater.ImportDataAsync(path);
    }
}
