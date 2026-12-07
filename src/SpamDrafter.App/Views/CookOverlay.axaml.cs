using Avalonia.Controls;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>Fenêtre de progression d'une cuisine (voir <c>CookOverlay.axaml</c>) : apparition en fondu rapide quand le calcul démarre.</summary>
public partial class CookOverlay : UserControl
{
    private readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private DateTime _start;

    /// <summary>Vrai tant que la fenêtre de progression est affichée.</summary>
    public bool IsShown => Dim.IsVisible;

    public CookOverlay()
    {
        InitializeComponent();
        _fade.Tick += (_, _) =>
        {
            var t = Math.Min(1, (DateTime.UtcNow - _start).TotalMilliseconds / 220);
            Dim.Opacity = 1 - Math.Pow(1 - t, 3);
            if (t >= 1) _fade.Stop();
        };
        Dim.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (!Dim.IsVisible) { _fade.Stop(); Dim.Opacity = 0; Scene.Stop(); return; }
            Scene.Play();
            // Le clavier suit la fenêtre : « Annuler » est le seul bouton atteignable (Entrée / Espace).
            Dispatcher.UIThread.Post(() => CancelButton.Focus(), DispatcherPriority.Loaded);
            if (Motion.Reduce) { Dim.Opacity = 1; return; }
            _start = DateTime.UtcNow; Dim.Opacity = 0; _fade.Start();
        };
    }
}
