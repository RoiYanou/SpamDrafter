using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Evaluation;

/// <summary>Un deck du test de fidélité : nom lisible, origine (méta, variante, hasard, cuisinier…) et cartes.</summary>
public sealed record FidelityDeck(string Name, string Origin, IReadOnlyList<DuelSlot> Deck);

/// <summary>
/// Notes d'un juge pour chaque deck (score contre le groupe d'adversaires, 0 à 1), et les mêmes notes calculées sur deux
/// moitiés séparées des duels (pour mesurer la part de hasard). Un juge « oracle » n'a pas de hasard : ses moitiés sont égales.
/// </summary>
public sealed record FidelityJudge(string Judge, string Key, IReadOnlyList<double> Scores, IReadOnlyList<double> HalfA,
    IReadOnlyList<double> HalfB, int Duels, int Errors, int Unfinished, double Seconds);

/// <summary>
/// Accord d'un juge avec la référence.
/// <para><see cref="Spearman"/> : accord des classements (1 = mêmes rangs). <see cref="Reliability"/> : fidélité du juge à
/// lui-même (deux moitiés de ses duels, corrigée pour le total). <see cref="Corrected"/> : accord une fois retiré le hasard des
/// deux mesures (estimation). <see cref="TopShare"/> : part des meilleurs decks de la référence que le juge met aussi en tête.</para>
/// </summary>
/// <para><see cref="SpearmanGood"/> : accord des classements parmi les bons decks seulement (la moitié haute selon la référence) :
/// c'est là que le Cuisinier doit choisir ; les decks faibles, faciles à reconnaître, gonflent le <see cref="Spearman"/> global.</para>
public sealed record FidelityRow(string Judge, double Spearman, double Pearson, double Reliability, double Corrected, double TopShare, int TopCount,
    double SpearmanGood = double.NaN, int GoodCount = 0);

/// <summary>Un deck sur lequel le juge et la référence ne sont pas d'accord : rangs en centiles (0 = le plus faible, 100 = le plus fort).</summary>
public sealed record FidelityGap(int Deck, double JudgeScore, double ReferenceScore, double JudgeRank, double ReferenceRank)
{
    /// <summary>Positif : le juge surestime le deck ; négatif : il le sous-estime.</summary>
    public double RankGap => JudgeRank - ReferenceRank;
}

/// <summary>
/// Test de fidélité du classement des decks (phase 19, lot D, D-104) : des « juges » (oracle de deck, joueur rapide,
/// heuristique…) notent chaque deck contre un même groupe d'adversaires, comme le fait le Cuisinier ; on compare leur
/// classement à celui du joueur de référence (le plus fort). Un juge fidèle range les decks comme la référence.
/// Chaque juge qui joue des duels fait jouer les deux camps par le même joueur (comme le Cuisinier). Les notes de chaque juge
/// sont gardées dans un fichier : un test arrêté reprend sans rejouer les juges déjà faits.
/// </summary>
public static class DeckFidelity
{
    public const string OracleJudge = "oracle";
    /// <summary>Juge « oracle:&lt;fichier&gt; » (phase 20) : un autre oracle de deck que celui des données, pour comparer deux oracles.</summary>
    public const string OracleFilePrefix = "oracle:";

    /// <summary>Juge « fiches:&lt;fichier&gt; » (04/12/2026) : oracle qui lit les fiches des cartes au lieu de leurs noms.</summary>
    public const string SheetFilePrefix = "fiches:";

    public static bool IsOracle(string judge) => judge == OracleJudge || judge.StartsWith(OracleFilePrefix, StringComparison.OrdinalIgnoreCase)
                                                  || judge.StartsWith(SheetFilePrefix, StringComparison.OrdinalIgnoreCase);

    private static string? SheetFile(string judge) =>
        judge.StartsWith(SheetFilePrefix, StringComparison.OrdinalIgnoreCase) ? judge[SheetFilePrefix.Length..].Trim('"') : null;

    /// <summary>Oracle d'un juge « oracle » (celui des données) ou « oracle:&lt;fichier&gt; » (lu dans ce fichier).</summary>
    public static DeckOracle? OracleOf(SimKnowledge kb, string judge, DeckOracle? dataOracle) =>
        judge == OracleJudge ? dataOracle
        : judge.StartsWith(OracleFilePrefix, StringComparison.OrdinalIgnoreCase) ? DeckOracle.Load(kb, judge[OracleFilePrefix.Length..].Trim('"'))
        : null;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Decks à classer : toute la méta, des variantes de la méta (1 ou 2 changements), des decks au hasard, puis
    /// <paramref name="extra"/> (par exemple des propositions du Cuisinier). Pas de doublon.
    /// </summary>
    public static IReadOnlyList<FidelityDeck> BuildDecks(SimKnowledge kb, IReadOnlyList<IReadOnlyList<DuelSlot>> meta, int variants,
        int random, ulong seed, IEnumerable<FidelityDeck>? extra = null)
    {
        var rng = new Rng(seed * 7_919UL + 13);
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        var list = new List<FidelityDeck>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(FidelityDeck d) { if (seen.Add(Key(d.Deck))) list.Add(d); }
        for (var i = 0; i < meta.Count; i++) Add(new($"Méta {i + 1:00}", "méta", meta[i]));
        for (var i = 0; meta.Count > 0 && i < variants; i++)
        {
            var from = rng.Next(0, meta.Count);
            Add(new($"Variante {i + 1:00} (de Méta {from + 1:00})", "variante", OracleDuels.Variant(kb, ids, meta[from], rng, rng.NextDouble() < 0.7 ? 1 : 2)));
        }
        for (var i = 0; i < random; i++) Add(new($"Hasard {i + 1:00}", "hasard", Bench.RandomDeck(kb, rng)));
        foreach (var d in extra ?? []) Add(d);
        return list;
    }

    /// <summary>Adversaires : toute la méta et <paramref name="random"/> decks au hasard (graine à part des decks à classer).</summary>
    public static IReadOnlyList<IReadOnlyList<DuelSlot>> BuildField(SimKnowledge kb, IReadOnlyList<IReadOnlyList<DuelSlot>> meta, int random, ulong seed)
    {
        var rng = new Rng(seed * 104_729UL + 71);
        return [.. meta, .. Enumerable.Range(0, random).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, rng))];
    }

    public static string Key(IReadOnlyList<DuelSlot> deck) => string.Join("|", deck.Select(s => s.CardId + "/" + s.TalentId));

    /// <summary>Empreinte de ce qui fixe les notes d'un juge : version, poids du joueur, decks, adversaires, paires, graine, oracle.</summary>
    public static string JudgeKey(SimKnowledge kb, string judge, IReadOnlyList<FidelityDeck> decks, IReadOnlyList<IReadOnlyList<DuelSlot>> field,
        int pairs, ulong seed, DeckOracle? oracle)
    {
        var text = $"{kb.GameVersion}\n{PlayerWeightsFile.Fingerprint(kb.PlayerWeights)}\n{judge}\n{pairs}\n{seed}\n" +
                   (SheetFile(judge) is { } sf ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sf)))
                    : IsOracle(judge) ? OracleOf(kb, judge, oracle) is { } o ? o.Sha256 ?? o.Signature : "-" : "") + "\n" +
                   string.Join('/', decks.Select(d => Key(d.Deck))) + "\n" + string.Join('/', field.Select(Key));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    public static string JudgePath(string dir, string judge) =>
        Path.Combine(dir, "juges", string.Concat(judge.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or ';' or '=' ? '_' : c)) + ".json");

    /// <summary>
    /// Notes d'un juge (reprises du fichier si les réglages n'ont pas changé). Juge « oracle » : moyenne des probabilités de victoire
    /// prédites par l'oracle. Autre juge : nom d'un joueur, qui joue les deux camps ; <paramref name="pairs"/> paires de duels
    /// (places échangées) par adversaire. Moitiés : duels dont (adversaire + paire) est pair, ou impair.
    /// </summary>
    public static FidelityJudge Judge(SimKnowledge kb, string dir, string judge, IReadOnlyList<FidelityDeck> decks,
        IReadOnlyList<IReadOnlyList<DuelSlot>> field, int pairs, ulong seed, DeckOracle? oracle = null, Action<string>? report = null,
        CancellationToken cancel = default)
    {
        var key = JudgeKey(kb, judge, decks, field, pairs, seed, oracle);
        var path = JudgePath(dir, judge);
        if (File.Exists(path) && JsonSerializer.Deserialize<FidelityJudge>(File.ReadAllText(path)) is { } old && old.Key == key && old.Judge == judge)
        {
            report?.Invoke($"{judge} : déjà fait ({old.Duels} duels), repris.");
            return old;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        FidelityJudge result;
        if (SheetFile(judge) is { } sheetFile)
        {
            var sheet = SheetOracle.Load(kb, sheetFile);
            var scores = decks.Select(d => sheet.Score(d.Deck, field)).ToList();
            result = new FidelityJudge(judge, key, scores, scores, scores, 0, 0, 0, watch.Elapsed.TotalSeconds);
        }
        else if (IsOracle(judge))
        {
            var judgeOracle = OracleOf(kb, judge, oracle) ?? throw new ArgumentException("Juge « oracle » demandé, mais aucun oracle de deck n'est chargé.");
            var scores = decks.Select(d => judgeOracle.Score(d.Deck, field)).ToList();
            result = new FidelityJudge(judge, key, scores, scores, scores, 0, 0, 0, watch.Elapsed.TotalSeconds);
        }
        else
        {
            if (PlayerCatalog.Factory(judge) is null) throw new ArgumentException($"Juge inconnu : {judge}.");
            report?.Invoke($"{judge} : {decks.Count} decks × {field.Count} adversaires × {2 * pairs} duels = {decks.Count * field.Count * 2 * pairs} duels…");
            var total = decks.Count * field.Count * 2 * pairs;
            var last = DateTime.UtcNow;
            var progress = new Direct(n =>
            {
                if (report is null || DateTime.UtcNow - last < TimeSpan.FromMinutes(2)) return;
                last = DateTime.UtcNow;
                var left = TimeSpan.FromSeconds(watch.Elapsed.TotalSeconds * (total - n) / Math.Max(1, n));
                report($"  {judge} : {n}/{total} duels, reste ≈ {left:hh\\:mm}");
            });
            var evals = DeckEvaluator.EvaluateMany(kb, decks.Select(d => d.Deck).ToList(), ReferenceField.Of(field),
                new EvaluationSettings { Player = judge, PairsPerOpponent = pairs, Seed = seed, CollectStats = false }, cancel, progress);
            static double Half(DeckEvaluation e, int parity)
            {
                var g = e.Games.Where(x => x.Error is null && (x.Opponent + x.Pair) % 2 == parity).ToList();
                return g.Count == 0 ? 0.5 : g.Average(x => x.Outcome > 0 ? 1.0 : x.Outcome == 0 ? 0.5 : 0.0);
            }
            result = new FidelityJudge(judge, key, evals.Select(e => e.Score).ToList(), evals.Select(e => Half(e, 0)).ToList(),
                evals.Select(e => Half(e, 1)).ToList(), evals.Sum(e => e.Games.Count), evals.Sum(e => e.Errors),
                evals.Sum(e => e.Games.Count(g => g.Error == "partie non terminée")), Math.Round(watch.Elapsed.TotalSeconds, 1));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(result, Json));
        File.Move(path + ".tmp", path, overwrite: true);
        report?.Invoke($"{judge} : fait en {watch.Elapsed:hh\\:mm\\:ss} ({result.Errors} erreur(s)).");
        return result;
    }

    /// <summary>Fidélité d'un juge à lui-même : accord des classements de ses deux moitiés, corrigé pour le total (Spearman-Brown).</summary>
    public static double Reliability(FidelityJudge j)
    {
        if (IsOracle(j.Judge) || j.HalfA.SequenceEqual(j.HalfB)) return 1;
        var r = Statistics.Spearman(j.HalfA, j.HalfB);
        return r <= 0 ? 0 : 2 * r / (1 + r);
    }

    /// <summary>Compare un juge à la référence.</summary>
    public static FidelityRow Compare(FidelityJudge judge, FidelityJudge reference)
    {
        var rho = Statistics.Spearman(judge.Scores, reference.Scores);
        var relJ = Reliability(judge);
        var relR = Reliability(reference);
        var corrected = relJ > 0 && relR > 0 ? Math.Min(1, rho / Math.Sqrt(relJ * relR)) : double.NaN;
        var n = judge.Scores.Count;
        var top = Math.Max(1, (int)Math.Round(n / 10.0));
        static HashSet<int> Best(IReadOnlyList<double> v, int k) =>
            [.. Enumerable.Range(0, v.Count).OrderByDescending(i => v[i]).ThenBy(i => i).Take(k)];
        var share = Best(judge.Scores, top).Intersect(Best(reference.Scores, top)).Count() / (double)top;
        var good = Enumerable.Range(0, n).OrderByDescending(i => reference.Scores[i]).ThenBy(i => i).Take(n / 2).ToList();
        var rhoGood = good.Count >= 3 ? Statistics.Spearman(good.Select(i => judge.Scores[i]).ToList(), good.Select(i => reference.Scores[i]).ToList()) : double.NaN;
        return new FidelityRow(judge.Judge, rho, Statistics.Pearson(judge.Scores, reference.Scores), relJ, corrected, share, top, rhoGood, good.Count);
    }

    /// <summary>Decks rangés par écart de rang entre le juge et la référence (en centiles), les plus grands écarts d'abord.</summary>
    public static IReadOnlyList<FidelityGap> Gaps(FidelityJudge judge, FidelityJudge reference)
    {
        var n = judge.Scores.Count;
        double Pct(double rank) => n <= 1 ? 50 : 100 * (rank - 1) / (n - 1);
        var rj = Statistics.Ranks(judge.Scores);
        var rr = Statistics.Ranks(reference.Scores);
        return Enumerable.Range(0, n).Select(i => new FidelityGap(i, judge.Scores[i], reference.Scores[i], Pct(rj[i]), Pct(rr[i])))
            .OrderByDescending(g => Math.Abs(g.RankGap)).ThenBy(g => g.Deck).ToList();
    }

    private sealed class Direct(Action<int> then) : IProgress<int>
    {
        public void Report(int value) => then(value);
    }
}
