using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using SpamDrafter.Core.Text;

namespace SpamDrafter.App.Views;

/// <summary>
/// Bouton « ? » à droite d'une barre de recherche : il explique la recherche avancée (guillemets, « - », « | », champs).
/// S'utilise ainsi : <c>v:SearchHelp.Kind="card"</c> (ou <c>deck</c>, <c>plain</c>) sur le TextBox de recherche.
/// </summary>
public static class SearchHelp
{
    public static readonly AttachedProperty<string?> KindProperty = AvaloniaProperty.RegisterAttached<TextBox, string?>("Kind", typeof(SearchHelp));
    public static string? GetKind(TextBox t) => t.GetValue(KindProperty);
    public static void SetKind(TextBox t, string? v) => t.SetValue(KindProperty, v);

    /// <summary>Texte d'aide des decks (champs connus de l'onglet Decks).</summary>
    public const string DeckFields = "Champs : nom, tag, carte, talent, collection, version, element, note.\nExemples : tag:rapide -carte:sylvan · note>=70 · version:1.32 element:feu";

    static SearchHelp()
    {
        KindProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            if (e.NewValue is not string kind) { box.InnerRightContent = null; return; }
            var text = kind switch
            {
                "card" => ViewModels.CardItem.SearchHelp,
                "deck" => SearchQuery.Help(DeckFields),
                _ => SearchQuery.Help(""),
            };
            var tip = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, FontSize = 12, LineHeight = 18 };
            var flyout = new Flyout { Content = tip, Placement = PlacementMode.BottomEdgeAlignedRight };
            var help = new Button
            {
                Content = new TextBlock { Text = "?", FontWeight = FontWeight.Bold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
                Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0, 0, 5, 0), CornerRadius = new CornerRadius(11),
                VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Flyout = flyout, Focusable = false, IsTabStop = false,   // le focus reste dans la barre : Espace s'y écrit au lieu de rouvrir l'aide
            };
            ToolTip.SetTip(help, "Comment fonctionne la recherche ?");
            box.InnerRightContent = help;
            // Dès qu'on tape (Espace compris), l'aide se ferme et la touche s'applique à la recherche.
            box.AddHandler(InputElement.KeyDownEvent, (_, _) => { if (flyout.IsOpen) flyout.Hide(); }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

            // Croix à gauche : vide la recherche d'un clic (toujours présente).
            var clear = new Button
            {
                Content = new TextBlock { Text = "✕", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center },
                Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(5, 0, 0, 0), CornerRadius = new CornerRadius(11),
                VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Focusable = false, IsTabStop = false,
            };
            ToolTip.SetTip(clear, "Vider la recherche");
            clear.Click += (_, _) => { box.Text = ""; box.Focus(); };
            box.InnerLeftContent = clear;
        });
    }
}
