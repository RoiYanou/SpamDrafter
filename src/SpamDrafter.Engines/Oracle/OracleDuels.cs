using System.Collections.Concurrent;
using System.Diagnostics;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Oracle;

/// <summary>Avancement d'une collecte de duels pour l'oracle.</summary>
public sealed record OracleDuelsProgress(int Done, int Total, int Errors, double DuelsPerSecond, TimeSpan? Remaining);

/// <summary>Bilan : duels joués pendant cet appel, déjà présents, erreurs, arrêt demandé.</summary>
public sealed record OracleDuelsResult(int Played, int AlreadyDone, int Errors, bool Cancelled, TimeSpan Elapsed);

/// <summary>
/// Collecte de duels pour l'oracle de deck (D-098, 21/11/2026) : seulement le résultat des duels (pas de positions), entre de bons
/// decks et leurs <b>variantes</b> (une ou deux cartes ou talents changés), c'est-à-dire les décisions que prend le Grand Cuisinier.
/// <para>Mélange : variante contre la méta 35 % ; variante contre une génération 20 % ; deux variantes d'un même deck 15 % ;
/// génération contre bon deck 15 % ; deck au hasard contre bon deck 15 %. Les bons decks sont ceux de la méta synthétique et des
/// générations à une carte livrées avec les données. Sans générations (version de SPAM sans pré-calcul), les bons decks sont ceux de
/// la méta et leurs variantes : « variante contre une génération » devient « variante contre une variante de la méta », et
/// « génération contre bon deck » devient « variante à deux changements contre bon deck ».</para>
/// Fichier écrit au format des <c>duels.csv</c> des collectes (lu par <see cref="DeckOracle.ReadJournalDuels"/>), par lots :
/// une collecte arrêtée reprend là où elle s'était arrêtée. Chaque duel a sa propre graine : le résultat ne dépend pas de l'ordre.
/// </summary>
public static class OracleDuels
{
    public const string Header = "duel,deck0,deck1,vainqueur,rounds,origine";

    public static OracleDuelsResult Collect(SimKnowledge kb, string csvPath, int total, ulong seed,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, IReadOnlyList<IReadOnlyList<DuelSlot>> generations,
        string player = "heuristique", int threads = 0, Action<OracleDuelsProgress>? report = null, CancellationToken cancel = default)
    {
        if (meta.Count == 0)
            throw new InvalidOperationException("Il faut la méta synthétique des données pour choisir les bons decks.");
        var factory = PlayerCatalog.Factory(player) ?? throw new ArgumentException($"Joueur inconnu : {player}.");
        var good = meta.Concat(generations).ToList();
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();

        var done = new HashSet<int>();
        if (File.Exists(csvPath))
        {
            foreach (var line in File.ReadLines(csvPath).Skip(1))
            {
                var cut = line.IndexOf(',');
                // Une ligne coupée (arrêt brutal) n'a pas ses 6 champs : elle est rejouée.
                if (cut > 0 && line.Count(c => c == ',') == 5 && int.TryParse(line.AsSpan(0, cut), out var n)) done.Add(n);
            }
            RemoveBrokenTail(csvPath);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(csvPath))!);
            File.WriteAllText(csvPath, Header + "\n");
        }

        var pending = Enumerable.Range(0, total).Where(n => !done.Contains(n)).ToList();
        var buffer = new ConcurrentQueue<string>();
        var played = 0;
        var errors = 0;
        var watch = Stopwatch.StartNew();
        using var writer = new StreamWriter(csvPath, append: true);
        var gate = new object();
        void Flush() { lock (gate) { while (buffer.TryDequeue(out var s)) writer.Write(s); writer.Flush(); } }

        var cancelled = false;
        try
        {
            Parallel.ForEach(pending, new ParallelOptions
            {
                MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2),
                CancellationToken = cancel,
            }, n =>
            {
                var rng = new Rng(seed * 1_000_003UL + (ulong)n);
                var (a, b, origin) = Plan(kb, ids, meta, generations, good, rng);
                var duelSeed = rng.NextULong();
                var p0 = rng.NextULong();
                var p1 = rng.NextULong();
                try
                {
                    var duel = new Duel(kb, a, b, duelSeed) { Log = { Enabled = false } };
                    var r = DuelRunner.Play(duel, factory(p0), factory(p1));
                    var winner = r.Winner is 0 or 1 ? r.Winner.Value.ToString() : "";
                    buffer.Enqueue($"{n},{Text(a)},{Text(b)},{winner},{r.Rounds},{origin}\n");
                }
                catch (Exception) when (!cancel.IsCancellationRequested) { Interlocked.Increment(ref errors); }
                var k = Interlocked.Increment(ref played);
                if (k % 500 == 0)
                {
                    Flush();
                    var rate = k / Math.Max(0.001, watch.Elapsed.TotalSeconds);
                    report?.Invoke(new OracleDuelsProgress(done.Count + k, total, Volatile.Read(ref errors), rate,
                        TimeSpan.FromSeconds((pending.Count - k) / Math.Max(0.001, rate))));
                }
            });
        }
        catch (OperationCanceledException) { cancelled = true; }
        Flush();
        return new OracleDuelsResult(played, done.Count, errors, cancelled, watch.Elapsed);
    }

    /// <summary>Retire une dernière ligne incomplète (arrêt brutal pendant l'écriture), pour que les ajouts repartent proprement.</summary>
    private static void RemoveBrokenTail(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        if (f.Length == 0) return;
        f.Seek(-1, SeekOrigin.End);
        if (f.ReadByte() == '\n') return;
        var pos = f.Length - 1;
        while (pos > 0) { f.Seek(pos - 1, SeekOrigin.Begin); if (f.ReadByte() == '\n') break; pos--; }
        f.SetLength(pos);
    }

    private static string Text(IReadOnlyList<DuelSlot> d) => string.Join('|', d.Select(s => s.CardId + ":" + (s.TalentId ?? "")));

    private static (IReadOnlyList<DuelSlot>, IReadOnlyList<DuelSlot>, string) Plan(SimKnowledge kb, List<string> ids,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, IReadOnlyList<IReadOnlyList<DuelSlot>> gens, List<IReadOnlyList<DuelSlot>> good, Rng r)
    {
        IReadOnlyList<DuelSlot> Pick(IReadOnlyList<IReadOnlyList<DuelSlot>> l) => l[r.Next(0, l.Count)];
        int Changes() => r.NextDouble() < 0.7 ? 1 : 2;
        var x = r.NextDouble();
        if (x < 0.35) return (Variant(kb, ids, Pick(good), r, Changes()), Pick(meta), "variante+meta");
        if (x < 0.55) return gens.Count > 0
            ? (Variant(kb, ids, Pick(good), r, Changes()), Pick(gens), "variante+generation")
            : (Variant(kb, ids, Pick(good), r, Changes()), Variant(kb, ids, Pick(meta), r, 1), "variante+variante-meta");
        if (x < 0.70) { var b = Pick(good); return (Variant(kb, ids, b, r, 1), Variant(kb, ids, b, r, 1), "variante+variante"); }
        if (x < 0.85) return gens.Count > 0
            ? (Pick(gens), Pick(good), "generation+bon")
            : (Variant(kb, ids, Pick(good), r, 2), Pick(good), "variante2+bon");
        return (Bench.RandomDeck(kb, r), Pick(good), "hasard+bon");
    }

    /// <summary>Variante d'un deck : <paramref name="changes"/> fois, une carte remplacée (60 %, talent au hasard) ou un talent changé.</summary>
    internal static IReadOnlyList<DuelSlot> Variant(SimKnowledge kb, List<string> ids, IReadOnlyList<DuelSlot> deck, Rng r, int changes)
    {
        var d = deck.ToList();
        for (var c = 0; c < changes; c++)
        {
            var i = r.Next(0, d.Count);
            var id = d[i].CardId;
            if (r.NextDouble() < 0.6)
            {
                var free = ids.Where(x => d.All(s => s.CardId != x)).ToList();
                id = free[r.Next(0, free.Count)];
            }
            var talents = kb.Card(id).Talents;
            var k = r.Next(0, talents.Count + 1);
            d[i] = new DuelSlot(id, k == 0 ? null : talents[k - 1]);
        }
        return d;
    }
}
