using Avalonia.Controls;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class TesterView : UserControl
{
    public TesterView()
    {
        InitializeComponent();
        PanelLayout.Attach(RootGrid, "tester", ResetLayout);
        // Mode « Comparer » : un clic remplit A ou B ; la liste n'en garde pas le surlignage.
        DeckList.SelectionChanged += (_, _) =>
        {
            if (DataContext is TesterViewModel { IsCompare: true } && DeckList.SelectedItem is not null)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => DeckList.SelectedItem = null);
        };
        // Comme dans le Drafter : un clic sur le deck déjà choisi le désélectionne (au relâchement, voir DragScroll).
        DragScroll.SetToggleSelection(DeckList, true);
    }
}
