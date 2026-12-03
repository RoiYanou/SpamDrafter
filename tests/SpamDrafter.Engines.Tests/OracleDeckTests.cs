using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>D-098 : oracle de deck (<see cref="DeckOracle"/>) et son usage dans le tri du Grand Cuisinier.</summary>
public class OracleDeckTests
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;

    /// <summary>
    /// Duels inventés : le deck qui contient la carte « forte » gagne toujours ; sinon pile ou face. L'oracle doit le découvrir.
    /// </summary>
    private static (List<PlayedDuel> Duels, string Strong) Invented(SimKnowledge kb, int count, ulong seed)
    {
        var strong = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).First();
        var rng = new Rng(seed);
        var list = new List<PlayedDuel>();
        for (var i = 0; i < count; i++)
        {
            var a = Bench.RandomDeck(kb, rng);
            var b = Bench.RandomDeck(kb, rng);
            if (i % 3 == 0 && a.All(s => s.CardId != strong)) a[0] = new DuelSlot(strong);
            var aStrong = a.Any(s => s.CardId == strong);
            var bStrong = b.Any(s => s.CardId == strong);
            var result = aStrong == bStrong ? (rng.NextDouble() < 0.5 ? 1f : 0f) : aStrong ? 1f : 0f;
            list.Add(new PlayedDuel(a, b, result, i));
        }
        return (list, strong);
    }

    private static readonly Lazy<(DeckOracle Oracle, string Strong)?> Learned = new(() =>
    {
        if (Kb is not { } kb) return null;
        var (duels, strong) = Invented(kb, 3000, 1);
        var (oracle, _) = DeckOracle.Train(kb, duels, new TrainerSettings { Epochs = 30, Seed = 2, Hidden = [16], MaxThreads = 4, LearningRate = 1e-2f, BatchSize = 64 });
        return (oracle, strong);
    });

    [Fact]
    public void L_oracle_decouvre_la_carte_qui_fait_gagner()
    {
        if (Kb is not { } kb || Learned.Value is not { } l) return;
        var rng = new Rng(9);
        var wins = new List<double>();
        for (var i = 0; i < 50; i++)
        {
            var a = Bench.RandomDeck(kb, rng);
            var b = Bench.RandomDeck(kb, rng);
            if (a.Any(s => s.CardId == l.Strong) || b.Any(s => s.CardId == l.Strong)) continue;
            a[0] = new DuelSlot(l.Strong);
            wins.Add(l.Oracle.WinProbability(a, b));
        }
        Assert.True(wins.Average() > 0.75, $"Probabilité moyenne {wins.Average():P1}.");
    }

    [Fact]
    public void L_oracle_est_equitable()
    {
        if (Kb is not { } kb || Learned.Value is not { } l) return;
        var rng = new Rng(10);
        for (var i = 0; i < 20; i++)
        {
            var a = Bench.RandomDeck(kb, rng);
            var b = Bench.RandomDeck(kb, rng);
            Assert.Equal(1, l.Oracle.WinProbability(a, b) + l.Oracle.WinProbability(b, a), 5);
        }
        var c = Bench.RandomDeck(kb, rng);
        Assert.Equal(0.5, l.Oracle.WinProbability(c, c), 5);
    }

    [Fact]
    public void Un_oracle_enregistre_se_relit_et_un_reseau_etranger_est_refuse()
    {
        if (Kb is not { } kb || Learned.Value is not { } l) return;
        var path = Path.Combine(Path.GetTempPath(), $"spamdrafter-oracle-{Guid.NewGuid():N}.bin");
        try
        {
            l.Oracle.Save(path);
            var back = DeckOracle.Load(kb, path);
            var rng = new Rng(11);
            var a = Bench.RandomDeck(kb, rng);
            var b = Bench.RandomDeck(kb, rng);
            Assert.Equal(l.Oracle.WinProbability(a, b), back.WinProbability(a, b));

            // Un réseau de position (autre empreinte) n'est pas un oracle.
            var enc = new PositionEncoder(kb);
            var positionNet = ValueTrainer.Train(new ArrayTrainingSet(new float[2 * enc.Size], [0, 1], enc.Size), enc.Signature,
                new TrainerSettings { Epochs = 1, Hidden = [2] }).Network;
            var e = Assert.Throws<InvalidOperationException>(() => DeckOracle.Of(kb, positionNet));
            Assert.Contains("version de SPAM", e.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Les_duels_des_collectes_se_relisent()
    {
        var path = Path.Combine(Path.GetTempPath(), $"spamdrafter-duels-{Guid.NewGuid():N}.csv");
        try
        {
            File.WriteAllText(path, "duel,deck0,deck1,vainqueur,rounds,origine\n" +
                                    "4,a:Talent un|b:|c:|d:,e:|f:T2|g:|h:,1,12,meta+hasard\n" +
                                    "7,a:|b:|c:|d:,e:|f:|g:|h:,,30,hasard+hasard\n");
            var duels = DeckOracle.ReadJournalDuels(path, 1000);
            Assert.Equal(2, duels.Count);
            Assert.Equal(0f, duels[0].ResultA);            // le deck 1 a gagné
            Assert.Equal(0.5f, duels[1].ResultA);          // égalité
            Assert.Equal(1004, duels[0].Group);
            Assert.Equal("Talent un", duels[0].DeckA[0].TalentId);
            Assert.Null(duels[0].DeckA[1].TalentId);
        }
        finally { File.Delete(path); }
    }

    [Trait("Categorie", "Lent")]
    [Fact]
    public void Le_Cuisinier_peut_trier_avec_l_oracle()
    {
        if (Kb is not { } kb || Learned.Value is not { } l) return;
        var tiny = new CookSettings
        {
            ScreenOpponents = 4, Population = 8, Elites = 3, MutantsPerElite = 2, Generations = 4, ChampionEvery = 2, Champions = 2,
            ConfirmPlayer = "rapide", ConfirmCandidates = 4, ConfirmOpponents = 4, Proposals = 3, Oracle = l.Oracle,
        };
        var start = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).Skip(5).First();
        var a = GrandCuisinier.Cook(kb, [new FixedCard(start)], tiny);
        var b = GrandCuisinier.Cook(kb, [new FixedCard(start)], tiny);
        Assert.NotEmpty(a.Proposals);
        Assert.All(a.Proposals, p => Assert.Contains(p.Deck, s => s.CardId == start));
        Assert.Equal(a.Proposals.Select(p => string.Join('|', p.Deck)), b.Proposals.Select(p => string.Join('|', p.Deck)));   // même graine, même résultat
    }
}
