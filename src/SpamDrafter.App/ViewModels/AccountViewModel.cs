using System.Diagnostics;
using System.IO;
using Avalonia.Threading;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.ViewModels;

/// <summary>
/// Page « Compte », par-dessus l'onglet en cours : accord puis connexion avec Steam, ou compte connecté (déconnexion,
/// suppression). Sans compte, rien ne change dans l'application et aucun appel au serveur n'est fait.
/// </summary>
public sealed class AccountViewModel : ViewModelBase
{
    private readonly AccountClient _client;
    private readonly string _sessionPath;
    private AccountSession? _session;
    private CancellationTokenSource? _loginCts;
    private readonly CloudSync _sync;
    private readonly string _syncRoot;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _syncing, _consentNeeded;

    public AccountViewModel(AccountClient client, string sessionPath, CloudSync sync)
    {
        _client = client;
        _sync = sync;
        _syncRoot = Path.GetDirectoryName(sessionPath)!;
        _sessionPath = sessionPath;
        _session = AccountSession.Load(sessionPath);
        OpenCommand = new RelayCommand(_ =>
        {
            Message = ""; ConfirmingDelete = false; IsOpen = true; _ = LoadBotAsync(); _ = StartLinkingAsync();
            SetCosmeticsTab(false);
            if (CanShowStats) _ = Profile!.LoadAsync();   // pour la case « profil visible »
            else if (IsConnected) _ = Profile!.Look.LoadAsync();
        });
        AccountTabCommand = new RelayCommand(_ => SetCosmeticsTab(false));
        CosmeticsTabCommand = new RelayCommand(_ => SetCosmeticsTab(true));
        CloseCommand = new RelayCommand(_ => Close());
        LoginCommand = new RelayCommand(_ => _ = LoginAsync(), _ => Accepted && !Waiting);
        CancelLoginCommand = new RelayCommand(_ => _loginCts?.Cancel());
        LogoutCommand = new RelayCommand(_ => _ = LogoutAsync(), _ => !Busy);
        AskDeleteCommand = new RelayCommand(_ => { ConfirmingDelete = true; Message = ""; });
        CancelDeleteCommand = new RelayCommand(_ => ConfirmingDelete = false);
        DeleteCommand = new RelayCommand(_ => { if (CanDelete) _ = DeleteAsync(); }, _ => !Busy);
        NewCodeCommand = new RelayCommand(_ => _ = StartLinkingAsync(force: true), _ => !Busy);
        UnlinkCommand = new RelayCommand(_ => _ = UnlinkAsync(), _ => !Busy);
        AcceptBackupCommand = new RelayCommand(_ => _ = AcceptBackupAsync(), _ => !Busy);
        AcceptUsageCommand = new RelayCommand(_ => _ = AcceptBackupAsync(AccountConsent.UsageVersion), _ => !Busy);
        RestartCommand = new RelayCommand(_ => RestartRequested?.Invoke());
        AcceptNewCommand = new RelayCommand(_ => _ = AcceptBackupAsync(AccountConsent.Version), _ => !Busy);
        _timer.Tick += (_, _) => _ = RefreshNowAsync();
        _soon.Tick += (_, _) => { _soon.Stop(); _ = SyncAsync(); };
        _timer.Start();
        Profile = new ProfileViewModel(client, () => _session?.Token);
        ShowAccountCommand = new RelayCommand(_ => Page = 0);
        ShowStatsCommand = new RelayCommand(_ => EnterStats());
        ShowPlayersCommand = new RelayCommand(_ => Page = 2);
        SearchProfileCommand = new RelayCommand(_ =>
        {
            if (string.IsNullOrWhiteSpace(Profile.Query)) return;
            Profile.BackCommand.Execute(null);   // un profil déjà ouvert laisse la place aux résultats
            Page = 2;
            Profile.SearchCommand.Execute(null);
        });
        ShowAchievementsCommand = new RelayCommand(_ => EnterAchievements());
    }
    /// <summary>Envoie la sauvegarde puis relit les succès (minuterie, et retour sur la fenêtre après une partie).</summary>
    public async Task RefreshNowAsync()
    {
        await SyncAsync();
        if (CanShowStats) await Profile.RefreshAchievementsAsync();
    }

    /// <summary>L'onglet « Statistiques » est affiché : charge le profil si le compte est relié.</summary>
    /// <summary>La page des statistiques revient tout en haut (bouton du bandeau).</summary>
    public event Action? TopRequested;
    public void ScrollStatsToTop() => TopRequested?.Invoke();
    public void EnterStats() { Page = 1; if (CanShowStats) { _ = Profile.LoadAsync(); _ = Profile.Look.LoadAsync(); _ = Profile.LoadAchievementsAsync(); if (Pins is not null) _ = Pins.ReloadAsync(); } }
    /// <summary>Ce joueur SPAM a-t-il un compte SpamDrafter ? null : pas de réponse (hors connexion, serveur injoignable).</summary>
    public async Task<bool?> HasSpamDrafterAsync(string pseudo)
    {
        if (_session is not { } s) return false;
        var r = await _client.DuelOpponentAsync(s.Token, pseudo);
        return r.Ok && r.Value is { } a ? a.Registered : null;
    }

    /// <summary>L'onglet « Succès » est affiché : charge les succès si le compte est relié.</summary>
    public void EnterAchievements() { Page = 3; if (CanShowStats) _ = Profile.LoadAchievementsAsync(); }
    private Avalonia.Media.Imaging.Bitmap? _avatarImage;
    /// <summary>Image de profil SPAM du joueur connecté (null : l'icône par défaut reste affichée).</summary>
    public Avalonia.Media.Imaging.Bitmap? AvatarImage { get => _avatarImage; set { if (Set(ref _avatarImage, value)) { Raise(nameof(HasAvatar)); Raise(nameof(NoAvatar)); } } }
    public bool HasAvatar => _avatarImage is not null;
    public bool NoAvatar => _avatarImage is null;
    public RelayCommand ShowAchievementsCommand { get; }
    public bool IsAchievementsPage => IsConnected && Page == 3;

    /// <summary>Jeton de la session (null : pas connecté).</summary>
    public string? Token => _session?.Token;
    /// <summary>Jeton seulement si le joueur a accepté le suivi de l'utilisation (accord version 4).</summary>
    public string? UsageToken => _session is { } s && s.Account.ConsentVersion >= AccountConsent.UsageVersion ? s.Token : null;
    /// <summary>Compte créé avant ce suivi : le texte lui est présenté, il choisit.</summary>
    public bool NeedsUsageConsent => _session is not null && !NeedsBackupConsent && _session.Account.ConsentVersion < AccountConsent.UsageVersion;
    public string UsageText => AccountConsent.Sections[3].Text;
    /// <summary>Les pin's du joueur (compteurs et vitrine sur la page des statistiques).</summary>
    public PinsViewModel? Pins
    {
        get => _pins;
        set
        {
            if (!Set(ref _pins, value) || value is null) return;
            // La page « Mes statistiques » montre la vitrine et les compteurs de l'onglet Pin's.
            Profile.PinSlots = value.Showcase;
            Profile.PickPinCommand = value.PickCommand;
            Profile.PinDonutOf = points => new Donut("Pin's obtenus", points, (long)value.Total * SpamDrafter.Core.Pins.PinCollection.CrystalPoints, "#5BE37D");
            value.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PinsViewModel.Obtained)) Profile.PinDonut = value.Obtained;
                if (e.PropertyName == nameof(PinsViewModel.Counts)) Profile.PinCounts = value.Counts;
            };
            Profile.PinDonut = value.Obtained;
            Profile.PinCounts = value.Counts;
        }
    }
    private PinsViewModel? _pins;

    // ----- Statistiques et profils -----
    public ProfileViewModel Profile { get; }
    public RelayCommand ShowAccountCommand { get; }
    public RelayCommand ShowStatsCommand { get; }
    public RelayCommand ShowPlayersCommand { get; }
    public RelayCommand SearchProfileCommand { get; }
    public int Page
    {
        get => _page;
        private set { if (Set(ref _page, value)) RaisePage(); }
    }
    private int _page;
    // La fenêtre « Compte » s'ouvre par-dessus n'importe quelle page : son contenu ne dépend pas de la page affichée.
    public bool IsAccountPage => IsConnected;
    private bool _cosmeticsTab;
    public bool IsAccountTab => IsConnected && !_cosmeticsTab;
    public bool IsCosmeticsTab => IsConnected && _cosmeticsTab;
    public RelayCommand AccountTabCommand { get; }
    public RelayCommand CosmeticsTabCommand { get; }
    private void SetCosmeticsTab(bool on) { _cosmeticsTab = on; Raise(nameof(IsAccountTab)); Raise(nameof(IsCosmeticsTab)); }
    public bool IsStatsPage => IsConnected && Page == 1;
    public bool IsPlayersPage => IsConnected && Page == 2;
    /// <summary>Compte créé avant les statistiques : il faut accepter le nouvel accord.</summary>
    public bool NeedsStatsConsent => _session is not null && _session.Account.ConsentVersion < AccountConsent.StatsVersion;
    public string StatsConsentText => AccountConsent.Sections[2].Text;
    public bool CanShowStats => IsSpamLinked && !NeedsStatsConsent;
    public bool StatsNeedLink => IsSpamUnlinked && !NeedsStatsConsent;

    private void RaisePage()
    {
        foreach (var p in new[] { nameof(IsAccountPage), nameof(IsAccountTab), nameof(IsCosmeticsTab), nameof(IsStatsPage), nameof(IsPlayersPage), nameof(IsAchievementsPage), nameof(NeedsStatsConsent),
                     nameof(CanShowStats), nameof(StatsNeedLink) }) Raise(p);
    }

    // ----- Sauvegarde en ligne -----
    public RelayCommand AcceptBackupCommand { get; }
    public RelayCommand AcceptUsageCommand { get; }
    public RelayCommand RestartCommand { get; }

    /// <summary>Un nouvel accord depuis la création du compte (lecture des decks, bandeau visible des autres).</summary>
    public bool NeedsNewConsent => _session is not null && !NeedsStatsConsent && _session.Account.ConsentVersion < AccountConsent.Version;
    private bool NeedsDecks => _session is not null && _session.Account.ConsentVersion < AccountConsent.DeckVersion;
    public string NewConsentTitle => NeedsDecks ? "Active les challenges" : "Du nouveau sur ton profil";
    /// <summary>Seulement les passages qui changent pour ce compte.</summary>
    public string NewConsentText => string.Join("\n\n", (NeedsDecks ? new[] { 1, 2, 3, 4 } : new[] { 2 }).Select(i => AccountConsent.Sections[i].Text));
    public RelayCommand AcceptNewCommand { get; }
    /// <summary>Le joueur veut redémarrer pour retrouver les données reçues (la fenêtre s'en charge).</summary>
    public event Action? RestartRequested;

    /// <summary>Compte créé avant la sauvegarde en ligne : il faut accepter le nouvel accord pour l'activer.</summary>
    public bool NeedsBackupConsent => _session is not null && (_consentNeeded || _session.Account.ConsentVersion < AccountConsent.BackupVersion);
    public bool IsBackupOn => _session is not null && !NeedsBackupConsent;
    public string BackupText => AccountConsent.Sections[1].Text;
    public string SyncText { get => _syncText; private set => Set(ref _syncText, value); }
    private string _syncText = "Sauvegarde en attente…";
    public bool HasPendingData { get => _hasPendingData; private set => Set(ref _hasPendingData, value); }
    private bool _hasPendingData;

    /// <summary>Quelque chose vient de changer : envoi dans quelques secondes.</summary>
    public void SyncSoon() { _soon.Stop(); _soon.Start(); }

    private async Task SyncAsync()
    {
        if (_syncing || _session is not { } s || NeedsBackupConsent) return;
        _syncing = true;
        try
        {
            var r = await _sync.SyncAsync(s.Token, s.Account.Id);
            if (_session?.Token != s.Token) { CloudSync.Forget(_syncRoot); return; }   // déconnecté entre-temps
            if (r.Status == AccountCallStatus.Unauthorized) { Forget(); Message = "Ta session a expiré : reconnecte-toi."; return; }
            if (r.Status == AccountCallStatus.Forbidden) { _consentNeeded = true; RaiseState(); return; }
            HasPendingData = r.Pending > 0;
            SyncText = !r.Ok ? "Serveur injoignable : tes changements partiront dès qu'il répondra."
                : r.Failed > 0 ? "Sauvegarde incomplète : nouvel essai dans un instant."
                : $"Sauvegarde à jour ({DateTime.Now:HH:mm}).";
        }
        finally { _syncing = false; }
    }

    /// <param name="version">Jamais plus que ce dont le texte affiché parle : accepter la sauvegarde n'accepte pas le suivi.</param>
    private async Task AcceptBackupAsync(int version = AccountConsent.StatsVersion)
    {
        if (_session is not { } s) return;
        version = Math.Max(version, s.Account.ConsentVersion);
        Busy = true;
        var r = await _client.AcceptConsentAsync(s.Token, version);
        Busy = false;
        if (!r.Ok) { Message = Explain(r.Status); return; }
        _consentNeeded = false;
        _session = s with { Account = s.Account with { ConsentVersion = version } };
        _session.Save(_sessionPath);
        RaiseState();
        if (Page == 1 && CanShowStats) _ = Profile.LoadAsync();
        if (Page == 3 && CanShowStats) _ = Profile.LoadAchievementsAsync();
        await SyncAsync();
    }

    public RelayCommand OpenCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand LoginCommand { get; }
    public RelayCommand CancelLoginCommand { get; }
    public RelayCommand LogoutCommand { get; }
    public RelayCommand AskDeleteCommand { get; }
    public RelayCommand CancelDeleteCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand NewCodeCommand { get; }
    public RelayCommand UnlinkCommand { get; }

    /// <summary>Compte SPAM du bot, auquel le joueur envoie une demande d'ami (le serveur donne son code ami).</summary>
    private string BotName => _bot?.Name is { Length: > 0 } n ? n : "SpamDrafter";
    private BotInfo? _bot;
    public string FriendCode => _bot?.FriendCode ?? "";
    public bool HasFriendCode => FriendCode.Length > 0;
    /// <summary>Le bouton dit « Copié ! » un instant.</summary>
    public string FriendCopyText { get => _friendCopyText; private set => Set(ref _friendCopyText, value); }
    private string _friendCopyText = "Copier";
    public async void NotifyFriendCopied()
    {
        FriendCopyText = "Copié !";
        await Task.Delay(TimeSpan.FromSeconds(2));
        FriendCopyText = "Copier";
    }
    public string LinkStepAdd => HasFriendCode
        ? $"1. Dans SPAM, ajoute le joueur « {BotName} » en ami (code ami : {FriendCode})."
        : $"1. Dans SPAM, ajoute le joueur « {BotName} » en ami.";

    public string ConsentTitle => AccountConsent.Title;
    public IReadOnlyList<ConsentSection> ConsentSections { get; } =
        AccountConsent.Sections.Select(s => new ConsentSection(s.Heading, s.Text)).ToList();

    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }
    private bool _isOpen;

    public bool IsConnected => _session is not null;
    public bool IsDisconnected => _session is null && !Waiting;
    public string NavLabel => IsConnected ? "Mon compte" : "Connexion";
    public string SteamId => _session?.Account.SteamId ?? "";
    public string CreatedText => _session is null ? "" : "Compte créé le " + _session.Account.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy");
    public bool IsSpamLinked => _session?.Account.Spam is not null;
    public bool IsSpamUnlinked => _session is not null && _session.Account.Spam is null;
    public string SpamPseudo => _session?.Account.Spam?.Pseudo ?? "";
    public string SpamLinkedText => _session?.Account.Spam is { } l ? "Relié le " + l.LinkedAt.ToLocalTime().ToString("dd/MM/yyyy") : "";

    /// <summary>Code à envoyer au bot ; vide tant qu'il n'est pas obtenu ou une fois expiré.</summary>
    public string LinkCodeText
    {
        get => _linkCodeText;
        private set { if (Set(ref _linkCodeText, value)) { Raise(nameof(HasLinkCode)); Raise(nameof(LinkCodeHint)); } }
    }
    private string _linkCodeText = "";
    private DateTimeOffset? _codeExpires;
    private CancellationTokenSource? _pollCts;
    public bool HasLinkCode => LinkCodeText.Length > 0;
    public string LinkCodeHint => HasLinkCode && _codeExpires is { } e
        ? $"Valable jusqu'à {e.ToLocalTime():HH:mm}. Cette page se met à jour toute seule dès que c'est fait."
        : "Ton code a expiré ou n'a pas pu être obtenu : demande un nouveau code.";

    public bool Accepted
    {
        get => _accepted;
        set { if (Set(ref _accepted, value)) LoginCommand.RaiseCanExecuteChanged(); }
    }
    private bool _accepted;

    public bool Waiting
    {
        get => _waiting;
        private set { if (Set(ref _waiting, value)) { Raise(nameof(IsDisconnected)); LoginCommand.RaiseCanExecuteChanged(); } }
    }
    private bool _waiting;

    public bool Busy
    {
        get => _busy;
        private set
        {
            if (!Set(ref _busy, value)) return;
            foreach (var c in new[] { LogoutCommand, DeleteCommand, NewCodeCommand, UnlinkCommand }) c.RaiseCanExecuteChanged();
        }
    }
    private bool _busy;

    public bool ConfirmingDelete
    {
        get => _confirmingDelete;
        private set { if (Set(ref _confirmingDelete, value)) DeleteWord = ""; }   // le mot est à retaper à chaque fois
    }
    /// <summary>La suppression est définitive : il faut écrire « confirmer » pour l'activer.</summary>
    public string DeleteWord
    {
        get => _deleteWord;
        set { if (Set(ref _deleteWord, value ?? "")) Raise(nameof(CanDelete)); }
    }
    private string _deleteWord = "";
    public bool CanDelete => string.Equals(DeleteWord.Trim(), "confirmer", StringComparison.OrdinalIgnoreCase);
    private bool _confirmingDelete;

    public string Message
    {
        get => _message;
        private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); }
    }
    private string _message = "";
    public bool HasMessage => Message.Length > 0;

    /// <summary>Au démarrage : vérifie en arrière-plan que la session gardée est toujours valable (sans rien bloquer).</summary>
    public async Task CheckSessionAsync()
    {
        if (_session is not { } s) return;
        var r = await _client.MeAsync(s.Token).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (r.Status == AccountCallStatus.Unauthorized) { Forget(); Message = "Ta session a expiré : reconnecte-toi."; }
            else if (r.Ok && r.Value is { } a) { _session = s with { Account = a }; _session.Save(_sessionPath); RaiseState(); _ = SyncAsync(); }
        });
    }

    /// <summary>Code ami du bot, demandé au serveur seulement quand un joueur connecté ouvre la page.</summary>
    private async Task LoadBotAsync()
    {
        if (_session is null || _bot is not null) return;
        var r = await _client.BotInfoAsync();
        if (r.Ok && r.Value is { } b) Dispatcher.UIThread.Post(() => { _bot = b; Raise(nameof(LinkStepAdd)); Raise(nameof(FriendCode)); Raise(nameof(HasFriendCode)); });
    }

    public void Close()
    {
        _pollCts?.Cancel();
        if (Waiting) _loginCts?.Cancel();
        ConfirmingDelete = false;
        IsOpen = false;
    }

    private async Task LoginAsync()
    {
        Message = "";
        Waiting = true;
        _loginCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            using var login = new LoopbackLogin();
            Process.Start(new ProcessStartInfo(_client.LoginUrl(login, AccountConsent.Version)) { UseShellExecute = true });
            var code = await login.WaitForCodeAsync(_loginCts.Token);
            if (code is null) { Message = "La connexion n'a pas pu être vérifiée. Réessaie."; return; }
            var r = await _client.ExchangeAsync(code, login.Verifier);
            if (!r.Ok) { Message = Explain(r.Status); return; }
            var (token, account, isNew) = r.Value;
            _session = new AccountSession(token, account);
            _session.Save(_sessionPath);
            Message = isNew ? "Bienvenue ! Ton compte SpamDrafter est créé." : "Connecté. Content de te revoir !";
            Accepted = false;
            _consentNeeded = false;
            _ = LoadBotAsync();
            _ = SyncAsync();
            _ = StartLinkingAsync();
        }
        catch (OperationCanceledException) { Message = "Connexion annulée."; }
        catch (Exception e) when (e is System.Net.HttpListenerException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Message = "Impossible d'ouvrir la connexion sur ce PC : " + e.Message;
        }
        finally
        {
            Waiting = false;
            RaiseState();
        }
    }

    private async Task LogoutAsync()
    {
        if (_session is not { } s) return;
        Busy = true;
        var r = await _client.LogoutAsync(s.Token);
        Busy = false;
        // Même si le serveur est injoignable, la session est oubliée sur ce PC (elle expirera seule sur le serveur).
        Forget();
        Message = r.Status == AccountCallStatus.Unreachable ? "Déconnecté de ce PC (serveur injoignable)." : "Déconnecté.";
    }

    private async Task DeleteAsync()
    {
        if (_session is not { } s) return;
        Busy = true;
        var r = await _client.DeleteAsync(s.Token);
        Busy = false;
        if (r.Ok || r.Status == AccountCallStatus.Unauthorized)
        {
            Forget();
            Message = "Ton compte a été supprimé, avec tout ce qui s'y rattachait.";
        }
        else Message = Explain(r.Status) + " Ton compte n'a pas été supprimé.";
    }

    /// <summary>Le message s'affiche quand le joueur a copié le code.</summary>
    public void NotifyCopied() => Message = "Code copié : colle-le dans un message privé à « " + BotName + " » dans SPAM.";

    /// <summary>
    /// Page ouverte, compte connecté mais pas relié : obtient un code (s'il n'y en a pas de valable) puis regarde toutes les
    /// 4 secondes si le bot a relié le compte. S'arrête à la fermeture de la page, à la liaison ou à l'expiration du code.
    /// </summary>
    private async Task StartLinkingAsync(bool force = false)
    {
        if (!IsOpen || _session is not { } s || s.Account.Spam is not null) return;
        if (force || _codeExpires is null || _codeExpires <= DateTimeOffset.UtcNow)
        {
            Busy = true;
            var r = await _client.RequestLinkCodeAsync(s.Token);
            Busy = false;
            if (r.Status == AccountCallStatus.Unauthorized) { Forget(); Message = "Ta session a expiré : reconnecte-toi."; return; }
            if (!r.Ok || r.Value is null) { _codeExpires = null; LinkCodeText = ""; Message = Explain(r.Status); return; }
            _codeExpires = r.Value.ExpiresAt;
            LinkCodeText = r.Value.Code;
            if (force) Message = "Nouveau code : l'ancien ne vaut plus.";
        }
        _pollCts?.Cancel();
        var cts = _pollCts = new CancellationTokenSource();
        await PollLinkAsync(cts.Token);
    }

    private async Task PollLinkAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), ct);
                if (_session is not { } s || s.Account.Spam is not null) return;
                if (_codeExpires is not { } e || e <= DateTimeOffset.UtcNow) { LinkCodeText = ""; return; }
                var r = await _client.MeAsync(s.Token, ct);
                if (ct.IsCancellationRequested) return;
                if (r.Status == AccountCallStatus.Unauthorized) { Forget(); Message = "Ta session a expiré : reconnecte-toi."; return; }
                if (r.Ok && r.Value?.Spam is { } spam)
                {
                    _session = s with { Account = r.Value };
                    _session.Save(_sessionPath);
                    _codeExpires = null;
                    LinkCodeText = "";
                    Message = $"Ton compte SPAM « {spam.Pseudo} » est relié.";
                    RaiseState();
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task UnlinkAsync()
    {
        if (_session is not { } s) return;
        Busy = true;
        var r = await _client.UnlinkSpamAsync(s.Token);
        Busy = false;
        if (r.Ok) { SetSpam(null); Message = "Ton compte SPAM n'est plus relié."; _ = StartLinkingAsync(force: true); }
        else if (r.Status == AccountCallStatus.Unauthorized) { Forget(); Message = "Ta session a expiré : reconnecte-toi."; }
        else Message = Explain(r.Status) + " Ton compte SPAM est toujours relié.";
    }

    private void SetSpam(SpamLink? link)
    {
        if (_session is not { } s) return;
        _session = s with { Account = s.Account with { Spam = link } };
        _session.Save(_sessionPath);
        RaiseState();
    }

    private void Forget()
    {
        _session = null;
        AccountSession.Delete(_sessionPath);
        CloudSync.Forget(_syncRoot);
        HasPendingData = false;
        Profile.Clear();
        _page = 0;
        SyncText = "Sauvegarde en attente…";
        ConfirmingDelete = false;
        RaiseState();
    }

    private void RaiseState()
    {
        foreach (var p in new[] { nameof(IsConnected), nameof(IsDisconnected), nameof(NavLabel), nameof(SteamId), nameof(CreatedText),
                     nameof(IsSpamLinked), nameof(IsSpamUnlinked), nameof(SpamPseudo), nameof(SpamLinkedText),
                     nameof(NeedsBackupConsent), nameof(NeedsNewConsent), nameof(NewConsentTitle), nameof(NewConsentText), nameof(IsBackupOn), nameof(NeedsUsageConsent) }) Raise(p);
        RaisePage();
    }

    private static string Explain(AccountCallStatus s) => s switch
    {
        AccountCallStatus.Unreachable => "Le serveur SpamDrafter ne répond pas. Vérifie ta connexion Internet ou réessaie plus tard.",
        AccountCallStatus.Unauthorized => "La connexion a été refusée. Réessaie.",
        _ => "Le serveur SpamDrafter a rencontré un problème. Réessaie plus tard.",
    };
}

public sealed record ConsentSection(string Heading, string Text);
