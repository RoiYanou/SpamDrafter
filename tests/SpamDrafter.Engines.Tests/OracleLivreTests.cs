using System.Security.Cryptography;
using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Tests;

/// <summary>D-098 : l'oracle de deck livré avec les données (<c>meta/oracle.bin</c>), le Cuisinier de l'application et la collecte de duels.</summary>
public class OracleLivreTests : IDisposable
{
    private static SimKnowledge? Kb => EvaluationDeckTests.Kb.Value;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spamdrafter-tests", "oracle-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* au mieux */ } }

    private static readonly CookSettings Tiny = new()
    {
        Population = 6, Elites = 2, MutantsPerElite = 2, Generations = 2, ChampionEvery = 0, ScreenOpponents = 4,
        ConfirmPlayer = "rapide", ConfirmCandidates = 3, ConfirmOpponents = 4, Proposals = 2,
    };

    /// <summary>Petit oracle (appris en un passage sur des duels inventés), enregistré dans <c>dir/meta/oracle.bin</c>.</summary>
    private static DeckOracle SaveTinyOracle(SimKnowledge kb, string dir)
    {
        var rng = new Rng(5);
        var duels = Enumerable.Range(0, 200).Select(i => new PlayedDuel(Bench.RandomDeck(kb, rng), Bench.RandomDeck(kb, rng), i % 2, i)).ToList();
        var (oracle, _) = DeckOracle.Train(kb, duels, new TrainerSettings { Epochs = 1, Hidden = [4], MaxThreads = 2 });
        var path = DeckOracle.DefaultPath(dir);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        oracle.Save(path);
        return DeckOracle.Load(kb, path);
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void L_oracle_des_donnees_se_charge_ou_est_ignore_avec_une_raison()
    {
        if (Kb is not { } kb) return;
        Assert.Equal((null, null), DeckOracle.TryLoad(kb, _root));                       // absent : tri par duels, sans message

        var oracle = SaveTinyOracle(kb, _root);
        var (loaded, warning) = DeckOracle.TryLoad(kb, _root);
        Assert.Null(warning);
        Assert.NotNull(loaded);
        Assert.Equal(Sha(DeckOracle.DefaultPath(_root)), loaded!.Sha256);
        Assert.Equal(oracle.Sha256, loaded.Sha256);

        File.WriteAllBytes(DeckOracle.DefaultPath(_root), [1, 2, 3, 4, 5]);               // fichier abîmé
        var (bad, why) = DeckOracle.TryLoad(kb, _root);
        Assert.Null(bad);
        Assert.Contains("oracle de deck ignoré", why);
    }

    [Fact]
    public void Avec_l_oracle_le_Cuisinier_explore_plus_et_garde_la_confirmation_de_l_effort()
    {
        if (Kb is not { } kb) return;
        var oracle = SaveTinyOracle(kb, _root);
        foreach (var e in Enum.GetValues<Effort>())
        {
            var plain = Coordinator.CookSettingsFor(e);
            Assert.Equal(plain, Coordinator.CookSettingsFor(e, null));                    // sans oracle : rien ne change
            var with = Coordinator.CookSettingsFor(e, oracle);
            Assert.Same(oracle, with.Oracle);
            Assert.True(with.Population > plain.Population && with.Generations >= plain.Generations);
            Assert.Equal((plain.ConfirmPlayer, plain.ConfirmCandidates, plain.ConfirmOpponents, plain.ConfirmPairs),
                (with.ConfirmPlayer, with.ConfirmCandidates, with.ConfirmOpponents, with.ConfirmPairs));
        }
        // Les résultats gardés en mémoire ne se mélangent pas entre « avec » et « sans » oracle.
        Assert.NotEqual(new Coordinator(kb).CacheContext, new Coordinator(kb, SyntheticData.None with { Oracle = oracle }).CacheContext);
    }

    [Trait("Categorie", "Lent")]
    [Fact]
    public void Le_precalcul_retient_l_oracle_et_n_est_garde_qu_avec_le_meme()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(7);
        var decks = Enumerable.Range(0, 3).Select(_ => new MetaDeck(Bench.RandomDeck(kb, rng), 0.5, "x")).ToList();
        SyntheticMeta.Save(SyntheticMeta.DefaultPath(_root), kb, decks, 7, 0, false, TimeSpan.Zero);
        var cards = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).Take(1).ToList();
        var genPath = OneCardGenerations.DefaultPath(_root);

        // Pré-calcul sans oracle, puis un oracle arrive dans les données : le pré-calcul est ignoré (il ne correspond plus).
        OneCardGenerations.Build(kb, SyntheticMeta.DefaultPath(_root), genPath, cards: cards, cookOverride: Tiny);
        Assert.Null(OneCardGenerations.Read(genPath).OracleSha256);
        var oracle = SaveTinyOracle(kb, _root);
        var data = SyntheticData.Load(_root, kb);
        Assert.NotNull(data.Oracle);
        Assert.Null(data.OneCard);
        Assert.Contains("sans l'oracle", data.Warning);

        // Refait avec l'oracle : gardé, et l'empreinte est notée.
        var (content, computed) = OneCardGenerations.Build(kb, SyntheticMeta.DefaultPath(_root), genPath, cards: cards,
            cookOverride: Tiny with { Oracle = oracle }, oracle: oracle);
        Assert.Equal(1, computed);                                                         // l'ancien n'est pas repris
        Assert.Equal(oracle.Sha256, content.OracleSha256);
        var again = SyntheticData.Load(_root, kb);
        Assert.Null(again.Warning);
        Assert.NotNull(again.OneCard);
    }

    [Trait("Categorie", "Lent")]
    [Fact]
    public void La_collecte_de_duels_pour_l_oracle_reprend_et_se_relit()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(3);
        var meta = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var gens = Enumerable.Range(0, 4).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var csv = Path.Combine(_root, "duels.csv");

        var first = OracleDuels.Collect(kb, csv, 12, 9, meta, gens, "rapide", threads: 2);
        Assert.Equal((12, 0, 0), (first.Played, first.AlreadyDone, first.Errors));
        File.AppendAllText(csv, "12,carte-coupee:");                                       // arrêt brutal au milieu d'une ligne
        var second = OracleDuels.Collect(kb, csv, 20, 9, meta, gens, "rapide", threads: 2);
        Assert.Equal((8, 12), (second.Played, second.AlreadyDone));

        var lines = File.ReadAllLines(csv);
        Assert.Equal(OracleDuels.Header, lines[0]);
        Assert.Equal(Enumerable.Range(0, 20), lines.Skip(1).Select(l => int.Parse(l[..l.IndexOf(',')])).Order());
        var played = DeckOracle.ReadJournalDuels(csv);
        Assert.Equal(20, played.Count);
        Assert.All(played, p => { Assert.Equal(4, p.DeckA.Count); Assert.Equal(4, p.DeckB.Count); Assert.Equal(4, p.DeckA.Select(s => s.CardId).Distinct().Count()); });

        // Même graine : mêmes duels (l'ordre d'exécution ne compte pas).
        var csv2 = Path.Combine(_root, "duels2.csv");
        OracleDuels.Collect(kb, csv2, 20, 9, meta, gens, "rapide", threads: 3);
        Assert.Equal(lines.Skip(1).Order(StringComparer.Ordinal), File.ReadAllLines(csv2).Skip(1).Order(StringComparer.Ordinal));
    }

    [Trait("Categorie", "Lent")]
    [Fact]
    public void Sans_generations_la_collecte_se_contente_de_la_meta()
    {
        if (Kb is not { } kb) return;
        var rng = new Rng(8);
        var meta = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng)).ToList();
        var csv = Path.Combine(_root, "sans-generations.csv");
        var res = OracleDuels.Collect(kb, csv, 40, 2, meta, [], "rapide", threads: 2);
        Assert.Equal((40, 0), (res.Played, res.Errors));
        var origins = File.ReadAllLines(csv).Skip(1).Select(l => l[(l.LastIndexOf(',') + 1)..]).ToHashSet();
        Assert.DoesNotContain("variante+generation", origins);
        Assert.DoesNotContain("generation+bon", origins);
        Assert.Throws<InvalidOperationException>(() => OracleDuels.Collect(kb, Path.Combine(_root, "x.csv"), 1, 2, [], [], "rapide"));
    }

    [Fact]
    public void Une_variante_reste_un_deck_valide()
    {
        if (Kb is not { } kb) return;
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        var rng = new Rng(4);
        for (var i = 0; i < 200; i++)
        {
            var deck = Bench.RandomDeck(kb, rng);
            var v = OracleDuels.Variant(kb, ids, deck, rng, 1 + i % 2);
            Assert.Equal(deck.Count, v.Count);
            Assert.Equal(v.Count, v.Select(s => s.CardId).Distinct().Count());                 // pas de doublon (D-020)
            Assert.All(v, s => Assert.True(s.TalentId is null || kb.Card(s.CardId).Talents.Contains(s.TalentId)));
            Assert.True(v.Zip(deck).Count(p => p.First != p.Second) <= 1 + i % 2);
        }
    }
}
