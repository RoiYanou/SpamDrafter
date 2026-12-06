using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Engines.Oracle;

/// <summary>Un duel déjà joué : les deux decks et le résultat (1 = le deck A a gagné, 0 = perdu, 0,5 = égalité).</summary>
public sealed record PlayedDuel(IReadOnlyList<DuelSlot> DeckA, IReadOnlyList<DuelSlot> DeckB, float ResultA, int Group);

/// <summary>
/// Oracle de deck (D-098, avance de la phase 19) : petit réseau qui estime la probabilité que le deck A batte le deck B,
/// <b>sans jouer le duel</b> (quelques microsecondes au lieu de dizaines de millisecondes).
/// <para>
/// Description d'un deck : une case par carte (1 si la carte est dans le deck) et une case par couple « carte + talent »
/// (le même talent n'a pas le même effet sur deux cartes). Entrée du réseau : deck A puis deck B. Les deux ordres sont
/// appris (A contre B, et B contre A avec le résultat inverse) et la prédiction fait la moyenne des deux : l'oracle est
/// ainsi équitable (P(A bat B) + P(B bat A) = 1).
/// </para>
/// Appris sur des duels du joueur heuristique : il prédit donc le résultat de duels <b>simulés</b> entre IA (pas des parties
/// réelles), dans les limites du simulateur. Ce sont des réglages de l'IA (appris), pas des réglages du jeu.
/// </summary>
public sealed class DeckOracle
{
    public const int LayoutVersion = 1;

    private readonly Dictionary<string, int> _card;
    private readonly Dictionary<(string Card, string Talent), int> _pair;

    public ValueNetwork Network { get; }
    /// <summary>Nombre de cases décrivant un deck.</summary>
    public int DeckSize { get; }
    public string Signature { get; }

    private DeckOracle(SimKnowledge kb, ValueNetwork? network)
    {
        var cards = kb.Cards.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        _card = cards.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        _pair = new Dictionary<(string, string), int>();
        foreach (var c in cards)
            foreach (var t in c.Talents.Order(StringComparer.Ordinal))
                _pair.TryAdd((c.Id, t), cards.Count + _pair.Count);
        DeckSize = cards.Count + _pair.Count;
        Signature = SignatureOf(cards.Select(c => c.Id), _pair.Keys.Select(k => k.Card + ":" + k.Talent), DeckSize);
        Network = network!;   // null seulement pendant l'apprentissage (Train), jamais exposé
        if (network is not null && (network.EncoderSignature != Signature || network.Inputs != 2 * DeckSize))
            throw new InvalidOperationException(
                $"Cet oracle a appris avec d'autres cartes ou talents (empreinte {network.EncoderSignature}, ici {Signature}) : " +
                "il faut un oracle appris sur cette version de SPAM.");
    }

    private static string SignatureOf(IEnumerable<string> cards, IEnumerable<string> pairs, int size)
    {
        var text = $"oracle v{LayoutVersion}|{string.Join(',', cards)}|{string.Join(',', pairs)}|{size}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    /// <summary>Oracle utilisant un réseau déjà appris (refus clair s'il vient d'une autre version des données).</summary>
    public static DeckOracle Of(SimKnowledge kb, ValueNetwork network) => new(kb, network);

    public static DeckOracle Load(SimKnowledge kb, string path) => new(kb, ValueNetwork.Load(path)) { Sha256 = FileSha256(path) };

    /// <summary>Emplacement de l'oracle livré avec les données : <c>meta/oracle.bin</c>.</summary>
    public static string DefaultPath(string knowledgeDir) => Path.Combine(knowledgeDir, "meta", "oracle.bin");

    /// <summary>
    /// Oracle des données s'il existe et s'il convient à ces cartes et talents ; sinon null, avec la raison (fichier abîmé,
    /// appris sur une autre version de SPAM). Absent : null sans raison (le Cuisinier trie alors par des duels, comme avant).
    /// </summary>
    public static (DeckOracle? Oracle, string? Warning) TryLoad(SimKnowledge kb, string knowledgeDir)
    {
        var path = DefaultPath(knowledgeDir);
        if (!File.Exists(path)) return (null, null);
        try { return (Load(kb, path), null); }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or ArgumentException)
        {
            return (null, "oracle de deck ignoré : " + e.Message);
        }
    }

    /// <summary>Empreinte du fichier d'où vient l'oracle (null s'il n'a pas été lu dans un fichier) : un pré-calcul ou un
    /// résultat gardé en mémoire fait avec un autre oracle n'est pas réutilisé.</summary>
    public string? Sha256 { get; private init; }

    private static string FileSha256(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }

    public void Save(string path) => Network.Save(path);

    /// <summary>Cases allumées pour un deck (cartes inconnues ou talents absents : ignorés).</summary>
    internal int Indices(IReadOnlyList<DuelSlot> deck, Span<int> into)
    {
        var n = 0;
        foreach (var slot in deck)
        {
            if (!_card.TryGetValue(slot.CardId, out var c)) continue;
            into[n++] = c;
            if (slot.TalentId is { Length: > 0 } t && _pair.TryGetValue((slot.CardId, t), out var p)) into[n++] = p;
        }
        return n;
    }

    /// <summary>Probabilité (0 à 1) que <paramref name="a"/> batte <paramref name="b"/> (moyenne des deux ordres).</summary>
    public double WinProbability(IReadOnlyList<DuelSlot> a, IReadOnlyList<DuelSlot> b)
    {
        Span<float> x = stackalloc float[2 * DeckSize];
        Span<int> ia = stackalloc int[2 * a.Count];
        Span<int> ib = stackalloc int[2 * b.Count];
        var na = Indices(a, ia);
        var nb = Indices(b, ib);
        Fill(x, ia[..na], ib[..nb]);
        var ab = Network.Predict(x);
        Fill(x, ib[..nb], ia[..na]);
        var ba = Network.Predict(x);
        return 0.5 * (ab + 1 - ba);
    }

    /// <summary>Score d'un deck contre un groupe d'adversaires : moyenne des probabilités de victoire (0 à 1).</summary>
    public double Score(IReadOnlyList<DuelSlot> deck, IReadOnlyList<IReadOnlyList<DuelSlot>> opponents) =>
        opponents.Count == 0 ? 0.5 : opponents.Average(o => WinProbability(deck, o));

    /// <summary>
    /// Refonte (D-120) : calcul rapide du même score contre un groupe d'adversaires fixé. Un deck n'allume que quelques cases :
    /// la 1ʳᵉ couche du réseau est donc la somme d'une base et de quelques colonnes, calculées une fois. Résultat identique à
    /// <see cref="Score"/> (aux arrondis près), des centaines de fois plus vite.
    /// </summary>
    public FastScorer Prepare(IReadOnlyList<IReadOnlyList<DuelSlot>> opponents) => new(this, opponents);

    public sealed class FastScorer
    {
        private readonly DeckOracle _o;
        private readonly int _h;
        private readonly float[] _h0;
        private readonly float[] _delta;   // [entrée][neurone]
        private readonly float[][] _oppFirst, _oppSecond;
        private readonly int _width;

        internal FastScorer(DeckOracle o, IReadOnlyList<IReadOnlyList<DuelSlot>> opponents)
        {
            _o = o;
            var net = o.Network;
            var n = net.Inputs;
            _h = net.Layers[1];
            _width = net.Layers.Max();
            var w = net.Weights[0];
            _h0 = new float[_h];
            _delta = new float[n * _h];
            for (var i = 0; i < n; i++)
            {
                var z0 = Math.Clamp((0 - net.Mean[i]) * net.InvStd[i], -8f, 8f);
                var z1 = Math.Clamp((1 - net.Mean[i]) * net.InvStd[i], -8f, 8f);
                for (var k = 0; k < _h; k++)
                {
                    _h0[k] += w[k * n + i] * z0;
                    _delta[i * _h + k] = w[k * n + i] * (z1 - z0);
                }
            }
            for (var k = 0; k < _h; k++) _h0[k] += net.Biases[0][k];
            _oppFirst = opponents.Select(d => Sum(d, 0)).ToArray();
            _oppSecond = opponents.Select(d => Sum(d, o.DeckSize)).ToArray();
        }

        public int Hidden => _h;

        /// <summary>Somme des colonnes d'un deck placé en premier (offset 0) ou en second (offset = taille d'un deck).</summary>
        public float[] Sum(IReadOnlyList<DuelSlot> deck, int offset)
        {
            var v = new float[_h];
            Span<int> idx = stackalloc int[2 * deck.Count];
            var m = _o.Indices(deck, idx);
            foreach (var i in idx[..m]) Add(v, i + offset);
            return v;
        }

        /// <summary>Ajoute la colonne de l'entrée <paramref name="input"/> à <paramref name="v"/>.</summary>
        public void Add(float[] v, int input)
        {
            var d = _delta.AsSpan(input * _h, _h);
            for (var k = 0; k < _h; k++) v[k] += d[k];
        }

        /// <summary>Cases allumées par une carte (et son talent) : index de la carte, puis du couple carte + talent s'il existe.</summary>
        public int Inputs(DuelSlot slot, Span<int> into) => _o.Indices([slot], into);
        public int DeckSize => _o.DeckSize;

        /// <summary>Score (0 à 1) d'un deck décrit par ses sommes « en premier » et « en second ».</summary>
        public double Score(float[] first, float[] second, float[] a, float[] b)
        {
            double total = 0;
            for (var j = 0; j < _oppFirst.Length; j++)
            {
                for (var k = 0; k < _h; k++) a[k] = _h0[k] + first[k] + _oppSecond[j][k];
                var ab = ValueNetwork.Sigmoid(_o.Network.FinishFromFirstLayer(a, b));
                for (var k = 0; k < _h; k++) a[k] = _h0[k] + _oppFirst[j][k] + second[k];
                var ba = ValueNetwork.Sigmoid(_o.Network.FinishFromFirstLayer(a, b));
                total += 0.5 * (ab + 1 - ba);
            }
            return _oppFirst.Length == 0 ? 0.5 : total / _oppFirst.Length;
        }

        public double Score(IReadOnlyList<DuelSlot> deck) => Score(Sum(deck, 0), Sum(deck, _o.DeckSize), Scratch(), Scratch());
        public float[] Scratch() => new float[_width];
    }

    private void Fill(Span<float> x, ReadOnlySpan<int> first, ReadOnlySpan<int> second)
    {
        x.Clear();
        foreach (var i in first) x[i] = 1;
        foreach (var i in second) x[DeckSize + i] = 1;
    }

    // ================================================================ apprentissage

    /// <summary>Exemples : chaque duel donne deux exemples (A contre B, B contre A) du même groupe.</summary>
    private sealed class Examples : ITrainingSet
    {
        private readonly int[] _start, _countA, _countB, _group;
        private readonly int[] _indices;
        private readonly float[] _target;
        public int Count => _target.Length;
        public int Dimension { get; }

        public Examples(DeckOracle oracle, IReadOnlyList<PlayedDuel> duels)
        {
            Dimension = 2 * oracle.DeckSize;
            var n = 2 * duels.Count;
            _start = new int[n]; _countA = new int[n]; _countB = new int[n]; _group = new int[n]; _target = new float[n];
            var all = new List<int>();
            Span<int> a = stackalloc int[64];
            Span<int> b = stackalloc int[64];
            for (var d = 0; d < duels.Count; d++)
            {
                var duel = duels[d];
                var na = oracle.Indices(duel.DeckA, a);
                var nb = oracle.Indices(duel.DeckB, b);
                for (var side = 0; side < 2; side++)
                {
                    var k = 2 * d + side;
                    _start[k] = all.Count;
                    ReadOnlySpan<int> first = side == 0 ? a[..na] : b[..nb];
                    ReadOnlySpan<int> second = side == 0 ? b[..nb] : a[..na];
                    foreach (var i in first) all.Add(i);
                    foreach (var i in second) all.Add(oracle.DeckSize + i);
                    _countA[k] = first.Length; _countB[k] = second.Length;
                    _group[k] = duel.Group;
                    _target[k] = side == 0 ? duel.ResultA : 1 - duel.ResultA;
                }
            }
            _indices = all.ToArray();
        }

        public void Row(int index, Span<float> into)
        {
            into[..Dimension].Clear();
            var s = _start[index];
            for (var i = 0; i < _countA[index] + _countB[index]; i++) into[_indices[s + i]] = 1;
        }

        public float Target(int index) => _target[index];
        public int Group(int index) => _group[index];
    }

    /// <summary>Apprend un oracle sur des duels déjà joués.</summary>
    public static (DeckOracle Oracle, TrainingResult Result) Train(SimKnowledge kb, IReadOnlyList<PlayedDuel> duels, TrainerSettings settings,
        IProgress<EpochReport>? progress = null, CancellationToken cancel = default)
    {
        var empty = new DeckOracle(kb, null);
        var result = ValueTrainer.Train(new Examples(empty, duels), empty.Signature, settings, progress, cancel);
        return (new DeckOracle(kb, result.Network), result);
    }

    // ================================================================ lecture des duels des collectes

    /// <summary>
    /// Lit le <c>duels.csv</c> d'un journal de collecte (phase 17) : numéro, deck 0, deck 1 (« carte:talent » séparés par « | »),
    /// vainqueur (0, 1 ou vide = égalité). <paramref name="groupOffset"/> distingue les duels de plusieurs journaux.
    /// </summary>
    public static List<PlayedDuel> ReadJournalDuels(string csvPath, int groupOffset = 0)
    {
        var list = new List<PlayedDuel>();
        foreach (var line in File.ReadLines(csvPath).Skip(1))
        {
            var f = line.Split(',');
            if (f.Length < 4 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) continue;
            float result = f[3] switch { "0" => 1, "1" => 0, _ => 0.5f };
            list.Add(new PlayedDuel(ParseDeck(f[1]), ParseDeck(f[2]), result, groupOffset + n));
        }
        return list;
    }

    internal static IReadOnlyList<DuelSlot> ParseDeck(string text) => text.Split('|').Select(s =>
    {
        var cut = s.IndexOf(':');
        var card = cut < 0 ? s : s[..cut];
        var talent = cut < 0 ? "" : s[(cut + 1)..];
        return new DuelSlot(card, talent.Length == 0 ? null : talent);
    }).ToList();
}
