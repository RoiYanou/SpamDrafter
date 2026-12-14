using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class AccountView : UserControl
{
    public AccountView() => InitializeComponent();

    private void Gallery_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.AccountViewModel vm || TopLevel.GetTopLevel(this) is not Window owner) return;
        new Window
        {
            Title = "Galerie des cosmétiques", Width = 860, Height = 720, Icon = owner.Icon,
            Background = owner.TryFindResource("BrushPanelSolid", owner.ActualThemeVariant, out var b) ? b as Avalonia.Media.IBrush : null,
            Content = new GalleryView(vm.Profile.AllCards.Count > 0 ? vm.Profile.AllCards[0].Id : null),
        }.Show(owner);
    }

    /// <summary>Un clic sur le fond sombre ferme la page (sauf pendant une connexion en cours).</summary>
    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is AccountViewModel { Waiting: false } vm) vm.Close();
    }

    /// <summary>Copie le code de liaison, pour le coller dans un message privé dans SPAM.</summary>
    private async void CopyCode_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not AccountViewModel { HasLinkCode: true } vm) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } presse)
        {
            await presse.SetTextAsync(vm.LinkCodeText);
            vm.NotifyCopied();
        }
    }

    /// <summary>Copie le code ami du compte « SpamDrafter », pour l'ajouter dans SPAM.</summary>
    private async void CopyFriendCode_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not AccountViewModel { HasFriendCode: true } vm) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } presse)
        {
            await presse.SetTextAsync(vm.FriendCode);
            vm.NotifyFriendCopied();
        }
    }

    private void Panel_PointerPressed(object? sender, PointerPressedEventArgs e) => e.Handled = true;
}
