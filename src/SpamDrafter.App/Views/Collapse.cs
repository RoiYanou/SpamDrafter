using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace SpamDrafter.App.Views;

/// <summary>
/// Menu déroulant « à bouton » : un bouton (le titre à gauche, une flèche tout à droite) dont le contenu s'ouvre PAR-DESSUS ce qui l'entoure
/// (cartes, liste de decks…), sur un fond semi-transparent, de la largeur du bouton. La flèche montre toujours le sens d'ouverture
/// (<see cref="OpensUp"/> : vers le haut) et se retourne quand le menu est ouvert.
/// </summary>
public sealed class Collapse : ContentControl
{
    public static readonly StyledProperty<object?> HeaderProperty = AvaloniaProperty.Register<Collapse, object?>(nameof(Header));
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<Collapse, bool>(nameof(IsOpen));
    public static readonly StyledProperty<double> MenuWidthProperty = AvaloniaProperty.Register<Collapse, double>(nameof(MenuWidth), double.NaN);
    public static readonly StyledProperty<bool> AlignRightProperty = AvaloniaProperty.Register<Collapse, bool>(nameof(AlignRight));
    public static readonly StyledProperty<Thickness> ButtonPaddingProperty = AvaloniaProperty.Register<Collapse, Thickness>(nameof(ButtonPadding), new Thickness(12, 8));
    public static readonly StyledProperty<bool> ShowArrowProperty = AvaloniaProperty.Register<Collapse, bool>(nameof(ShowArrow), true);
    /// <summary>Faux : le bouton n'a pas de flèche (boutons des talents).</summary>
    public bool ShowArrow { get => GetValue(ShowArrowProperty); set => SetValue(ShowArrowProperty, value); }
    public static readonly StyledProperty<bool> OpensUpProperty = AvaloniaProperty.Register<Collapse, bool>(nameof(OpensUp));
    /// <summary>Largeur voulue du menu ouvert (au minimum celle du bouton) ; vide = celle du bouton.</summary>
    public double MenuWidth { get => GetValue(MenuWidthProperty); set => SetValue(MenuWidthProperty, value); }
    /// <summary>Vrai : le menu s'aligne sur le bord droit du bouton (bouton placé à droite de l'écran).</summary>
    public bool AlignRight { get => GetValue(AlignRightProperty); set => SetValue(AlignRightProperty, value); }
    public Thickness ButtonPadding { get => GetValue(ButtonPaddingProperty); set => SetValue(ButtonPaddingProperty, value); }
    private PlacementMode Place => OpensUp ? (AlignRight ? PlacementMode.TopEdgeAlignedRight : PlacementMode.TopEdgeAlignedLeft) : (AlignRight ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.BottomEdgeAlignedLeft);
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    /// <summary>Vrai : le menu s'ouvre vers le haut (menu placé en bas de son panneau).</summary>
    public bool OpensUp { get => GetValue(OpensUpProperty); set => SetValue(OpensUpProperty, value); }

    protected override Type StyleKeyOverride => typeof(ContentControl);

    private Ico? _arrow;
    private Border? _frame;
    private Popup? _popup;

    public Collapse()
    {
        Template = new FuncControlTemplate<Collapse>((owner, _) =>
        {
            var title = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center };
            title.Bind(ContentPresenter.ContentProperty, new Binding(nameof(Header)) { Source = owner });
            _arrow = new Ico { Width = 14, Height = 14 };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            row.Children.Add(title);
            Grid.SetColumn(_arrow, 1);
            row.Children.Add(_arrow);
            if (!owner.ShowArrow) { _arrow.IsVisible = false; row.ColumnSpacing = 0; }
            var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = ButtonPadding };
            button.Bind(Button.PaddingProperty, new Binding(nameof(ButtonPadding)) { Source = owner });
            button.Click += (_, _) => IsOpen = !IsOpen;
            // Les classes posées sur le menu habillent aussi son bouton (boutons des talents dans la fiche d'une carte).
            void CopyClasses() { foreach (var c in owner.Classes.Where(c => !c.StartsWith(':') && !button.Classes.Contains(c)).ToList()) button.Classes.Add(c); }
            CopyClasses();
            owner.Classes.CollectionChanged += (_, _) => CopyClasses();

            var body = new ContentPresenter { Margin = new Thickness(0) };
            body.Bind(ContentPresenter.ContentProperty, new Binding(nameof(Content)) { Source = owner });
            body.Bind(ContentPresenter.ContentTemplateProperty, new Binding(nameof(ContentTemplate)) { Source = owner });
            var frame = _frame = new Border
            {
                Child = body, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5),
                // Pas d'ombre : le menu est dessiné dans un rectangle qui la couperait net, ce qui ferait des coins carrés.
                Padding = new Thickness(4),
            };
            var scaleBox = new LayoutTransformControl { Child = frame };
            var popup = new Popup
            {
                PlacementTarget = button, IsLightDismissEnabled = false, OverlayInputPassThroughElement = button,
                Child = scaleBox,
            };
            popup.Bind(Popup.IsOpenProperty, new Binding(nameof(IsOpen)) { Source = owner, Mode = BindingMode.TwoWay });
            // Le menu a la largeur (et l'échelle) du bouton ; il s'ouvre au-dessus ou au-dessous selon le sens voulu.
            popup.Opened += (_, _) => { OverlayMenu.FreeOutside(popup, button, () => IsOpen = false); OverlayMenu.StyleFrame(this, frame); OverlayMenu.Fit(button, scaleBox, frame, MenuWidth); };
            popup.Placement = Place;
            _popup = popup;
            // Un changement de thème pendant que le menu est ouvert (réglage « Thème de couleur ») recolore aussi son cadre.
            void Recolour() => OverlayMenu.StyleFrame(this, frame);
            popup.Opened += (_, _) => { ThemeManager.Changed -= Recolour; ThemeManager.Changed += Recolour; };
            popup.Closed += (_, _) => ThemeManager.Changed -= Recolour;
            Refresh();
            button.VerticalAlignment = VerticalAlignment.Stretch;
            var panel = new Grid();
            panel.Children.Add(button);
            panel.Children.Add(popup);
            return panel;
        });
    }

    private void Refresh()
    {
        if (_arrow is null) return;
        // Fermé : la flèche montre le sens d'ouverture ; ouvert : elle montre le sens de fermeture.
        _arrow.Glyph = OpensUp != IsOpen ? "▴" : "▾";
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == OpensUpProperty || change.Property == AlignRightProperty) && _popup is not null) _popup.Placement = Place;
        if (change.Property == IsOpenProperty || change.Property == OpensUpProperty) Refresh();
    }
}
