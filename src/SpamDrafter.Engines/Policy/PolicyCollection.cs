using System.Collections.Concurrent;
using System.Diagnostics;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Policy;

/// <summary>Avancement d'une collecte de parties pour la politique.</summary>
public sealed record PolicyCollectionProgress(int Done, int Total, int Errors, double GamesPerSecond, TimeSpan Remaining);

/// <summary>
/// Ligue (phase 22, lot B, D-109) : d'où viennent les decks des parties et qui joue en face. Chaque camp tire son deck :
/// <see cref="MetaPart"/> méta pondérée, <see cref="CookPart"/> propositions du Cuisinier (reportée sur la méta s'il n'y en a pas),
/// le reste decks couvrants (toutes les cartes à parts égales). L'adversaire est le champion lui-même, ou, dans
/// <see cref="OldPart"/> des parties, un <b>ancien champion</b> dont les coups ne sont jamais appris (seuls ceux du champion le sont).
/// </summary>
/// <param name="Win">Matchs équilibrés (25/11/2026) : probabilité prédite que le 1ᵉʳ deck batte le 2ᵉ (oracle de deck) ; null = pas de filtre.</param>
/// <param name="Band">Écart toléré autour de 50 % pour un match équilibré (decks retirés jusqu'à 30 fois sinon).</param>
public sealed record LeagueSources(IReadOnlyList<IReadOnlyList<DuelSlot>> Proposals, IReadOnlyList<string> OldPlayers,
    double MetaPart = 0.35, double CookPart = 0.25, double OldPart = 0.20,
    Func<IReadOnlyList<DuelSlot>, IReadOnlyList<DuelSlot>, double>? Win = null, double Band = 0.15);

/// <summary>Bilan : parties jouées pendant cet appel, déjà présentes, erreurs, arrêt demandé, durée.</summary>
public sealed record PolicyCollectionResult(int Played, int AlreadyDone, int Errors, bool Cancelled, TimeSpan Elapsed);

/// <summary>
/// Collecte des parties du journal de la politique (phase 18, lot C, D-102) : le joueur choisi (la recherche) joue contre
/// lui-même ; chaque décision est notée (<see cref="PolicyJournal"/>). Decks des deux camps tirés indépendamment :
/// 40 % deck de la méta synthétique, 30 % variante d'un deck de la méta (1 ou 2 changements), 30 % deck au hasard.
/// Chaque partie a sa propre graine (résultat indépendant de l'ordre) ; une collecte arrêtée reprend là où elle s'était
/// arrêtée (une ligne coupée par un arrêt brutal est rejouée).
/// Avec <c>covering</c> (phase 19, lot C) : decks du banc « tout contre tout » (<see cref="Ranking.PlayerRanking.Matchups"/>),
/// le 1ᵉʳ couvrant toutes les cartes à parts égales, l'adversaire tiré à part ; le camp de chacun est tiré au hasard.
/// </summary>
public static class PolicyCollection
{
    public static PolicyCollectionResult Collect(SimKnowledge kb, string path, int total, ulong seed,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, string player = "recherche", int threads = 0,
        Action<PolicyCollectionProgress>? report = null, CancellationToken cancel = default, bool covering = false,
        LeagueSources? league = null)
    {
        var matchups = covering || league is not null ? Ranking.PlayerRanking.Matchups(kb, meta, total, seed) : null;
        var factory = Planning.EnginePlayers.Factory(player) ?? throw new ArgumentException($"Joueur inconnu : {player}.");
        var olds = (league?.OldPlayers ?? []).Select(p => (Name: p, Make: Planning.EnginePlayers.Factory(p) ?? throw new ArgumentException($"Joueur inconnu : {p}."))).ToList();
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        var done = new HashSet<int>();
        if (File.Exists(path))
        {
            // D'abord retirer une dernière ligne coupée (elle pourrait se lire avec des choix tronqués), puis relire.
            RemoveBrokenTail(path);
            foreach (var line in File.ReadLines(path))
                if (PolicyJournal.TryParse(line) is { } g) done.Add(g.Index);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, PolicyJournal.Header + "\n");
        }

        var pending = Enumerable.Range(0, total).Where(n => !done.Contains(n)).ToList();
        var buffer = new ConcurrentQueue<string>();
        var played = 0;
        var errors = 0;
        var watch = Stopwatch.StartNew();
        using var writer = new StreamWriter(path, append: true);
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
                IReadOnlyList<DuelSlot> d0, d1;
                string o0, o1;
                IDuelPlayer? p0 = null, p1 = null;
                if (league is not null)
                {
                    var (x, y) = matchups![n];
                    (IReadOnlyList<DuelSlot>, string) Pick(IReadOnlyList<DuelSlot> covering)
                    {
                        var r = rng.NextDouble();
                        var metaCut = league.MetaPart + (league.Proposals.Count == 0 ? league.CookPart : 0);
                        if (meta.Count > 0 && r < metaCut) return (meta[rng.Next(0, meta.Count)], "meta");
                        if (league.Proposals.Count > 0 && r < league.MetaPart + league.CookPart)
                            return (league.Proposals[rng.Next(0, league.Proposals.Count)], "cuisinier");
                        return (covering, "couvrant");
                    }
                    (d0, o0) = Pick(x);
                    (d1, o1) = Pick(y);
                    // Matchs équilibrés : on retire le 2ᵉ deck tant que l'oracle prédit un match joué d'avance.
                    for (var t = 0; league.Win is not null && t < 30 && Math.Abs(league.Win(d0, d1) - 0.5) > league.Band; t++)
                        (d1, o1) = Pick(t % 2 == 0 ? y : x);
                    var championSide = rng.Next(0, 2);
                    var champion = factory(rng.NextULong());
                    var oldSeed = rng.NextULong();
                    IDuelPlayer opponent;
                    if (olds.Count > 0 && rng.NextDouble() < league.OldPart)
                    {
                        var old = olds[rng.Next(0, olds.Count)];
                        opponent = new Quiet(old.Make(oldSeed));               // ses coups ne seront pas appris
                        (championSide == 0 ? ref o1 : ref o0) += "@" + ShortName(old.Name);
                    }
                    else opponent = factory(oldSeed);
                    (p0, p1) = championSide == 0 ? (champion, opponent) : (opponent, champion);
                }
                else if (matchups is not null)
                {
                    var (x, y) = matchups[n];
                    (d0, d1, o0, o1) = rng.NextDouble() < 0.5 ? (x, y, "banc", "adverse") : (y, x, "adverse", "banc");
                }
                else
                {
                    (d0, o0) = Draw(kb, ids, meta, rng);
                    (d1, o1) = Draw(kb, ids, meta, rng);
                }
                var duelSeed = rng.NextULong();
                p0 ??= factory(rng.NextULong());
                p1 ??= factory(rng.NextULong());
                try
                {
                    var game = PolicyJournal.Play(kb, n, duelSeed, d0, d1, p0, p1, o0 + "+" + o1);
                    buffer.Enqueue(PolicyJournal.ToLine(game) + "\n");
                }
                catch (Exception) when (!cancel.IsCancellationRequested) { Interlocked.Increment(ref errors); }
                var k = Interlocked.Increment(ref played);
                if (k % 50 == 0)
                {
                    Flush();
                    var rate = k / Math.Max(0.001, watch.Elapsed.TotalSeconds);
                    report?.Invoke(new PolicyCollectionProgress(done.Count + k, total, Volatile.Read(ref errors), rate,
                        TimeSpan.FromSeconds((pending.Count - k) / Math.Max(0.001, rate))));
                }
            });
        }
        catch (OperationCanceledException) { cancelled = true; }
        Flush();
        return new PolicyCollectionResult(played, done.Count, errors, cancelled, watch.Elapsed);
    }

    /// <summary>Nom court d'un ancien champion pour l'origine d'une partie (« champion-001 »).</summary>
    private static string ShortName(string player)
    {
        var file = player.StartsWith("guide:", StringComparison.OrdinalIgnoreCase) ? player[6..].Split(';')[0] : player.StartsWith("guide-plan:", StringComparison.OrdinalIgnoreCase) ? player[11..].Split(';')[0] : player;
        return Path.GetFileNameWithoutExtension(file);
    }

    /// <summary>
    /// Adversaire « muet » : il joue comme le joueur enveloppé, mais ne dit rien de ce qu'il a étudié ; ses décisions ne servent
    /// donc pas d'exemples (l'apprentissage ignore une décision sans au moins deux choix étudiés).
    /// </summary>
    private sealed class Quiet(IDuelPlayer inner) : IDuelPlayer, IStudyReporter
    {
        public DuelAction? Choose(Duel duel, IReadOnlyList<DuelAction> options) => inner.Choose(duel, options);
        public CardState ChooseTarget(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<CardState> targets) =>
            inner.ChooseTarget(duel, caster, ability, targets);
        public int ChooseOption(Duel duel, CardState caster, AbilityDef ability, IReadOnlyList<AbilityDef> options) =>
            inner.ChooseOption(duel, caster, ability, options);
        public int ChooseAmong(Duel duel, CardState card, string kind, IReadOnlyList<string> options) =>
            ((IDuelDecider)inner).ChooseAmong(duel, card, kind, options);
        public IReadOnlyList<StudiedChoice>? LastStudied => [];
    }

    private static (IReadOnlyList<DuelSlot>, string) Draw(SimKnowledge kb, List<string> ids, IReadOnlyList<IReadOnlyList<DuelSlot>> meta, Rng rng)
    {
        var x = rng.NextDouble();
        if (meta.Count > 0 && x < 0.4) return (meta[rng.Next(0, meta.Count)], "meta");
        if (meta.Count > 0 && x < 0.7) return (OracleDuels.Variant(kb, ids, meta[rng.Next(0, meta.Count)], rng, rng.NextDouble() < 0.7 ? 1 : 2), "variante");
        return (Bench.RandomDeck(kb, rng), "hasard");
    }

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
}
