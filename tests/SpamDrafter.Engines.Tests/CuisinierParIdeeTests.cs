using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Simulator.Data;

namespace SpamDrafter.Engines.Tests;

/// <summary>Étape 4 (essai) : le Cuisinier par idée rend des decks valides, un par idée, avec la carte imposée.</summary>
public class CuisinierParIdeeTests
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;

    private static readonly IdeaCookSettings Tiny = new() { Player = "rapide", Ideas = 2, PerIdea = 2, Rounds = 2 };

    [Fact]
    public void Chaque_idee_donne_un_deck_valide_avec_la_carte_imposee()
    {
        if (Kb is not { } kb) return;
        var card = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).First(id => Profiles.CardSheet.Of(kb, id, null).Kills);
        var field = ReferenceField.Random(kb, 4, 7).Decks;
        var res = IdeaCook.Cook(kb, [new FixedCard(card)], field, Tiny);
        Assert.NotEmpty(res.Best);
        Assert.Equal(res.Best.Count, res.Best.Select(b => b.CarrierId).Distinct().Count());   // une proposition par idée
        foreach (var b in res.Best)
        {
            Assert.Equal(kb.Settings.CardsPerDeck, b.Deck.Count);
            Assert.Equal(b.Deck.Count, b.Deck.Select(s => s.CardId).Distinct().Count());     // pas de doublon (D-020)
            Assert.Contains(b.Deck, s => s.CardId == card);
            Assert.Contains(b.Deck, s => s.CardId == b.CarrierId);
            foreach (var s in b.Deck.Where(s => s.TalentId is not null)) Assert.Contains(s.TalentId!, kb.Card(s.CardId).Talents);
        }
    }

    [Fact]
    public void Avec_une_collection_seules_les_cartes_possedees_servent()
    {
        if (Kb is not { } kb) return;
        var owned = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).Take(12).ToDictionary(id => id, _ => 3);
        var card = owned.Keys.First(id => Profiles.CardSheet.Of(kb, id, null).Kills);
        var res = IdeaCook.Cook(kb, [new FixedCard(card)], ReferenceField.Random(kb, 4, 9).Decks, Tiny with { Owned = owned });
        foreach (var b in res.Best) Assert.All(b.Deck, s => Assert.True(owned.ContainsKey(s.CardId)));
    }
}
