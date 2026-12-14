using Avalonia.Controls;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class PinsView : UserControl
{
    public PinsView()
    {
        InitializeComponent();
        RevealAll.Click += (_, _) => Sky.RevealAll();
        // « Tout découvrir » une fois la constellation reliée, puis « Fermer » à sa place quand tout est découvert.
        Sky.ProgressChanged += () =>
        {
            RevealAll.IsVisible = Sky.IsLinked && !Sky.AllRevealed;
            CloseRain.IsVisible = Sky.AllRevealed;
        };
        Sky.PinPicked += pin => (DataContext as PinsViewModel)?.Open(pin);
        // Autant de cartes côte à côte que la largeur le permet (la marge laisse la place de la barre de défilement).
        List.SizeChanged += (_, e) => { if (DataContext is PinsViewModel vm) vm.AvailableWidth = e.NewSize.Width - 16; };
        // La fenêtre 3D reste carrée et tient dans l'onglet.
        ViewerBack.SizeChanged += (_, e) => ViewerWindow.Width = ViewerWindow.Height = Math.Max(240, Math.Min(640, Math.Min(e.NewSize.Width, e.NewSize.Height) - 24));
        DataContextChanged += (_, _) =>
        {
            if (DataContext is PinsViewModel pins && List.Bounds.Width > 16) pins.AvailableWidth = List.Bounds.Width - 16;
            if (DataContext is PinsViewModel vm) vm.ResetRequested += () => Viewer.ResetPose();
        };
    }
}
