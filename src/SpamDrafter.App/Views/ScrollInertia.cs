using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SpamDrafter.App.Views;

/// <summary>
/// Défilement à la souris (bouton gauche enfoncé, on glisse de haut en bas) avec une légère inertie : relâchée en mouvement, la liste continue
/// un instant sur sa lancée puis ralentit. Une instance suit un geste à la fois : <see cref="Begin"/> au début, <see cref="Move"/> à chaque
/// mouvement (après avoir réglé le défilement), <see cref="Release"/> au relâchement, <see cref="Stop"/> pour tout arrêter.
/// </summary>
public sealed class ScrollInertia
{
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private const double Decay = 0.22;        // secondes : plus petit = s'arrête plus vite
    private const double MaxSpeed = 3500;     // pixels par seconde
    private const double MinSpeed = 40;       // en dessous, la liste s'arrête

    private ScrollViewer? _sv;
    private double _velocity;                  // pixels par seconde (sens du défilement de la liste)
    private double _lastAt, _lastOffset, _tickAt;
    private DispatcherTimer? _timer;

    /// <summary>Début d'un geste sur <paramref name="sv"/> : arrête toute glissade en cours.</summary>
    public void Begin(ScrollViewer sv)
    {
        Stop();
        _sv = sv; _velocity = 0; _lastOffset = sv.Offset.Y; _lastAt = Clock.Elapsed.TotalSeconds;
    }

    /// <summary>À appeler après chaque changement du défilement pendant le geste : mesure la vitesse (lissée).</summary>
    public void Move()
    {
        if (_sv is null) return;
        var now = Clock.Elapsed.TotalSeconds; var dt = now - _lastAt;
        if (dt <= 0.001) return;
        _velocity = 0.5 * _velocity + 0.5 * (_sv.Offset.Y - _lastOffset) / dt;
        _lastOffset = _sv.Offset.Y; _lastAt = now;
    }

    /// <summary>Relâchement : la liste continue sur sa lancée, sauf si la souris s'était arrêtée avant ou allait lentement.</summary>
    public void Release()
    {
        if (_sv is null) return;
        if (Clock.Elapsed.TotalSeconds - _lastAt > 0.08 || Math.Abs(_velocity) < 150) { _velocity = 0; return; }
        _velocity = Math.Clamp(_velocity, -MaxSpeed, MaxSpeed);
        _tickAt = Clock.Elapsed.TotalSeconds;
        _timer ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick -= OnTick; _timer.Tick += OnTick;
        _timer.Start();
    }

    /// <summary>Arrête la glissade (nouvel appui, molette, changement d'écran).</summary>
    public void Stop()
    {
        _timer?.Stop(); _velocity = 0;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = Clock.Elapsed.TotalSeconds; var dt = Math.Min(0.05, now - _tickAt); _tickAt = now;
        if (_sv is null || TopLevel.GetTopLevel(_sv) is null) { Stop(); return; }
        var max = Math.Max(0, _sv.Extent.Height - _sv.Viewport.Height);
        var y = Math.Clamp(_sv.Offset.Y + _velocity * dt, 0, max);
        var hitEnd = (y <= 0 && _velocity < 0) || (y >= max && _velocity > 0);
        _sv.Offset = new Vector(_sv.Offset.X, y);
        _velocity *= Math.Exp(-dt / Decay);
        if (hitEnd || Math.Abs(_velocity) < MinSpeed) Stop();
    }
}
