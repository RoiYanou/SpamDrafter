using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>Refonte du Cuisinier (D-120) : oracle rapide et recherche systématique.</summary>
public class RechercheLargeTests
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;

    private static DeckOracle TinyOracle(SimKnowledge kb)
    {
        var rng = new Rng(9);
        var duels = Enumerable.Range(0, 300).Select(i => new PlayedDuel(Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng), i % 3 == 0 ? 1 : 0, i)).ToList();
        return DeckOracle.Train(kb, duels, new TrainerSettings { Epochs = 2, Hidden = [12, 6], MaxThreads = 2 }).Oracle;
    }

    [Fact]
    public void L_oracle_rapide_donne_le_meme_score_que_l_oracle()
    {
        if (Kb is not { } kb) return;
        var oracle = TinyOracle(kb);
        var rng = new Rng(3);
        var meta = Enumerable.Range(0, 5).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var fast = oracle.Prepare(meta);
        for (var k = 0; k < 20; k++)
        {
            var deck = Bench.RandomDeck(kb, rng);
            Assert.Equal(oracle.Score(deck, meta), fast.Score(deck), 4);
        }
    }

    [Fact]
    public void La_recherche_systematique_rend_trois_decks_differents_avec_la_carte_imposee()
    {
        if (Kb is not { } kb) return;
        var oracle = TinyOracle(kb);
        var rng = new Rng(4);
        var meta = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var card = kb.Cards.OrderBy(c => c.Id, StringComparer.Ordinal).First().Id;
        var s = new WideCookSettings { Player = "rapide", KeepCombos = 50, Candidates = 6, Rounds = [(1, 4), (1, 3)] };
        var a = WideCook.Cook(kb, [new FixedCard(card)], oracle, meta, s);
        Assert.Equal(3, a.Proposals.Count);
        Assert.All(a.Proposals, p => Assert.Contains(p.Deck, x => x.CardId == card));
        Assert.Equal(3, a.Proposals.Select(p => GrandCuisinier.Key(p.Deck)).Distinct().Count());
        // Même graine : mêmes propositions (la recherche ne dépend plus d'un tirage au hasard des decks essayés).
        var b = WideCook.Cook(kb, [new FixedCard(card)], oracle, meta, s);
        Assert.Equal(a.Proposals.Select(p => GrandCuisinier.Key(p.Deck)), b.Proposals.Select(p => GrandCuisinier.Key(p.Deck)));
    }
}
