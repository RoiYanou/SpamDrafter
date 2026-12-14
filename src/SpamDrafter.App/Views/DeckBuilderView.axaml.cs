using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia;
using Avalonia.VisualTree;
using SpamDrafter.Core.Decks;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class DeckBuilderView : UserControl
{
    // ----- Glisser-déposer dans « Deck en cours » (02/12/2026) -----
    private SlotViewModel? _pressedSlot;
    private Point _pressedAt;
    private bool _dragging;

    private void WireSlotDrag()
    {
        SlotsList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (DataContext is not DeckBuilderViewModel vm) return;
            var props = e.GetCurrentPoint(SlotsList).Properties;
            // Clic droit pendant un déplacement : on annule, la carte revient à sa place.
            if (_dragging && props.IsRightButtonPressed)
            {
                vm.CancelDrag();
                DragGhost.Hide();
                _dragging = false; _pressedSlot = null;
                e.Pointer.Capture(null);
                e.Handled = true;
                return;
            }
            if (!props.IsLeftButtonPressed) return;
            var source = e.Source as Visual;
            if (source?.FindAncestorOfType<Button>() is not null || source?.FindAncestorOfType<ComboBox>() is not null) return;   // ✕ et talent : leur clic habituel
            _pressedSlot = SlotAt(e.GetPosition(SlotsList));
            _pressedAt = e.GetPosition(SlotsList);
        }, RoutingStrategies.Tunnel);

        SlotsList.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (DataContext is not DeckBuilderViewModel vm || _pressedSlot is null) return;
            var at = e.GetPosition(SlotsList);
            if (!_dragging)
            {
                if (Math.Abs(at.X - _pressedAt.X) + Math.Abs(at.Y - _pressedAt.Y) < 8) return;   // un simple clic ne déplace rien
                if (!vm.BeginDrag(_pressedSlot)) { _pressedSlot = null; return; }
                _dragging = true;
                e.Pointer.Capture(SlotsList);
                DragGhost.Show(this, _pressedSlot.Card, new Size(112, 165), e);   // la carte, en fantôme, suit le curseur
            }
            DragGhost.Move(e);
            if (IndexAt(at) is int target) vm.DragTo(target);
        }, RoutingStrategies.Tunnel);

        SlotsList.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            if (_dragging && DataContext is DeckBuilderViewModel vm) vm.EndDrag();
            if (_dragging) e.Pointer.Capture(null);
            DragGhost.Hide();
            _dragging = false; _pressedSlot = null;
        }, RoutingStrategies.Tunnel);

        SlotsList.AddHandler(PointerCaptureLostEvent, (_, _) =>
        {
            if (_dragging && DataContext is DeckBuilderViewModel vm) vm.EndDrag();
            DragGhost.Hide();
            _dragging = false; _pressedSlot = null;
        });
    }

    /// <summary>La case (et sa carte) sous ce point de la liste, ou null.</summary>
    private SlotViewModel? SlotAt(Point p) => IndexAt(p) is int i && DataContext is DeckBuilderViewModel vm && i < vm.Slots.Count ? vm.Slots[i] : null;

    /// <summary>Numéro de la case sous ce point (la plus proche si le point tombe entre deux cases).</summary>
    private int? IndexAt(Point p)
    {
        int? best = null; var bestDistance = double.MaxValue;
        var index = 0;
        foreach (var container in SlotsList.GetRealizedContainers())
        {
            var i = SlotsList.IndexFromContainer(container);
            if (container.TranslatePoint(new Point(0, 0), SlotsList) is { } origin)
            {
                var rect = new Rect(origin, container.Bounds.Size);
                if (rect.Contains(p)) return i;
                var d = Math.Abs(rect.Center.X - p.X) + Math.Abs(rect.Center.Y - p.Y);
                if (d < bestDistance) { bestDistance = d; best = i; }
            }
            index++;
        }
        return _dragging ? best : null;
    }

    private DeckBuilderViewModel? _wired;

    public DeckBuilderView()
    {
        InitializeComponent();
        PanelLayout.Attach(RootGrid, "builder");
        Picker.CardActivated += (_, _) => (DataContext as DeckBuilderViewModel)?.AddCommand.Execute(null);
        Picker.DropTarget = DeckZone;   // glisser une carte de côté et la déposer sur le deck
        WireSlotDrag();
        DragScroll.SetDisabled(SlotsList, true);   // les cartes du deck se déplacent par glisser-déposer
        // Un clic droit sur un deck l'ouvre directement dans « Deck en cours » ; un clic gauche sur le deck déjà présélectionné le désélectionne
        // (au relâchement, voir DragScroll).
        DragScroll.SetToggleSelection(DeckList, true);
        DeckList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (DataContext is DeckBuilderViewModel rvm && e.GetCurrentPoint(DeckList).Properties.IsRightButtonPressed
                && (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>() is { DataContext: Deck rightClicked })
            {
                rvm.OpenDeckCommand.Execute(rightClicked);
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DeckSearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is DeckBuilderViewModel vm) { vm.DeckFilter = ""; e.Handled = true; }
        };
        DataContextChanged += (_, _) =>
        {
            if (_wired is not null) { _wired.ClipboardWriteRequested -= OnClipboardWrite; _wired.ValidationFailed -= OnValidationFailed; }
            _wired = DataContext as DeckBuilderViewModel;
            if (_wired is not null) { _wired.ClipboardWriteRequested += OnClipboardWrite; _wired.ValidationFailed += OnValidationFailed; }
        };
    }

    private void OnValidationFailed() => Shake.Run(NameBox);

    /// <summary>Un emoji choisi dans la liste (le paramètre vide = aucun emoji).</summary>
    private void Emoji_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DeckBuilderViewModel vm && sender is Button { Tag: string emoji }) vm.DeckEmoji = emoji;
        EmojiButton.IsOpen = false;
    }

    private void Present_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DeckBuilderViewModel vm) return;
        var chips = vm.PresentationChips();
        if (!chips.Any(c => c.HasCard)) { vm.Notify("Ajoute au moins une carte pour présenter le deck."); return; }
        new PresentationWindow(vm.PresentationTitle, chips, vm.PresentationLook, vm.SavePresentationLook).Show(TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException());
    }

    private async void OnClipboardWrite(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    /// <summary>Bouton « Coller un deck… » : lit le texte du presse-papiers (voir « Copier le deck »).</summary>
    private async void Paste_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DeckBuilderViewModel vm) return;
        var text = TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
        if (string.IsNullOrWhiteSpace(text)) { vm.ImportText(""); return; }
        vm.ImportText(text);
    }

    /// <summary>Bouton « Sauvegarder mes decks… » : tous les decks dans un fichier .zip.</summary>
    private async void Backup_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DeckBuilderViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Sauvegarder mes decks",
            SuggestedFileName = DeckBackup.SuggestedName(DateTime.Now),
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("Sauvegarde de decks (.zip)") { Patterns = ["*.zip"] }],
        });
        if (file?.TryGetLocalPath() is { } path) vm.BackupDecks(path);
    }

    /// <summary>Bouton « Restaurer des decks… » : ajoute les decks d'un .zip (rien n'est supprimé).</summary>
    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DeckBuilderViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Restaurer des decks",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Sauvegarde de decks (.zip)") { Patterns = ["*.zip"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) vm.RestoreDecks(path);
    }
}
