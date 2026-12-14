using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>Liste de cartes en quadrillage (phase 13). Même rôle que <see cref="CardListPanel"/>, en vignettes ; <see cref="TileWidth"/> règle leur taille.</summary>
public partial class CardGridPanel : UserControl
{
    public static readonly StyledProperty<double> TileWidthProperty = AvaloniaProperty.Register<CardGridPanel, double>(nameof(TileWidth), 130);
    public static readonly StyledProperty<double> TileHeightProperty = AvaloniaProperty.Register<CardGridPanel, double>(nameof(TileHeight), 185);
    public static readonly StyledProperty<double> FitWidthProperty = AvaloniaProperty.Register<CardGridPanel, double>(nameof(FitWidth), 130);
    public static readonly StyledProperty<double> FitHeightProperty = AvaloniaProperty.Register<CardGridPanel, double>(nameof(FitHeight), 185);
    public static readonly StyledProperty<bool> ClickToAddProperty = AvaloniaProperty.Register<CardGridPanel, bool>(nameof(ClickToAdd));
    /// <summary>Nombre de colonnes imposé (0 : autant que la largeur en permet). Les vignettes s'agrandissent pour remplir la ligne.</summary>
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<CardGridPanel, int>(nameof(Columns));
    public int Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    /// <summary>Clé du réglage de taille de cette liste (« library », « builder »…). Vide : pas de curseur.</summary>
    public static readonly StyledProperty<string> SizeKeyProperty = AvaloniaProperty.Register<CardGridPanel, string>(nameof(SizeKey), "");
    public string SizeKey { get => GetValue(SizeKeyProperty); set => SetValue(SizeKeyProperty, value); }
    public bool HasSizeKey => SizeKey.Length > 0;
    /// <summary>Taille réglée au curseur (1 = d'origine).</summary>
    private double Scale => HasSizeKey ? TileScales.Get(SizeKey) : 1.0;
    public double TileWidth { get => GetValue(TileWidthProperty); set => SetValue(TileWidthProperty, value); }
    public double TileHeight { get => GetValue(TileHeightProperty); set => SetValue(TileHeightProperty, value); }
    /// <summary>Taille réellement affichée : les vignettes sont ajustées pour remplir chaque ligne, donc le même espace partout (côtés, haut, bas, entre les cartes).</summary>
    public double FitWidth { get => GetValue(FitWidthProperty); private set => SetValue(FitWidthProperty, value); }
    public double FitHeight { get => GetValue(FitHeightProperty); private set => SetValue(FitHeightProperty, value); }
    /// <summary>Vrai (sélections de cartes des onglets de deck) : un clic gauche (relâché sans glisser) ajoute la carte, sans la présélectionner ; glisser de haut en bas fait défiler, de côté dépose la carte sur le deck.</summary>
    public static readonly StyledProperty<bool> ClickOpensDetailProperty = AvaloniaProperty.Register<CardGridPanel, bool>(nameof(ClickOpensDetail));
    /// <summary>Vrai (Bibliothèque) : un clic gauche ouvre la fiche rapide, comme un clic droit (elle suit le joueur d'un onglet à l'autre).</summary>
    public bool ClickOpensDetail { get => GetValue(ClickOpensDetailProperty); set => SetValue(ClickOpensDetailProperty, value); }
    public bool ClickToAdd { get => GetValue(ClickToAddProperty); set => SetValue(ClickToAddProperty, value); }
    /// <summary>Modèle de carte : celui des sélecteurs (capacités rapprochées des PV) quand un clic ajoute la carte, sinon celui de la Bibliothèque.</summary>
    public Avalonia.Controls.Templates.IDataTemplate? ThumbTemplate =>
        Application.Current?.TryFindResource(ClickToAdd ? "CardThumbPicker" : "CardThumb", out var t) == true ? t as Avalonia.Controls.Templates.IDataTemplate : null;

    // Espace autour d'une vignette : marge 9 de chaque côté, sans remplissage (voir Theme.axaml, « ListBox.grid »).
    private const double Around = 18;

    private void Fit()
    {
        var sv = List.Scroll as ScrollViewer;
        var avail = (sv is { Viewport.Width: > 0 } ? sv.Viewport.Width : List.Bounds.Width) - List.Padding.Left - List.Padding.Right;
        var scale = Scale;
        var tileWidth = TileWidth * scale;
        if ((Columns <= 0 && avail < tileWidth) || TileWidth <= 0 || avail <= 0) return;
        avail -= 4;   // marge de sécurité : sans elle, une dernière colonne « juste » ne tient pas et passe à la ligne
        // Le curseur grossit les cartes (moins de colonnes) ou les réduit (plus de colonnes).
        var columns = Columns > 0 ? Math.Max(1, (int)Math.Round(Columns / scale)) : Math.Max(1, (int)Math.Floor(avail / (tileWidth + Around)));
        var width = Math.Floor((avail / columns - Around) * 2) / 2;
        if (Columns <= 0) width = Math.Min(width, tileWidth * 1.35);   // une seule colonne dans un panneau large : la carte ne devient pas géante
        if (Math.Abs(width - FitWidth) < 0.5) return;
        FitWidth = width; FitHeight = width * TileHeight / TileWidth;
    }

    /// <summary>
    /// Tant que le menu des filtres est ouvert, un clic en dehors de lui (hors de la ligne du bouton) ou Échap le ferme ; le survol
    /// d'autre chose (barre d'onglets comprise) ne le ferme pas.
    /// </summary>
    private void WatchOutside()
    {
        TopLevel? watched = null;
        void Close() { if (DataContext is ViewModels.CardBrowser b) b.FiltersCollapsed = true; }
        void Press(object? s, Avalonia.Input.PointerPressedEventArgs e)
        {
            if (!FilterFrame.IsEffectivelyVisible || e.Source is not Visual v) return;
            if (ReferenceEquals(v, SearchRow) || SearchRow.IsVisualAncestorOf(v)) return;
            if (ReferenceEquals(v, FilterFrame) || FilterFrame.IsVisualAncestorOf(v)) return;
            // Les listes déroulantes du menu (tri, « Filtrer par ») s'ouvrent à part : elles en font partie.
            if (TopLevel.GetTopLevel(v) is Avalonia.Controls.Primitives.PopupRoot) return;
            if (v.GetVisualAncestors().Any(x => x is Avalonia.Controls.Primitives.OverlayPopupHost)) return;
            Close();
        }
        void Key(object? s, Avalonia.Input.KeyEventArgs e) { if (e.Key == Avalonia.Input.Key.Escape && FilterFrame.IsEffectivelyVisible) Close(); }
        AttachedToVisualTree += (_, _) =>
        {
            watched = TopLevel.GetTopLevel(this);
            watched?.AddHandler(PointerPressedEvent, Press, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            watched?.AddHandler(KeyDownEvent, Key, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            watched?.RemoveHandler(PointerPressedEvent, Press);
            watched?.RemoveHandler(KeyDownEvent, Key);
        };
        FilterFrame.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && FilterFrame.IsVisible) OverlayMenu.StyleFrame(this, FilterFrame, 0xFA); };
        FilterFrame.AttachedToVisualTree += (_, _) => OverlayMenu.StyleFrame(this, FilterFrame, 0xFA);
    }

    public CardGridPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => BuildLoreMenu();
        WatchOutside();
        List.DoubleTapped += (_, _) => { if (!ClickToAdd) CardActivated?.Invoke(this, EventArgs.Empty); };
        List.AddHandler(PointerPressedEvent, OnTilePressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        List.AddHandler(PointerMovedEvent, OnTileMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        List.AddHandler(PointerReleasedEvent, OnTileReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        List.AddHandler(PointerCaptureLostEvent, (_, _) => { DragGhost.Hide(); _pressedTile?.ClearValue(OpacityProperty); _pressedCard = null; _pressedTile = null; _mode = PressMode.Undecided; }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        List.SizeChanged += (_, _) => Fit();
        List.AddHandler(PointerWheelChangedEvent, (_, _) => _inertia.Stop(), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);   // la molette reprend la main
        DetachedFromVisualTree += (_, _) => _inertia.Stop();
        List.TemplateApplied += (_, _) => { if (List.Scroll is ScrollViewer sv) { sv.ScrollChanged += (_, _) => { ElementSheen.NoteScroll(); Fit(); }; sv.LayoutUpdated += (_, _) => ScrollBench.TryStart(sv, SizeKey); } Fit(); };
        PropertyChanged += (_, e) => { if (e.Property == TileWidthProperty || e.Property == TileHeightProperty || e.Property == ColumnsProperty) Fit(); if (e.Property == SizeKeyProperty) LoadSize(); };
        SizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || _loadingSize || !HasSizeKey) return;
            TileScales.Set(SizeKey, SizeSlider.Value);
            SizeReset.IsEnabled = Math.Abs(Scale - 1.0) > 0.001;
            FitWidth = 0; Fit();
        };
        SizeReset.Click += (_, _) => { TileScales.Reset(SizeKey); LoadSize(); FitWidth = 0; Fit(); };
        AttachedToVisualTree += (_, _) => LoadSize();
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is ViewModels.CardBrowser b) { b.Search = ""; e.Handled = true; }
        };
    }

    private bool _loadingSize;

    private void LoadSize()
    {
        _loadingSize = true;
        SizeBox.IsVisible = HasSizeKey;
        SizeSlider.Value = Scale;
        SizeReset.IsEnabled = Math.Abs(Scale - 1.0) > 0.001;
        _loadingSize = false;
        FitWidth = 0; Fit();
    }

    /// <summary>Menu « Filtrer par » : Régions, Espèces, Périodes, chacun avec ses valeurs en sous-menu, et « Aucun filtre ».</summary>
    private void BuildLoreMenu()
    {
        if (DataContext is not ViewModels.CardBrowser b) return;
        var menu = new Avalonia.Controls.MenuFlyout { Placement = Avalonia.Controls.PlacementMode.BottomEdgeAlignedLeft };
        var none = new Avalonia.Controls.MenuItem { Header = "Aucun filtre" };
        none.Click += (_, _) => b.LoreKind = b.LoreKindOptions[0];
        menu.Items.Add(none);
        void Family(ViewModels.FilterOption kind, IReadOnlyList<ViewModels.FilterOption> values)
        {
            var parent = new Avalonia.Controls.MenuItem { Header = kind.Label };
            foreach (var v in values.Skip(1))
            {
                var item = new Avalonia.Controls.MenuItem { Header = v.Label };
                item.Click += (_, _) => { b.LoreKind = kind; b.LoreValue = v; };
                parent.Items.Add(item);
            }
            menu.Items.Add(parent);
        }
        Family(b.LoreKindOptions[1], b.RegionOptions);
        Family(b.LoreKindOptions[2], b.SpeciesOptions);
        Family(b.LoreKindOptions[3], b.ChronologyOptions);
        LoreButton.Flyout = menu;
    }

    private void ToggleFilters_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.CardBrowser b) b.FiltersCollapsed = !b.FiltersCollapsed;
    }

    private void ClearFilters_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as ViewModels.CardBrowser)?.ClearFilters();

    // ----- Clic, défilement et glisser-déposer sur les vignettes (sélecteurs de cartes) -----
    private enum PressMode { Undecided, Scroll, Drop }
    private ViewModels.CardItem? _pressedCard;
    private ListBoxItem? _pressedTile;
    private Point _pressedAt;
    private double _pressedOffset;
    private PressMode _mode;

    /// <summary>Zone où l'on dépose une carte glissée vers la gauche ou la droite (le deck en cours) ; null : le glisser-déposer est désactivé.</summary>
    public Control? DropTarget { get; set; }

    /// <summary>Zone « écarter » (Cuisine) : une carte déposée là n'est pas ajoutée mais signalée à <see cref="CardExcluded"/>.</summary>
    public Control? ExcludeTarget { get; set; }
    public event Action<ViewModels.CardItem>? CardExcluded;

    private const double MoveThreshold = 6;

    private readonly ScrollInertia _inertia = new();   // légère inertie du défilement à la souris

    /// <summary>
    /// Clic gauche sur une vignette (sélecteurs de cartes, Bibliothèque) : rien ne se passe tout de suite. Au relâchement sans déplacement, la carte est
    /// ajoutée (Bibliothèque : sa fiche s'ouvre) (rebond de la vignette) ; si la souris glisse d'abord vers le haut ou le bas, la liste défile ; si elle glisse d'abord vers
    /// la gauche ou la droite, la carte devient un fantôme sous le curseur et s'ajoute en la déposant sur le deck.
    /// </summary>
    private void OnTilePressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not ViewModels.CardBrowser) return;
        var props = e.GetCurrentPoint(List).Properties;
        // Appui sur le fond (entre les cartes, sous la dernière ligne) : la liste défile quand même en glissant, sans rien choisir.
        if (_pressedCard is null && props.IsLeftButtonPressed && e.Pointer.Type == PointerType.Mouse && List.Scroll is ScrollViewer bg
            && e.Source is Visual src && !src.GetSelfAndVisualAncestors().TakeWhile(v => !ReferenceEquals(v, List)).Any(v => v is ListBoxItem or Avalonia.Controls.Primitives.ScrollBar or Avalonia.Controls.Primitives.Thumb or Button))
        {
            _bgPress = true; _bgActive = false;
            _pressedAt = e.GetPosition(List); _pressedOffset = bg.Offset.Y;
            _inertia.Stop(); _inertia.Begin(bg);
            return;
        }
        // Clic droit sur une case de carte (même à côté de la carte : symbole de rareté, bord) : la fiche s'ouvre, comme sur la carte elle-même,
        // et la case n'est jamais « sélectionnée » (son cadre jaune la faisait ressortir de la grille).
        if (_pressedCard is null && props.IsRightButtonPressed && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>() is { DataContext: ViewModels.CardItem rc })
        {
            if (TopLevel.GetTopLevel(this)?.DataContext is ViewModels.MainViewModel mw) mw.OpenCardDetail(rc);
            e.Handled = true;
            return;
        }
        if (!ClickToAdd && !ClickOpensDetail) return;
        if (_pressedCard is not null && props.IsRightButtonPressed) { EndPress(e); e.Handled = true; return; }   // clic droit en plein déplacement : annulé
        if (!props.IsLeftButtonPressed) return;
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>() is not { DataContext: ViewModels.CardItem card } tile) return;
        _pressedCard = card; _pressedTile = tile;
        _pressedAt = e.GetPosition(List);
        _inertia.Stop();   // poser la souris arrête la liste qui glissait encore
        if (List.Scroll is ScrollViewer start) _inertia.Begin(start);
        _pressedOffset = (List.Scroll as ScrollViewer)?.Offset.Y ?? 0;
        _mode = PressMode.Undecided;
        e.Pointer.Capture(List);
        e.Handled = true;   // la liste ne présélectionne pas la carte
    }

    private bool _bgPress, _bgActive;   // glissement parti du fond de la liste

    private void OnTileMoved(object? sender, PointerEventArgs e)
    {
        if (_bgPress && List.Scroll is ScrollViewer bg)
        {
            var at0 = e.GetPosition(List);
            var dy0 = at0.Y - _pressedAt.Y;
            if (!_bgActive)
            {
                if (Math.Abs(dy0) < MoveThreshold || Math.Abs(dy0) <= Math.Abs(at0.X - _pressedAt.X)) return;
                _bgActive = true;
                e.Pointer.Capture(List);
            }
            bg.Offset = new Vector(bg.Offset.X, Math.Max(0, _pressedOffset - dy0));
            _inertia.Move();
            return;
        }
        if (_pressedCard is null) return;
        var at = e.GetPosition(List);
        var dx = at.X - _pressedAt.X; var dy = at.Y - _pressedAt.Y;
        if (_mode == PressMode.Undecided)
        {
            if (Math.Abs(dx) < MoveThreshold && Math.Abs(dy) < MoveThreshold) return;
            // Le premier mouvement décide : de côté = glisser-déposer (si une zone de dépôt existe), de haut en bas = défilement.
            _mode = Math.Abs(dx) > Math.Abs(dy) && DropTarget is not null ? PressMode.Drop : PressMode.Scroll;
            if (_mode == PressMode.Drop && _pressedTile is not null)
            {
                DragGhost.Show(this, _pressedCard, _pressedTile.Bounds.Size, e);
                _pressedTile.Opacity = 0.35;   // la carte restée à sa place devient fantomatique
            }
        }
        if (_mode == PressMode.Scroll && List.Scroll is ScrollViewer sv)
        {
            sv.Offset = new Vector(sv.Offset.X, Math.Max(0, _pressedOffset - dy));   // la liste suit la souris, comme au doigt
            _inertia.Move();
        }
        else if (_mode == PressMode.Drop)
            DragGhost.Move(e);
    }

    private void OnTileReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_bgPress)
        {
            var was = _bgActive;
            _bgPress = false; _bgActive = false;
            if (was) { _inertia.Release(); if (e.Pointer.Captured == List) e.Pointer.Capture(null); }
            return;
        }
        if (_pressedCard is null || e.InitialPressMouseButton != MouseButton.Left) return;
        var card = _pressedCard; var tile = _pressedTile; var mode = _mode;
        var opened = ClickOpensDetail && mode == PressMode.Undecided ? card : null;
        var overTarget = DropTarget is { } zone && new Rect(zone.Bounds.Size).Contains(e.GetPosition(zone));
        // La zone « écarter » est dans la zone du deck : elle est regardée en premier.
        var excluded = mode == PressMode.Drop && ExcludeTarget is { } bin && new Rect(bin.Bounds.Size).Contains(e.GetPosition(bin));
        EndPress(e);
        if (excluded) { CardExcluded?.Invoke(card); ViewModels.Sounds.Play(ViewModels.SoundKind.Remove); return; }
        if (mode == PressMode.Scroll) _inertia.Release();
        if (opened is not null)   // Bibliothèque : le clic (relâché sans glisser) ouvre la fiche rapide
        {
            if (TopLevel.GetTopLevel(this)?.DataContext is ViewModels.MainViewModel main) main.OpenCardDetail(opened);
            return;
        }
        if (!ClickToAdd || DataContext is not ViewModels.CardBrowser b) return;
        if (mode == PressMode.Scroll || (mode == PressMode.Drop && !overTarget)) return;   // la sélection ne se fait pas si la souris a glissé
        b.Selected = card;
        CardActivated?.Invoke(this, EventArgs.Empty);
        b.Selected = null;
        // Le rebond est sur la carte agrandie au survol (celle que le joueur voit) ; à défaut, sur la vignette.
        if (tile is not null && (tile.FindDescendantOfType<CardFace>() is not { } face || !face.BounceZoom())) Bounce.Run(tile);
        ViewModels.Sounds.Play(ViewModels.SoundKind.Pop);
    }

    private void EndPress(PointerEventArgs e)
    {
        DragGhost.Hide();
        _pressedTile?.ClearValue(OpacityProperty);
        _pressedCard = null; _pressedTile = null; _mode = PressMode.Undecided;
        if (e.Pointer.Captured == List) e.Pointer.Capture(null);
    }

    /// <summary>Ajout d'une carte demandé (clic gauche, ou double-clic ailleurs).</summary>
    public event EventHandler? CardActivated;
}
