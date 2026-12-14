using System.Runtime.Versioning;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SpamDrafter.App.Services;
using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Overlay;

namespace SpamDrafter.App.Views;

/// <summary>
/// Le lien entre SpamDrafter et le jeu : bouton « Lancer SPAM » / « Aller sur SPAM », logo flottant et raccourci clavier.
/// Il regarde quatre fois par seconde si le jeu est ouvert ; il ne lit et ne modifie rien dans le jeu.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SpamLink
{
    private const int HotKeyId = 0x5D01, WmHotKey = 0x0312;
    private readonly Window _main;
    private readonly Button _button;
    private readonly TextBlock _label, _message;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private OverlayWindow? _overlay;
    private DuelFrameWindow? _duelFrame, _opponentFrame;
    // L'adversaire du duel en cours a-t-il un compte SpamDrafter ? Demandé une fois au serveur par duel.
    private string? _askedMatch;
    private bool _opponentKnown;
    private DateTime _askedAt;
    private bool _probing, _summarySeen;
    private ScreenRect? _content;
    private ScreenRect _contentClient;
    private DateTime _contentAt;
    private readonly ScreenColor _colors = new();
    private DuelPhase _lastPhase;
    private DateTime _phaseSince, _cyanSince;
    private readonly DuelWatcher _duels = new();
    private (int ProcessId, IntPtr Window) _game;
    private DateTime _lastSearch, _launchedAt, _messageUntil;
    private IntPtr _handle, _watch, _moves, _minimize;
    private readonly SpamGame.WinEvent _foregroundChanged, _moved, _minimized;   // gardés : Windows les appelle
    private ScreenRect _spot;
    private readonly Image _icon;
    private bool _gameMoving;
    private DateTime _hiddenUntil;
    private string? _registered;

    public SpamLink(Window main, Button button, Image icon, TextBlock fallback, TextBlock label, TextBlock message)
    {
        _main = main; _button = button; _label = label; _message = message; _icon = icon;
        if (SpamGame.IconPath() is { } path)
            try { icon.Source = new Bitmap(path); }
            catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { }
        fallback.IsVisible = icon.Source is null;   // sans l'icône de Steam, le nom du jeu
        button.Click += (_, _) => GoToGame(launch: true);
        _handle = main.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        Win32Properties.AddWndProcHookCallback(main, WndProc);
        _timer.Tick += (_, _) => Tick();
        // Une autre fenêtre passe devant : on revoit le logo tout de suite, sans attendre le prochain passage.
        _foregroundChanged = (_, _, _, _, _, _, _) =>
        {
            // Tout de suite, dans l'appel même de Windows : la nouvelle application ne doit jamais montrer le logo.
            if (SpamGame.ForegroundCovers(_game.ProcessId, _spot) == true) _overlay?.Hide();
            Dispatcher.UIThread.Post(() =>
            {
                Tick();
                // Un jeu qui sort de la barre des tâches n'a pas encore sa taille : on repasse juste après.
                DispatcherTimer.RunOnce(Tick, TimeSpan.FromMilliseconds(60));
            }, DispatcherPriority.Send);
        };
        _minimized = (_, _, window, _, _, _, _) => { if (window == _game.Window) _overlay?.Hide(); };
        _minimize = SpamGame.WatchMinimize(_minimized);
        _watch = SpamGame.WatchForeground(_foregroundChanged);
        // Pendant qu'on déplace la fenêtre du jeu, le logo disparaît ; il se replace quand elle est lâchée.
        _moved = (_, type, window, _, _, _, _) =>
        {
            if (window != _game.Window) return;
            _gameMoving = type == SpamGame.MoveStart;
            if (_gameMoving) _overlay?.Hide();
            else Dispatcher.UIThread.Post(Tick, DispatcherPriority.Send);
        };
        _moves = SpamGame.WatchMoves(_moved);
        _timer.Start();
        Tick();
        // Essai : SPAMDRAFTER_CADRE_ESSAI=<fichier> montre un cadre à un endroit fixe de l'écran et écrit ce que l'écran affiche dessous.
        if (Environment.GetEnvironmentVariable("SPAMDRAFTER_CADRE_ESSAI") is { Length: > 0 } probe)
        {
            _probing = true;
            _duelFrame = new DuelFrameWindow();
            _duelFrame.Present(new DuelPlace(new ScreenRect(300, 300, 118, 118), 10, 11, 5), DuelPhase.Board);
            DispatcherTimer.RunOnce(() => _duelFrame.Probe(probe), TimeSpan.FromSeconds(2));
        }
    }

    private MainViewModel? Model => _main.DataContext as MainViewModel;

    public void Stop()
    {
        _timer.Stop();
        SpamGame.Unwatch(_watch);
        SpamGame.Unwatch(_moves);
        SpamGame.Unwatch(_minimize);
        SetHotKey(null);
        _overlay?.Close();
        _overlay = null;
        _duelFrame?.Close();
        _duelFrame = null;
        _opponentFrame?.Close();
        _opponentFrame = null;
        _colors.Dispose();
    }

    private IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotKey || wParam != HotKeyId) return IntPtr.Zero;
        handled = true;
        if (SpamGame.IsForeground(_game.Window)) GoToApp(); else GoToGame(launch: false);
        return IntPtr.Zero;
    }

    private void GoToApp()
    {
        // Le logo s'efface avant que SpamDrafter n'arrive. Il revient aussitôt après si rien ne le recouvre (deux écrans).
        _overlay?.Hide();
        _hiddenUntil = DateTime.UtcNow.AddMilliseconds(400);
        if (_main.WindowState == WindowState.Minimized) SpamGame.BringToFront(_handle);
        _main.Activate();
        SpamGame.BringToFront(_handle);
    }

    private async void GoToGame(bool launch)
    {
        Search();   // on vérifie juste avant de lancer que le jeu n'est pas déjà ouvert
        if (_game.Window != IntPtr.Zero) { SpamGame.BringToFront(_game.Window); return; }
        if (!launch || _game.ProcessId != 0 || Starting) return;
        if (!SpamGame.IsInstalled()) { Say("SPAM n'est pas installé avec Steam sur ce PC."); return; }
        // Le bouton passe « en cours » avant même que Steam réponde : un second clic ne relance rien.
        _launchedAt = DateTime.UtcNow;
        UpdateButton();
        if (await Task.Run(SpamGame.TryLaunch)) return;
        _launchedAt = default;
        UpdateButton();
        Say("Impossible d'ouvrir Steam.");
    }

    private void Say(string text)
    {
        _message.Text = text;
        _message.IsVisible = true;
        _messageUntil = DateTime.UtcNow.AddSeconds(6);
    }

    private void Search()
    {
        _game = SpamGame.Find();
        _lastSearch = DateTime.UtcNow;
    }

    private void Tick()
    {
        // Chercher le processus coûte un peu : une fois par seconde suffit tant que la fenêtre connue n'est pas affichée.
        var area = _game.Window != IntPtr.Zero ? SpamGame.ClientArea(_game.Window) : null;
        if (DateTime.UtcNow - _lastSearch > TimeSpan.FromSeconds(1))
        {
            Search();
            area = _game.Window != IntPtr.Zero ? SpamGame.ClientArea(_game.Window) : null;
        }
        UpdateButton();
        UpdateOverlay(area);
        UpdateDuelFrame(area);
        // Le raccourci n'est pris que si SPAM ou SpamDrafter est devant : ailleurs, la combinaison reste aux autres applications.
        var wanted = Model is { CapturingHotKey: false } model && (SpamGame.IsForeground(_game.Window) || SpamGame.IsForeground(_handle))
            ? model.OverlayHotKey : null;
        SetHotKey(wanted);
        if (_message.IsVisible && DateTime.UtcNow > _messageUntil) _message.IsVisible = false;
    }

    private bool Starting => _game.Window == IntPtr.Zero
        && (_game.ProcessId != 0 || DateTime.UtcNow - _launchedAt < TimeSpan.FromSeconds(60));

    private void UpdateButton()
    {
        var running = _game.Window != IntPtr.Zero;
        if (running) _launchedAt = default;
        var starting = Starting;
        var name = running ? "Aller sur SPAM" : starting ? "Lancement en cours…" : "Lancer SPAM";
        _label.Text = starting ? "Lancement…" : name;
        AutomationProperties.SetName(_button, name);
        _button.Classes.Set("starting", starting);   // l'icône clignote doucement pendant le lancement
        _button.IsEnabled = !starting;
        _icon.Opacity = starting ? 0.45 : 1;
    }

    private void SetHotKey(string? text)
    {
        if (text == _registered || _handle == IntPtr.Zero) return;
        if (_registered is not null) SpamGame.Unregister(_handle, HotKeyId);
        _registered = null;
        // Combinaison déjà prise par une autre application : on réessaie au prochain passage.
        if (text is not null && HotKey.TryParse(text, out var key) && SpamGame.Register(_handle, HotKeyId, key)) _registered = text;
    }

    private void UpdateOverlay(ScreenRect? area)
    {
        var gameInFront = SpamGame.IsForeground(_game.Window);
        if (gameInFront) _hiddenUntil = default;
        if (area is null) _gameMoving = false;   // jeu fermé ou réduit pendant un déplacement
        if (_gameMoving) { _overlay?.Hide(); return; }
        if (_overlay is { IsBusy: true } || DateTime.UtcNow < _hiddenUntil) return;
        if (Model is not { } model || !model.OverlayEnabled || area is not { } game) { _overlay?.Hide(); return; }
        if (_overlay is null)
        {
            _overlay = new OverlayWindow();
            _overlay.Clicked += GoToApp;
            _overlay.Moved += Remember;
            _overlay.ResetRequested += () => Model?.SaveOverlayPlace(null, null, OverlayMath.DefaultScale);
        }
        _overlay.Game = game;
        var size = OverlayMath.Size(game, model.Settings.OverlayZoom);
        var spot = OverlayMath.Place(game, size, model.Settings.OverlayPlaceX ?? OverlayMath.DefaultX, model.Settings.OverlayPlaceY ?? OverlayMath.DefaultY);
        _spot = spot;
        // Le jeu devant n'est recouvert par rien, même si Windows n'a pas fini de ranger les autres fenêtres.
        if (!gameInFront)
        {
            var front = SpamGame.ForegroundCovers(_game.ProcessId, spot);
            if (front is null) return;   // entre deux fenêtres : on ne fait rien réapparaître
            if (front.Value || SpamGame.IsCovered(_game.Window, _game.ProcessId, spot)) { _overlay.Hide(); return; }
        }
        _overlay.MoveTo(spot);
        if (!_overlay.IsVisible) _overlay.Show();
    }

    /// <summary>
    /// Contour autour des deux images de profil, sur l'écran de chargement du duel puis sur le plateau : la sienne toujours, celle de
    /// l'adversaire seulement s'il a un compte SpamDrafter relié à SPAM (même avec un profil privé).
    /// </summary>
    private void UpdateDuelFrame(ScreenRect? area)
    {
        if (_probing) return;
        _duels.Poll();
        var phase = _duels.Phase;
        if (phase != _lastPhase) { _lastPhase = phase; _phaseSince = DateTime.UtcNow; _cyanSince = default; _summarySeen = false; }
        if (_duels.Current is not { } duel)   // plus de duel : fondu, puis on oublie tout
        {
            _duelFrame?.Dismiss(forget: true);
            _opponentFrame?.Dismiss(forget: true);
            _askedMatch = null;
            _opponentKnown = false;
            return;
        }
        AskOpponent(duel);
        if (area is not { } game || _gameMoving || Model is not { OverlayEnabled: true, DuelFrameEnabled: true })
        {
            _duelFrame?.HideNow();
            _opponentFrame?.HideNow();
            return;
        }
        var drawn = Content(game);   // la zone où le jeu dessine vraiment (sans ses bandes noires)
        DuelPhase shown;
        switch (phase)
        {
            case DuelPhase.Loading:
                // Les images de profil glissent chacune de leur côté au début du chargement : on attend 1 seconde.
                if (DateTime.UtcNow - _phaseSince < TimeSpan.FromSeconds(1)) { _duelFrame?.Dismiss(forget: false); _opponentFrame?.Dismiss(forget: false); return; }
                shown = DuelPhase.Loading;
                break;
            case DuelPhase.Summary:
                // La bannière « Défaite » / « Victoire » reste sur le plateau : le cadre y reste jusqu'à ce que le résumé s'affiche.
                // Dès la fin de la partie, le cadre disparaît très vite : l'écran du jeu change (bannière, résumé) et il ne doit jamais être vu à un
                // mauvais endroit. Il revient, en fondu, quand le résumé est affiché.
                // Une fois vu, le résumé reste le résumé : à l'Alt-Tab, SpamDrafter le recouvre et la barre cyan n'est plus lisible.
                // La couleur n'est lue que si SPAM est devant (sinon on lirait celle d'une autre fenêtre).
                if (!_summarySeen && SpamGame.IsForeground(_game.Window) && SummaryVisible(drawn)) _summarySeen = true;
                shown = _summarySeen ? DuelPhase.Summary : DuelPhase.Board;
                if (!_summarySeen) { _duelFrame?.Dismiss(forget: false, quick: true); _opponentFrame?.Dismiss(forget: false, quick: true); return; }
                break;
            default:
                shown = DuelPhase.Board;
                break;
        }
        Frame(ref _duelFrame, drawn, shown, mine: true);
        if (_opponentKnown) Frame(ref _opponentFrame, drawn, shown, mine: false);
    }

    /// <summary>Pose un cadre autour d'une des deux images, sauf si une autre fenêtre la recouvre.</summary>
    private void Frame(ref DuelFrameWindow? frame, ScreenRect drawn, DuelPhase shown, bool mine)
    {
        var place = DuelSpot.Of(drawn, shown, mine);
        if (!SpamGame.IsForeground(_game.Window) && (SpamGame.ForegroundCovers(_game.ProcessId, place.Rect) != false || SpamGame.IsCovered(_game.Window, _game.ProcessId, place.Rect)))
        {
            frame?.HideNow();
            return;
        }
        frame ??= new DuelFrameWindow();
        frame.Game = drawn;
        frame.Present(place, shown);
    }

    /// <summary>Le serveur répond seulement oui ou non ; sans réponse, on redemande après quelques secondes.</summary>
    private async void AskOpponent(DuelInfo duel)
    {
        var match = duel.MatchId ?? duel.Opponent;
        if (duel.Opponent is not { Length: > 0 } pseudo || match is null) return;
        if (match == _askedMatch || DateTime.UtcNow - _askedAt < TimeSpan.FromSeconds(10) && _askedMatch is null) return;
        if (match != _askedMatch) _opponentKnown = false;
        _askedMatch = match;
        _askedAt = DateTime.UtcNow;
        var answer = Model is { } model ? await model.Account.HasSpamDrafterAsync(pseudo) : null;
        if (_askedMatch != match) return;   // un autre duel a commencé entre-temps
        if (answer is { } known) _opponentKnown = known;
        else _askedMatch = null;
    }

    /// <summary>
    /// La zone où le jeu dessine vraiment dans sa fenêtre : selon la résolution choisie dans le jeu, il laisse des bandes noires autour.
    /// Mesurée au plus une fois par seconde, et seulement quand SPAM est devant (sinon on lirait une autre fenêtre) ; la dernière mesure
    /// sûre est gardée. Cinq lignes et cinq colonnes du milieu de la fenêtre suffisent.
    /// </summary>
    private ScreenRect Content(ScreenRect game)
    {
        if (game != _contentClient) { _contentClient = game; _content = null; _contentAt = default; }
        if (DateTime.UtcNow - _contentAt > TimeSpan.FromSeconds(1) && SpamGame.IsForeground(_game.Window))
        {
            _contentAt = DateTime.UtcNow;
            var rows = new List<(int, int)?>();
            var cols = new List<(int, int)?>();
            foreach (var f in new[] { 0.3, 0.4, 0.5, 0.6, 0.7 })
            {
                rows.Add(_colors.Grab(new ScreenRect(game.X, game.Y + (int)(game.Height * f), game.Width, 1)) ? Letterbox.Span(_colors.Bits, game.Width) : null);
                cols.Add(_colors.Grab(new ScreenRect(game.X + (int)(game.Width * f), game.Y, 1, game.Height)) ? Letterbox.Span(_colors.Bits, game.Height, _colors.Stride) : null);
            }
            if (Letterbox.Content(game, rows, cols) is { } found) _content = found;
        }
        return _content ?? game;
    }

    /// <summary>
    /// Le résumé de la partie est-il affiché (depuis un instant, le temps que ses images finissent de glisser) ? On le reconnaît à sa barre
    /// d'onglets cyan, tout à gauche de la fenêtre. Lecture de la couleur moyenne d'un petit rectangle de l'écran, rien d'autre.
    /// </summary>
    private bool SummaryVisible(ScreenRect game)
    {
        var strip = new ScreenRect(game.X + game.Width / 200, game.Y + (int)(game.Height * 0.31), Math.Max(4, game.Width / 40), Math.Max(4, game.Height / 60));
        var cyan = _colors.Mean(strip) is { } c && c.B > 190 && c.G > 190 && c.R < 170;
        if (!cyan) { _cyanSince = default; return false; }
        if (_cyanSince == default) _cyanSince = DateTime.UtcNow;
        return DateTime.UtcNow - _cyanSince > TimeSpan.FromSeconds(0.4);
    }

    private void Remember(ScreenRect spot)
    {
        if (Model is not { } model || _overlay is null) return;
        var (fx, fy) = OverlayMath.Fraction(_overlay.Game, spot.Width, spot.X, spot.Y);
        model.SaveOverlayPlace(fx, fy, OverlayMath.ScaleOf(_overlay.Game, spot.Width));
    }
}
