using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SpamDrafter.App.ViewModels;
using SpamDrafter.App.Views;

namespace SpamDrafter.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Views.ScrollFade.Register();
        Views.AppCursors.Register();
        // Un menu déroulant ouvert ne bloque plus le clic suivant : on peut cliquer directement ailleurs (le menu se ferme et le clic agit).
        Avalonia.Controls.Primitives.TemplatedControl.TemplateAppliedEvent.AddClassHandler<Avalonia.Controls.ComboBox>((cb, e) =>
        {
            if (e.NameScope.Find("PART_Popup") is Avalonia.Controls.Primitives.Popup popup)
            {
                popup.IsLightDismissEnabled = false;   // dès la création : sinon la première ouverture bloque encore le survol
                cb.DropDownOpened += (_, _) => SpamDrafter.App.Views.OverlayMenu.FreeOutside(popup, cb, () => cb.IsDropDownOpen = false);
            }
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel() };
            // Erreur imprévue dans l'interface : l'application continue, mais le joueur voit le rapport et peut l'envoyer.
            var showing = false;
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                if (showing || CrashReport.WriteShown(e.Exception) is not var (path, text)) return;
                showing = true;
                var window = new CrashWindow(path, text, stillRunning: true);
                window.Closed += (_, _) => showing = false;
                if (desktop.MainWindow is { IsVisible: true } owner) window.Show(owner); else window.Show();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
