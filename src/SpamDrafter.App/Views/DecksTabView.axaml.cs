using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Decks;

namespace SpamDrafter.App.Views;

/// <summary>
/// Onglet « Decks » de la Bibliothèque : clics (aperçu, Ctrl = cocher, Maj = plage), glisser-déposer des decks vers les collections, les tags,
/// les favoris ou la corbeille, raccourcis clavier, fenêtres de choix de fichier.
/// </summary>
public partial class DecksTabView : UserControl
{
    private DecksTabViewModel? _hooked;
    private DeckRow? _anchor;

    // Glisser-déposer (par pointeur, comme les cartes : pas de fenêtre système de glisser).
    private DeckRow? _pressed;
    private Point _pressedAt;
    private bool _dragging;
    private bool _justDragged, _ghosted;
    private IReadOnlyList<Guid> _dragIds = Array.Empty<Guid>();
    private SideEntry? _hover;

    public DecksTabView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Hook();
        KeyDown += OnKeyDown;
        LargeScroll.SizeChanged += (_, _) => UpdateAvailable();
        CompactScroll.SizeChanged += (_, _) => UpdateAvailable();
        NewCollectionBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Vm?.NewCollectionCommand.Execute(null); e.Handled = true; } };
        NewTagBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Vm?.CreateTagCommand.Execute(null); e.Handled = true; } };
    }

    /// <summary>La grille des trois colonnes (dimensions réglables, voir <see cref="PanelLayout"/>).</summary>
    internal Grid Columns => MainGrid;

    private DecksTabViewModel? Vm => DataContext as DecksTabViewModel;

    /// <summary>Largeur offerte aux vignettes (moins la place du défilement) : elles la remplissent sans vide à droite.</summary>
    private void UpdateAvailable()
    {
        if (Vm is not { } vm) return;
        var sv = vm.IsLarge ? LargeScroll : vm.IsCompact ? CompactScroll : null;
        if (sv is { Bounds.Width: > 0 }) vm.AvailableWidth = sv.Bounds.Width - 18;
    }

    private void CollectionName_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Vm?.RenameCurrentCollection(); this.Focus(); e.Handled = true; }
        else if (e.Key == Key.Escape && Vm is { } v) { v.CollectionName = v.CurrentCollection?.Name ?? ""; this.Focus(); e.Handled = true; }
    }

    private void CollectionName_LostFocus(object? sender, RoutedEventArgs e) => Vm?.RenameCurrentCollection();

    /// <summary>Un bouton d'un menu volant : le menu se ferme après le clic (la commande du bouton s'exécute ensuite).</summary>
    private void CloseFlyout_Click(object? sender, RoutedEventArgs e)
    {
        // Fermé après coup : si le menu disparaît avant la fin du clic, la commande du bouton perd sa liaison et ne part pas.
        if (sender is not Avalonia.LogicalTree.ILogical l) return;
        var popup = Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Popup>(l);
        var menu = Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Collapse>(l);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (menu is not null) menu.IsOpen = false; else if (popup is not null) popup.IsOpen = false; }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void Hook()
    {
        if (ReferenceEquals(_hooked, Vm) || Vm is not { } vm) return;
        _hooked = vm;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DecksTabViewModel.ViewMode)) Avalonia.Threading.Dispatcher.UIThread.Post(UpdateAvailable);
            // Une confirmation apparaît dans le panneau : le menu des tags ne doit pas la cacher.
            if (e.PropertyName is nameof(DecksTabViewModel.HasConfirm) && vm.HasConfirm) TagsMenu.IsOpen = false;
        };
        Avalonia.Threading.Dispatcher.UIThread.Post(UpdateAvailable);
        vm.CopyRequested += async text =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clip) await clip.SetTextAsync(text);
        };
        vm.ExportRequested += async (decks, collection) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Exporter des decks",
                SuggestedFileName = (collection is null ? $"SpamDrafter-{decks.Count}-decks" : "SpamDrafter-" + collection.Name) + ".zip",
                DefaultExtension = "zip",
                FileTypeChoices = [new FilePickerFileType("Decks (.zip)") { Patterns = ["*.zip"] }],
            });
            if (file?.TryGetLocalPath() is { } path) vm.ExportTo(path, decks, collection);
        };
        vm.RenameRequested += () => { PreviewNameBox.Focus(); PreviewNameBox.SelectAll(); };
    }

    // ----- Colonne de gauche -----

    // Réordonner les collections créées : glisser une ligne, un trait jaune montre où elle ira (comme pour les cartes d'un deck).
    private SideEntry? _colPressed, _colTarget;
    private Point _colAt;
    private bool _colDragging, _colAfter;

    private void Side_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Border { DataContext: SideEntry { CollectionId: not null } entry } && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        { _colPressed = entry; _colAt = e.GetPosition(this); _colDragging = false; }
    }

    private void Side_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_colPressed is null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndColumnDrag(); return; }
        var at = e.GetPosition(this);
        if (!_colDragging)
        {
            if (Math.Abs(at.Y - _colAt.Y) < 8 && Math.Abs(at.X - _colAt.X) < 8) return;
            _colDragging = true;
            e.Pointer.Capture(sender as IInputElement);
            _colPressed.IsMoving = true;
        }
        SetColumnTarget(null, false);
        var row = HitAt(e)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Tag as string == "side");
        if (row?.DataContext is SideEntry { CollectionId: not null } target && !ReferenceEquals(target, _colPressed))
            SetColumnTarget(target, e.GetPosition(row).Y > row.Bounds.Height / 2);
    }

    private void SetColumnTarget(SideEntry? target, bool after)
    {
        if (_colTarget is not null) { _colTarget.DropBefore = false; _colTarget.DropAfter = false; }
        _colTarget = target; _colAfter = after;
        if (target is null) return;
        target.DropBefore = !after; target.DropAfter = after;
    }

    private void Side_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_colDragging) { _colPressed = null; return; }
        var moved = _colPressed; var target = _colTarget; var after = _colAfter;
        if (e.Pointer.Captured is not null) e.Pointer.Capture(null);
        EndColumnDrag();
        _justDragged = true;
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _justDragged = false, TimeSpan.FromMilliseconds(250));
        if (moved?.CollectionId is { } id && target?.CollectionId is { } tid) Vm?.ReorderCollection(id, tid, after);
    }

    private void Side_CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_colDragging) EndColumnDrag();
    }

    private void EndColumnDrag()
    {
        SetColumnTarget(null, false);
        if (_colPressed is not null) _colPressed.IsMoving = false;
        _colPressed = null; _colDragging = false;
    }

    private void Side_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Border { DataContext: SideEntry entry } || Vm is not { } vm) return;
        if (_justDragged) { _justDragged = false; return; }
        if (entry.IsGroup) { entry.IsExpanded = !entry.IsExpanded; vm.ToggleExpandCommand.Execute(null); vm.SelectEntryCommand.Execute(entry); vm.RefreshSidebarPublic(); }
        else vm.SelectEntryCommand.Execute(entry);
        Focus();
    }

    // ----- Decks -----

    private static DeckRow? RowOf(object? sender) => (sender as Control)?.DataContext as DeckRow;

    private void Row_Tapped(object? sender, TappedEventArgs e)
    {
        if (_justDragged) { _justDragged = false; return; }
        if (RowOf(sender) is not { } row || Vm is not { } vm) return;
        Focus();
        // La case à cocher gère elle-même son clic.
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<CheckBox>().Any() == true) { _anchor = row; return; }
        // Clic gauche, n'importe où sur le deck : il se coche ou se décoche (Maj : toute la plage depuis le dernier deck cliqué).
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor is not null) { vm.SelectRange(_anchor, row); return; }
        _anchor = row;
        vm.ToggleSelect(row);
        vm.Preview = row;   // le clic gauche ouvre aussi l'aperçu
    }

    private void Row_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var props = e.GetCurrentPoint(this).Properties;
        // Clic droit : l'aperçu seulement, sans cocher le deck.
        if (props.IsRightButtonPressed && Vm is { } vm0) { vm0.Preview = row; e.Handled = true; return; }
        if (!props.IsLeftButtonPressed) return;
        if (_dragging) EndDrag();
        _pressed = row; _pressedAt = e.GetPosition(this); _dragging = false;
    }

    private void Row_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is null || Vm is not { } vm) return;
        // Le bouton a été relâché hors de la fenêtre ou sans que l'événement nous arrive : on termine le glisser.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndDrag(); return; }
        var at = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(at.X - _pressedAt.X) < 8 && Math.Abs(at.Y - _pressedAt.Y) < 8) return;
            _dragging = true;
            _dragIds = vm.DragIds(_pressed);
            e.Pointer.Capture(sender as IInputElement);
            _ghosted = false;
        }
        var target = EntryAt(e);
        // Les decks ne deviennent fantômes que quand on les emmène vraiment (vers la colonne de gauche) : un simple geste de défilement ne change rien.
        if (!_ghosted && (target is not null || at.X < _pressedAt.X - 40)) { _ghosted = true; vm.SetDragging(_dragIds, true); }
        if (!ReferenceEquals(target, _hover)) { if (_hover is not null) _hover.IsDropHover = false; _hover = target; if (target is not null) target.IsDropHover = Accepts(target); }
    }

    /// <summary>Termine un glisser sans dépôt (capture perdue, bouton relâché ailleurs) : les decks redeviennent opaques.</summary>
    private void EndDrag()
    {
        var ids = _dragIds;
        _pressed = null; _dragging = false; _ghosted = false; _dragIds = Array.Empty<Guid>();
        Vm?.SetDragging(ids, false);
        Vm?.ClearDragging();
        if (_hover is not null) _hover.IsDropHover = false;
        _hover = null;
    }

    private void Row_CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_dragging) EndDrag();
    }

    private bool Accepts(SideEntry e) => e.AcceptsDrop || e.Key is "fav" or "trash" || (Vm?.IsTrash == true && e.Key == "all");

    private void Row_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var wasDragging = _dragging;
        var ids = _dragIds;
        _pressed = null; _dragging = false; _ghosted = false;
        if (!wasDragging) return;
        if (e.Pointer.Captured is not null) e.Pointer.Capture(null);
        Vm?.SetDragging(ids, false);
        if (_hover is not null) _hover.IsDropHover = false;
        _hover = null;
        _justDragged = true;   // le « Tapped » qui suit un glisser ne doit pas ouvrir l'aperçu
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _justDragged = false, TimeSpan.FromMilliseconds(250));
        if (Vm is not { } vm) return;
        if (EntryAt(e) is { } entry && Accepts(entry)) vm.Drop(entry, ids, e.KeyModifiers.HasFlag(KeyModifiers.Control));
        else if (TagAt(e) is { } tag) vm.DropOnTag(tag, ids);
    }

    private Visual? HitAt(PointerEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        return top?.InputHitTest(e.GetPosition(top)) as Visual;
    }

    private SideEntry? EntryAt(PointerEventArgs e) =>
        HitAt(e)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Tag as string == "side")?.DataContext as SideEntry;

    private TagRow? TagAt(PointerEventArgs e) =>
        HitAt(e)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Tag as string == "tag")?.DataContext as TagRow;

    // ----- Boutons -----

    private void HeaderSort_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id } && Vm is { } vm && vm.SortOptions.FirstOrDefault(o => o.Id == id) is { } opt) vm.Sort = opt;
    }

    private void SelectAllShown_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && sender is CheckBox c) vm.SetAllShown(c.IsChecked == true);
        if (sender is CheckBox box && Vm is { } v2) box.IsChecked = v2.AllShownSelected;
    }

    private void Trash_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && vm.Sidebar.FirstOrDefault(s => s.Key == "trash") is { } trash) vm.OpenEntry(trash);
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer des decks", AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Decks (.zip)") { Patterns = ["*.zip"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) vm.ImportFrom(path);
    }

    private void TagName_KeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: TagRow row }) return;
        if (e.Key == Key.Enter) { Vm?.RenameTagCommand.Execute(row); e.Handled = true; }
        else if (e.Key == Key.Escape) { row.EditName = row.Name; e.Handled = true; }
    }

    private void TagName_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: TagRow row }) row.EditName = row.Name;   // un nom non validé par Entrée est abandonné
    }

    private void PreviewName_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Vm?.CommitNameCommand.Execute(null); Focus(); e.Handled = true; }
        else if (e.Key == Key.Escape && Vm is { } vm) { vm.PreviewName = vm.Preview?.Name ?? ""; Focus(); e.Handled = true; }
    }

    private void PreviewName_LostFocus(object? sender, RoutedEventArgs e) => Vm?.CommitNameCommand.Execute(null);

    // ----- Clavier -----

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        var typing = e.Source is TextBox;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.Z && !typing) { if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) vm.Redo(); else vm.Undo(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Y && !typing) { vm.Redo(); e.Handled = true; return; }
        if (typing) return;
        switch (e.Key)
        {
            case Key.A when ctrl: vm.SelectAll(); e.Handled = true; break;
            case Key.Delete when vm.HasSelection && !vm.IsTrash: vm.DeleteCommand.Execute(null); e.Handled = true; break;
            case Key.F2: vm.RequestRename(); e.Handled = true; break;
            case Key.Escape:
                if (vm.HasConfirm) vm.ConfirmNoCommand.Execute(null);
                else if (vm.HasSelection) vm.ClearSelection();
                else if (vm.HasPreview) vm.Preview = null;
                e.Handled = true; break;
            case Key.Enter when vm.Preview is { InTrash: false } p: vm.OpenCommand.Execute(p); e.Handled = true; break;
            case Key.Down or Key.Up or Key.Right or Key.Left: MovePreview(vm, e.Key is Key.Down or Key.Right ? 1 : -1, e.KeyModifiers.HasFlag(KeyModifiers.Shift)); e.Handled = true; break;
        }
    }

    /// <summary>Flèches : l'aperçu passe au deck suivant ou précédent (Maj : on le coche aussi).</summary>
    private static void MovePreview(DecksTabViewModel vm, int delta, bool extend)
    {
        if (vm.Rows.Count == 0) return;
        var i = vm.Preview is null ? -1 : vm.Rows.IndexOf(vm.Preview);
        var next = vm.Rows[Math.Clamp(i + delta, 0, vm.Rows.Count - 1)];
        if (extend) { if (vm.Preview is { } cur) cur.IsSelected = true; next.IsSelected = true; }
        vm.Preview = next;
    }
}
