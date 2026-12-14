using SpamDrafter.Core.Decks;
using Xunit;

namespace SpamDrafter.Core.Tests;

public class VersionsDeDeckTests
{
    [Fact]
    public void Un_enregistrement_garde_la_version_remplacee()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sd-versions-" + Guid.NewGuid());
        try
        {
            var store = new DeckStore(dir);
            var deck = new Deck { Name = "Premier", Slots = { new DeckSlot("a", null) } };
            store.Save(deck);
            Assert.Empty(store.History(deck.Id));

            deck.Favorite = true;           // un favori ne crée pas de version
            store.Save(deck);
            Assert.Empty(store.History(deck.Id));

            deck.Slots = new() { new DeckSlot("b", null) };
            store.Save(deck);
            Assert.Equal("a", Assert.Single(store.History(deck.Id)).Slots[0].CardId);
            Assert.Single(store.LoadAll());   // l'historique n'est pas lu comme un deck

            store.Trash(deck.Id);
            store.PurgeFromTrash(deck.Id);
            Assert.Empty(store.History(deck.Id));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
