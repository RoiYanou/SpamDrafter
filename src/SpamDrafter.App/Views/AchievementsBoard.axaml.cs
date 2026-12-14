using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class AchievementsBoard : UserControl
{
    public AchievementsBoard() => InitializeComponent();

    /// <summary>Clic sur un succès à récolter : le serveur verse la poussière, puis les étoiles volent vers le compteur.</summary>
    private async void Card_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: AchievementLine { CanCollect: true } line } card || DataContext is not ProfileViewModel profile) return;
        var overlay = DustHarvest.Current;
        // La position est prise avant l'appel : la liste est reconstruite pendant la récolte.
        var from = overlay is null ? null : card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), overlay);
        if (await profile.CollectAsync(line) is not { Amount: > 0 } gain) return;
        if (overlay is not null && from is { } point) overlay.Play(point, gain.Amount, gain.Balance, profile.DustShown);
        else { profile.DustShown?.Invoke(gain.Balance); Sounds.Play(SoundKind.Harvest); }
    }
}
