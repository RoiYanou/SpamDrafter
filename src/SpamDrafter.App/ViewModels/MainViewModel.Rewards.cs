using Avalonia.Threading;
using SpamDrafter.App.Views;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.ViewModels;

/// <summary>Cloche du bandeau, récompense du Discord et contour de carte à débloquer.</summary>
public sealed partial class MainViewModel
{
    private SpamDrafter.Core.Account.AccountClient? _accounts;
    public NotificationCenter Notifications => _notifications ??= new(Path.Combine(Path.GetDirectoryName(SettingsPath)!, "notifications.json"));
    private NotificationCenter? _notifications;
    public RelayCommand ReadNotificationsCommand => _readNotifications ??= new RelayCommand(_ => Notifications.MarkRead());
    private RelayCommand? _readNotifications;
    public RelayCommand ClearNotificationsCommand => _clearNotifications ??= new RelayCommand(_ => Notifications.Clear());
    private RelayCommand? _clearNotifications;

    private readonly DispatcherTimer _rewardsTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private int _minutes;

    /// <summary>Branche la cloche sur le compte (une fois les données du jeu lues).</summary>
    private void StartRewards()
    {
        Account.Profile.Rewarded = (title, amount) => Notifications.Add("gain-" + DateTime.Now.Ticks, "✨", $"+{amount:N0} ✦ reçus", title);
        Account.Profile.AchievementsLoaded = groups => Notifications.CheckAchievements(groups.SelectMany(g => g.Items));
        Account.Profile.Look.OwnedRead = owned =>
        {
            if (owned.Contains(Cosmetics.Frame + ":" + Cosmetics.DiscordId)) UnlockDiscord();
            Notifications.CheckCosmetics(owned, code => Cosmetics.All.FirstOrDefault(c => c.Code == code)?.Name);
        };
        Account.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Account.IsConnected) || !Account.IsConnected) return;
            _ = SendDiscordAsync();
            if (Account.CanShowStats) _ = Account.Profile.LoadAchievementsAsync();
        };
        Notifications.CheckGames();
        _rewardsTimer.Tick += (_, _) =>
        {
            Notifications.CheckGames();
            // Les succès sont relus toutes les cinq minutes, sauf pendant que le joueur les regarde.
            if (++_minutes % 5 == 0 && Account.CanShowStats && SelectedTab != 9) _ = Account.Profile.LoadAchievementsAsync();
        };
        _rewardsTimer.Start();
        _ = SendDiscordAsync();
    }

    // ----- Discord : les récompenses arrivent dix secondes après le clic (le temps de le rejoindre) -----
    private bool _discordComing;

    public void DiscordClicked()
    {
        if (Settings.DiscordReward || _discordComing) return;
        _discordComing = true;
        DispatcherTimer.RunOnce(() =>
        {
            _discordComing = false;
            UnlockDiscord();
            Notifications.Add("discord", "🌈", "Merci d'avoir rejoint le Discord !",
                "Contour de carte « Multicolore » débloqué (Paramètres) et contour d'image de profil multicolore (« Mon compte », onglet « Cosmétiques »).");
            Sounds.Play(SoundKind.Harvest);
            _ = SendDiscordAsync();
        }, TimeSpan.FromSeconds(10));
    }

    private void UnlockDiscord()
    {
        if (Settings.DiscordReward) return;
        Settings.DiscordReward = true;
        Settings.TrySave(SettingsPath);
        Raise(nameof(CardFrameOptions));
        Raise(nameof(CardFrameIndex));
        CardFrameStyle.Set(Settings.CardFrame);
    }

    /// <summary>Le serveur garde la récompense sur le compte ; la redemander ne change rien.</summary>
    private async Task SendDiscordAsync()
    {
        if (!Settings.DiscordReward || Account.Token is not { } token || _accounts is null) return;
        if ((await _accounts.ClaimDiscordAsync(token)).Ok) await Account.Profile.Look.LoadAsync();
    }

    // ----- Contour des cartes -----
    private bool FrameUnlocked(string id) => id != "multicolor" || Settings.DiscordReward;
    public IReadOnlyList<string> CardFrameOptions => CardFrameStyle.Options.Select(o => FrameUnlocked(o.Id) ? o.Label : "🔒 " + o.Label).ToList();
    private string _cardFrameHint = "";
    public string CardFrameHint { get => _cardFrameHint; private set { if (Set(ref _cardFrameHint, value)) Raise(nameof(HasCardFrameHint)); } }
    public bool HasCardFrameHint => _cardFrameHint.Length > 0;
    public int CardFrameIndex
    {
        get => Math.Max(0, CardFrameStyle.Options.ToList().FindIndex(o => o.Id == (FrameUnlocked(Settings.CardFrame) ? Settings.CardFrame : "rarity")));
        set
        {
            if (value < 0) return;   // la liste se vide un instant quand elle est rechargée
            var options = CardFrameStyle.Options;
            var option = options[Math.Clamp(value, 0, options.Count - 1)];
            if (!FrameUnlocked(option.Id))
            {
                CardFrameHint = "Le contour « Multicolore » se débloque en rejoignant le Discord (bouton « Contact », en bas à gauche).";
                Dispatcher.UIThread.Post(() => Raise(nameof(CardFrameIndex)));
                return;
            }
            CardFrameHint = "";
            Settings.CardFrame = option.Id;
            CardFrameStyle.Set(option.Id);
            Raise(nameof(CardFrameIndex));
            Settings.TrySave(SettingsPath);
        }
    }
}
