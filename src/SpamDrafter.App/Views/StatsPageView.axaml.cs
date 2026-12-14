using Avalonia.Controls;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

/// <summary>Page pleine d'un onglet du compte (affichée dans la zone centrale, comme les autres onglets).</summary>
public partial class StatsPageView : UserControl
{
    public StatsPageView()
    {
        InitializeComponent();
        // Après la mise en page : la page peut tout juste redevenir visible.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is AccountViewModel vm)
                vm.TopRequested += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Scroll.Offset = default, Avalonia.Threading.DispatcherPriority.Background);
        };
    }
}
