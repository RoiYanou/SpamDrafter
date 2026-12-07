using Avalonia.Controls;

namespace SpamDrafter.App.Views;

public partial class LibraryTabsView : UserControl
{
    public LibraryTabsView()
    {
        InitializeComponent();
        PanelLayout.Attach(DecksPage.Columns, "decks", ResetDecks);
    }
}
