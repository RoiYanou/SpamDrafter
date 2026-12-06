using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Data;

namespace SpamDrafter.Engines.Oracle;

/// <summary>
/// Essai du 04/12/2026 (idée « oracle qui lit les notions ») : oracle de deck qui ne connaît <b>aucun nom de carte</b>. Chaque
/// carte est décrite par sa fiche (<see cref="CardSheet"/> : dégâts, soins, protection, éléments produits et utilisés, Tox…,
/// talent compris) ; un deck est décrit par la somme et le maximum des fiches de ses cartes et par l'accord entre les éléments
/// qu'il produit et ceux qu'il utilise. Les mêmes chiffres existent dans toutes les versions de SPAM : un oracle appris sur une
/// version peut noter les decks d'une autre (cartes modifiées ou nouvelles comprises). Même réseau et même apprentissage que
/// <see cref="DeckOracle"/> ; les deux ordres (A contre B, B contre A) sont moyennés.
/// </summary>
public sealed class SheetOracle
{
    public const int LayoutVersion = 1;

    /// <summary>Éléments du jeu (🔒 règles du jeu, les mêmes dans toutes les versions lues).</summary>
    private static readonly string[] Elements = ["fire", "water", "earth", "nature", "light", "shadow", "divine"];

    private static readonly (string Name, Func<CardSheet, double> Get)[] Scalars =
    [
        ("pv", s => s.Hp / 100.0),
        ("spamtons", s => s.SpamtonsPerTurn),
        ("degats", s => s.DamagePerTurn / 10),
        ("frappe-tout", s => s.HitsAll ? 1 : 0),
        ("detruit", s => s.DestroysPerTurn),
        ("coupe-pv", s => s.HpCutPerTurn / 10),
        ("soin", s => s.HealPerTurn / 10),
        ("critique", s => s.CritChance),
        ("ratio-critique", s => s.CritRatio),
        ("rate", s => s.MissChance),
        ("ecart", s => s.Spread),
        ("donne-critique", s => s.GivesCrit),
        ("donne-ratio", s => s.GivesCritRatio),
        ("donne-base", s => s.GivesBaseDamage),
        ("donne-pv", s => s.GivesHpMax / 10),
        ("donne-resistance", s => s.GivesResistance),
        ("donne-precision", s => s.GivesAccuracy),
        ("equipe-critique", s => s.TeamCritGiven),
        ("equipe-precision", s => s.TeamAccuracyGiven),
        ("equipe-base", s => s.TeamBaseDamageGiven),
        ("sac", s => s.BagLevels),
        ("provoque", s => s.Taunts ? 1 : 0),
        ("bouclier", s => s.Shields ? 1 : 0),
        ("fait-rater", s => s.EnemyMiss),
        ("ralentit", s => s.EnemyCooldown),
        ("baisse-resistance", s => s.EnemyResistanceDown),
        ("vole-niveaux", s => s.EnemyLevelsDrain),
        ("poison", s => s.PoisonPerTurn),
        ("coups", s => s.HitsPerTurn),
        ("lignes", s => s.HitLines),
        ("grandit-degats", s => s.SelfDamageGrowth),
        ("grandit-pv", s => s.SelfHpGrowth / 10),
        ("grandit-critique", s => s.SelfCritGrowth),
        ("equipe-critique-tour", s => s.TeamCritPerTurn),
        ("tempo", s => s.GivesTempo),
        ("ralentit-tout", s => s.SlowsWholeBoard ? 1 : 0),
        ("immunite", s => s.GivesImmunity ? 1 : 0),
        ("pourcent-pv", s => s.PercentHpDamage),
        ("cout-pv", s => s.SelfHpCost / 10),
        ("releve", s => s.LiftsAllyTo),
        ("soin-allie", s => s.AllyHealUseful / 10),
        ("soin-soi", s => s.SelfHealPerTurn / 10),
        ("resistance-equipe", s => s.TeamResistanceGiven),
        ("resistance-soi", s => s.SelfResistanceGiven),
        ("bouclier-allie", s => s.AllyShields ? 1 : 0),
        ("berserk", s => s.TeamPowerBoost),
        ("fumee", s => s.HidesTeam ? 1 : 0),
        ("accelere-par-soin", s => s.AllyTempo),
        ("soin-nuisible", s => s.HealsHarm ? 1 : 0),
        ("se-protege", s => s.SelfCare),
        ("contrecoup", s => s.SelfRecoil),
        ("multiplie", s => s.LevelMultiplier),
        ("eclabousse", s => s.SplashShare),
        ("niveaux-tous", s => s.ExtraLevelsAll),
        ("spamtons-en-plus", s => s.ExtraSpamtons),
        ("degats-spamtons", s => s.SpamtonDamage ? 1 : 0),
        ("degats-pv-manquants", s => s.DamageFromMissingHp ? 1 : 0),
        ("controle-critique", s => s.ControlOnCrit ? 1 : 0),
        ("finisseur", s => s.RoleRaw.GetValueOrDefault(CardRole.Finisher)),
        ("moteur", s => s.RoleRaw.GetValueOrDefault(CardRole.Engine)),
        ("protecteur", s => s.RoleRaw.GetValueOrDefault(CardRole.Protector)),
        ("soutien", s => s.RoleRaw.GetValueOrDefault(CardRole.Support)),
        ("controle", s => s.RoleRaw.GetValueOrDefault(CardRole.Control)),
    ];

    private static readonly int ScalarCount = Scalars.Length;
    private static readonly int E = Elements.Length;
    /// <summary>Par carte : chiffres simples, puis élément (une case), niveaux produits, niveaux utilisés, dégâts par élément.</summary>
    private static readonly int CardCount = ScalarCount + 4 * E;
    /// <summary>Par deck : somme des cartes, maximum des chiffres simples, puis accord des éléments (couvert, manquant, en trop).</summary>
    public static readonly int DeckSize = CardCount + ScalarCount + 3 * E + 2;

    public static string Signature { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"fiches v{LayoutVersion}|{string.Join(',', Scalars.Select(x => x.Name))}|{string.Join(',', Elements)}|{DeckSize}")))[..16].ToLowerInvariant();

    public ValueNetwork Network { get; }
    private readonly SimKnowledge _kb;
    private readonly ConcurrentDictionary<string, float[]> _decks = new(StringComparer.Ordinal);

    private SheetOracle(SimKnowledge kb, ValueNetwork? network)
    {
        _kb = kb;
        Network = network!;
        if (network is not null && (network.EncoderSignature != Signature || network.Inputs != 2 * DeckSize))
            throw new InvalidOperationException($"Ce fichier n'est pas un oracle « fiches » de cette forme (empreinte {network.EncoderSignature}, ici {Signature}).");
    }

    public static SheetOracle Load(SimKnowledge kb, string path) => new(kb, ValueNetwork.Load(path));
    public void Save(string path) => Network.Save(path);

    /// <summary>Chiffres d'un deck (gardés en mémoire).</summary>
    public float[] Describe(IReadOnlyList<DuelSlot> deck) =>
        _decks.GetOrAdd(string.Join('|', deck.Select(s => s.CardId + ":" + s.TalentId)), _ => Encode(_kb, deck));

    private static float[] Encode(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        var v = new float[DeckSize];
        var max = new double[ScalarCount];
        Array.Fill(max, double.MinValue);
        var gen = new double[E];
        var cost = new double[E];
        double bag = 0, anyLevels = 0;
        foreach (var slot in deck)
        {
            var s = CardSheet.Of(kb, slot.CardId, slot.TalentId);
            for (var i = 0; i < ScalarCount; i++)
            {
                var x = Scalars[i].Get(s);
                if (double.IsNaN(x) || double.IsInfinity(x)) x = 0;
                v[i] += (float)x;
                max[i] = Math.Max(max[i], x);
            }
            var o = ScalarCount;
            for (var e = 0; e < E; e++)
            {
                if (s.Element == Elements[e]) v[o + e] += 1;
                var g = s.Generates.GetValueOrDefault(Elements[e]);
                var c = s.LevelCost.GetValueOrDefault(Elements[e]);
                v[o + E + e] += (float)g;
                v[o + 2 * E + e] += (float)c;
                v[o + 3 * E + e] += (float)(s.Damage.GetValueOrDefault(Elements[e]) / 10);
                gen[e] += g; cost[e] += c;
            }
            bag += s.BagLevels;
            anyLevels += s.Generates.GetValueOrDefault("*") + s.ExtraLevelsAll;
        }
        var p = CardCount;
        for (var i = 0; i < ScalarCount; i++) v[p + i] = (float)(deck.Count == 0 ? 0 : max[i]);
        p += ScalarCount;
        for (var e = 0; e < E; e++)
        {
            v[p + e] = (float)Math.Min(gen[e], cost[e]);              // niveaux utilisés et produits dans le deck
            v[p + E + e] = (float)Math.Max(0, cost[e] - gen[e]);     // niveaux utilisés, pas produits
            v[p + 2 * E + e] = (float)Math.Max(0, gen[e] - cost[e]); // niveaux produits, pas utilisés
        }
        p += 3 * E;
        v[p] = (float)bag;
        v[p + 1] = (float)anyLevels;
        return v;
    }

    /// <summary>Probabilité (0 à 1) que <paramref name="a"/> batte <paramref name="b"/> (moyenne des deux ordres).</summary>
    public double WinProbability(IReadOnlyList<DuelSlot> a, IReadOnlyList<DuelSlot> b)
    {
        var x = new float[2 * DeckSize];
        var da = Describe(a);
        var db = Describe(b);
        da.CopyTo(x, 0); db.CopyTo(x, DeckSize);
        var ab = Network.Predict(x);
        db.CopyTo(x, 0); da.CopyTo(x, DeckSize);
        var ba = Network.Predict(x);
        return 0.5 * (ab + 1 - ba);
    }

    public double Score(IReadOnlyList<DuelSlot> deck, IReadOnlyList<IReadOnlyList<DuelSlot>> opponents) =>
        opponents.Count == 0 ? 0.5 : opponents.Average(o => WinProbability(deck, o));

    // ================================================================ apprentissage

    /// <summary>Duels d'une version de SPAM (lus avec les données de cette version).</summary>
    public sealed record VersionDuels(SimKnowledge Kb, IReadOnlyList<PlayedDuel> Duels);

    private sealed class Examples : ITrainingSet
    {
        private readonly List<float[]> _a = [], _b = [];
        private readonly List<float> _t = [];
        private readonly List<int> _g = [];
        public int Count => _t.Count;
        public int Dimension => 2 * DeckSize;

        public Examples(IEnumerable<VersionDuels> sets)
        {
            var group = 0;
            foreach (var set in sets)
            {
                var o = new SheetOracle(set.Kb, null);
                foreach (var d in set.Duels)
                {
                    if (!Known(set.Kb, d.DeckA) || !Known(set.Kb, d.DeckB)) continue;
                    var a = o.Describe(d.DeckA);
                    var b = o.Describe(d.DeckB);
                    _a.Add(a); _b.Add(b); _t.Add(d.ResultA); _g.Add(group);
                    _a.Add(b); _b.Add(a); _t.Add(1 - d.ResultA); _g.Add(group);
                    group++;
                }
            }
        }

        private static bool Known(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
        {
            foreach (var s in deck)
                try { kb.Card(s.CardId); } catch (Exception) { return false; }
            return true;
        }

        public void Row(int index, Span<float> into)
        {
            _a[index].CopyTo(into);
            _b[index].CopyTo(into[DeckSize..]);
        }

        public float Target(int index) => _t[index];
        public int Group(int index) => _g[index];
    }

    /// <summary>Apprend un oracle « fiches » sur des duels d'une ou plusieurs versions de SPAM.</summary>
    public static (SheetOracle Oracle, TrainingResult Result) Train(SimKnowledge kb, IEnumerable<VersionDuels> sets, TrainerSettings settings,
        IProgress<EpochReport>? progress = null, CancellationToken cancel = default)
    {
        var result = ValueTrainer.Train(new Examples(sets), Signature, settings, progress, cancel);
        return (new SheetOracle(kb, result.Network), result);
    }
}
