using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SpamDrafter.App.Views;

/// <summary>
/// Défilement à la souris pour toutes les listes de la fenêtre : bouton gauche enfoncé sur une liste qui déborde, on glisse de haut en bas et
/// elle suit la souris (avec une légère inertie, voir <see cref="ScrollInertia"/>). Le glissement ne démarre qu'après quelques pixels vers le haut
/// ou le bas. Dans les listes (<see cref="ListBox"/>), le clic gauche ne choisit plus l'élément à l'appui mais au relâchement, s'il n'y a pas
/// eu de glissement : on peut donc faire défiler sans rien sélectionner ni ouvrir. Les boutons, champs de
/// texte, listes déroulantes, curseurs, barres de défilement et zones qui gèrent leur propre glissement (<see cref="DisabledProperty"/>)
/// ne sont pas touchés ; les listes de cartes des onglets de deck et la Bibliothèque ont leur propre version (<see cref="CardGridPanel"/>).
/// </summary>
public static class DragScroll
{
    public static readonly AttachedProperty<bool> DisabledProperty = AvaloniaProperty.RegisterAttached<Control, Control, bool>("DragScrollDisabled", false);
    /// <summary>Vrai : pas de défilement par glissement sur ce contrôle (il gère déjà son propre glissement).</summary>
    public static void SetDisabled(Control c, bool value) => c.SetValue(DisabledProperty, value);
    public static bool GetDisabled(Control c) => c.GetValue(DisabledProperty);

    /// <summary>Vrai (liste de decks) : un clic sur l'élément déjà choisi le désélectionne.</summary>
    public static readonly AttachedProperty<bool> ToggleSelectionProperty = AvaloniaProperty.RegisterAttached<Control, Control, bool>("DragScrollToggleSelection", false);
    public static void SetToggleSelection(Control c, bool value) => c.SetValue(ToggleSelectionProperty, value);
    public static bool GetToggleSelection(Control c) => c.GetValue(ToggleSelectionProperty);

    /// <summary>Vrai sur un bouton qui occupe toute une ligne de liste : on peut faire défiler en partant de lui. Un clic sans glisser agit
    /// comme avant ; dès que le défilement démarre, le bouton perd la souris et ne se déclenche pas.</summary>
    public static readonly AttachedProperty<bool> ThroughProperty = AvaloniaProperty.RegisterAttached<Control, Control, bool>("DragScrollThrough", false);
    public static void SetThrough(Control c, bool value) => c.SetValue(ThroughProperty, value);
    public static bool GetThrough(Control c) => c.GetValue(ThroughProperty);

    static DragScroll()
    {
        // Avant que la liste ne s'en occupe (descente de l'événement) : le choix de l'élément est repoussé au relâchement.
        InputElement.PointerPressedEvent.AddClassHandler<ListBox>(OnListPressed, RoutingStrategies.Tunnel);
        InputElement.PointerPressedEvent.AddClassHandler<Slider>(OnSliderPressed, RoutingStrategies.Tunnel);
    }

    private const double Threshold = 6;
    private static readonly ScrollInertia Inertia = new();

    // État du geste en cours (un seul à la fois : une seule souris).
    private static ScrollViewer? _target;
    private static Point _pressedAt;
    private static double _pressedOffset;
    private static bool _active;
    private static ListBox? _pendingList;      // liste dont le choix attend le relâchement
    private static Control? _pendingItem;
    private static int _pendingClicks;
    private static Slider? _pendingSlider;     // curseur dont la valeur attend le relâchement

    public static void Attach(TopLevel top)
    {
        top.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Reset(), RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => Inertia.Stop(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static bool IsInteractive(Visual v) =>
        v is Avalonia.Controls.Button or TextBox or ComboBox or Slider or ScrollBar or Thumb or GridSplitter or MenuItem or ToggleSwitch
            or NumericUpDown or CardGridPanel || (v is Control c && GetDisabled(c));

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        Inertia.Stop();
        Reset();
        _pendingList = null; _pendingItem = null; _pendingSlider = null;
        if (e.Pointer.Type != PointerType.Mouse || !e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || e.Source is not Visual source) return;
        ScrollViewer? target = null;
        // Du plus profond au plus haut : on s'arrête sur un contrôle qui gère son propre clic ou glissement, sinon on prend la première liste qui déborde.
        foreach (var v in source.GetSelfAndVisualAncestors())
        {
            if (v is RepeatButton && v.FindAncestorOfType<Slider>() is not null) continue;   // la barre d'un curseur : on peut en partir pour faire défiler
            if (v is Slider) continue;                                                                                  // (la poignée, elle, s'arrête plus haut : IsInteractive)
            if (IsInteractive(v) && !(v is Control through && GetThrough(through))) return;
            if (target is null && v is ScrollViewer sv && sv.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled && sv.Extent.Height > sv.Viewport.Height + 1)
                target = sv;
        }
        if (target is null) return;
        _target = target;
        _pressedAt = e.GetPosition(target);
        _pressedOffset = target.Offset.Y;
    }

    /// <summary>Appui gauche dans une liste : l'élément visé est retenu, mais pas encore choisi (voir <see cref="OnReleased"/>).</summary>
    private static void OnListPressed(ListBox list, PointerPressedEventArgs e)
    {
        if (e.Handled || e.Pointer.Type != PointerType.Mouse || e.KeyModifiers != KeyModifiers.None || list.SelectionMode != SelectionMode.Single) return;
        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed || e.Source is not Visual source) return;
        if (list.FindAncestorOfType<CardGridPanel>() is not null) return;   // les listes de cartes ont leur propre gestion
        Control? item = null;
        foreach (var v in source.GetSelfAndVisualAncestors())
        {
            if (ReferenceEquals(v, list)) break;
            if (IsInteractive(v)) return;   // bouton, champ de texte… : leur clic habituel
            if (item is null && v is ListBoxItem li) item = li;
        }
        if (item is null || list.IndexFromContainer(item) < 0) return;
        _pendingList = list; _pendingItem = item; _pendingClicks = e.ClickCount;
        list.Focus();
        e.Handled = true;   // la liste ne choisit pas l'élément à l'appui
    }

    /// <summary>Appui gauche sur la barre d'un curseur (pas sur sa poignée) : la valeur n'est changée qu'au relâchement.</summary>
    private static void OnSliderPressed(Slider slider, PointerPressedEventArgs e)
    {
        if (e.Handled || e.Pointer.Type != PointerType.Mouse || !e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed || e.Source is not Visual source) return;
        if (source.GetSelfAndVisualAncestors().TakeWhile(v => !ReferenceEquals(v, slider)).Any(v => v is Thumb)) return;   // la poignée se glisse comme d'habitude
        if (slider.FindDescendantOfType<Track>() is null) return;
        _pendingSlider = slider;
        slider.Focus();
        e.Handled = true;
    }

    private static void Activate(ListBox list, Control item, int clicks)
    {
        var index = list.IndexFromContainer(item);
        if (index < 0) return;
        if (clicks <= 1 && GetToggleSelection(list) && list.SelectedIndex == index) list.SelectedItem = null;   // un clic sur le deck déjà choisi le désélectionne
        else list.SelectedIndex = index;
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_target is null) return;
        var at = e.GetPosition(_target);
        var dx = at.X - _pressedAt.X; var dy = at.Y - _pressedAt.Y;
        if (!_active)
        {
            if (Math.Abs(dy) < Threshold || Math.Abs(dy) <= Math.Abs(dx)) return;   // un mouvement de côté ou minuscule n'est pas un défilement
            _active = true;
            e.Pointer.Capture(_target);
            Inertia.Begin(_target);
        }
        _target.Offset = new Vector(_target.Offset.X, Math.Max(0, _pressedOffset - dy));   // la liste suit la souris
        Inertia.Move();
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var was = _active;
        if (_pendingList is { } list && _pendingItem is { } item)
        {
            // Relâché sur l'élément visé, sans avoir fait défiler : c'est maintenant que le clic prend effet.
            var clicks = _pendingClicks;
            _pendingList = null; _pendingItem = null;
            if (!was && TopLevel.GetTopLevel(list) is not null && new Rect(item.Bounds.Size).Contains(e.GetPosition(item))) Activate(list, item, clicks);
        }
        if (_pendingSlider is { } slider)
        {
            _pendingSlider = null;
            if (!was && TopLevel.GetTopLevel(slider) is not null && slider.FindDescendantOfType<Track>() is { } track && new Rect(slider.Bounds.Size).Contains(e.GetPosition(slider)))
                slider.Value = Math.Clamp(track.ValueFromPoint(e.GetPosition(track)), slider.Minimum, slider.Maximum);
        }
        var captured = e.Pointer.Captured == _target;
        if (was) Inertia.Release();
        if (captured) e.Pointer.Capture(null);
        Reset();
    }

    private static void Reset()
    {
        _target = null; _active = false;
    }
}
