using Avalonia.Controls;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

public partial class DrafterView : UserControl
{
    public DrafterView()
    {
        InitializeComponent();
        PanelLayout.Attach(RootGrid, "drafter", ResetLayout);
        Picker.CardActivated += (_, _) => (DataContext as DrafterViewModel)?.AddCommand.Execute(null);
        Picker.DropTarget = DeckZone;   // glisser une carte de côté et la déposer sur le deck
        // Comme dans le Builder : un clic sur le deck déjà présélectionné le désélectionne ; un double-clic l'ouvre dans le Deck builder.
        ResultsList.DoubleTapped += (_, _) =>
        {
            if (DataContext is DrafterViewModel vm && ResultsList.SelectedItem is DrafterResult r) vm.OpenCommand.Execute(r);
        };
        DragScroll.SetToggleSelection(ResultsList, true);   // se fait au relâchement (voir DragScroll)
    }
}
