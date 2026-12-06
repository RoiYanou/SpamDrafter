using SpamDrafter.Engines.Profiles;
using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Data;

namespace SpamDrafter.Engines.Cooking;

/// <summary>Réglages de la recherche systématique (réglages de l'outil, pas du jeu).</summary>
public sealed record WideCookSettings
{
    /// <summary>Joueur des duels de la course (l'intuition du Grand Joueur dans l'application).</summary>
    public string Player { get; init; } = "heuristique";
    /// <summary>Combinaisons de cartes gardées après l'estimation de toutes les combinaisons (talents ensuite).</summary>
    public int KeepCombos { get; init; } = 20000;
    /// <summary>Candidats (combinaisons de cartes différentes) qui entrent dans la course de duels.</summary>
    public int Candidates { get; init; } = 24;
    /// <summary>Course éliminatoire : à chaque manche, paires de duels par adversaire et par ordre, et candidats gardés ensuite.</summary>
    public IReadOnlyList<(int Pairs, int Keep)> Rounds { get; init; } = [(1, 10), (2, 5), (4, 3)];
    public int Proposals { get; init; } = 3;
    /// <summary>
    /// Choix de l'utilisateur (04/12/2026) : le deck doit <b>toujours</b> être bien relié à la carte imposée, même s'il est nettement
    /// plus faible. « Bien relié » = liens au moins égaux à cette part des meilleurs liens trouvés pour cette carte.
    /// </summary>
    public double LinkShare { get; init; } = 0.6;
    /// <summary>Si les meilleurs liens possibles sont sous ce seuil (carte qui ne donne ni ne reçoit rien), pas de filtre.</summary>
    public double MinLinks { get; init; } = 0.1;
    /// <summary>
    /// Choix de l'utilisateur (04/12/2026) : <b>toutes</b> les cartes du deck doivent être reliées entre elles, pas seulement la
    /// carte imposée. Le lien le plus faible du deck (carte qui reçoit et donne le moins) doit atteindre cette part du meilleur
    /// « lien le plus faible » trouvé.
    /// </summary>
    public double AllLinkShare { get; init; } = 0.6;
    /// <summary>Sans oracle : combinaisons les mieux reliées à la carte imposée dont on calcule le lien le plus faible.</summary>
    public int KeepLinked { get; init; } = 3000;
    /// <summary>Cuisinier Type 1 (sans oracle) : combinaisons les mieux reliées dont on calcule la tenue (sans seuil).</summary>
    public int KeepByLinks { get; init; } = 100000;
    /// <summary>Sans oracle : decks dont on cherche les talents (par les liens) avant de choisir les candidats de la course.</summary>
    public int TalentDecks { get; init; } = 150;
    /// <summary>Cuisinier Type 1 : course de duels contre la méta pour départager (retirée le 05/12/2026, demande de l'utilisateur).</summary>
    public bool UseRace { get; init; }
    /// <summary>Cuisinier Type 1 : poids de la signature de la carte imposée dans le premier tri (avec les liens).</summary>
    public double SignatureScreen { get; init; } = 1.0;
    public IReadOnlyDictionary<string, NeedCorrection>? NeedCorrections { get; init; }
    public ulong Seed { get; init; } = 1;
    public IReadOnlyDictionary<string, int>? Owned { get; init; }
    /// <summary>
    /// Orientation élémentaire (06/12/2026, demande de l'utilisateur) : éléments que les cartes qui complètent le deck doivent
    /// exploiter (utilisés ou générés par la carte, d'après sa fiche) ; chacune en exploite au moins un, et ensemble elles les
    /// exploitent tous (sinon le plus possible). Les cartes imposées ne comptent pas. Null ou vide : cuisine par défaut.
    /// </summary>
    public IReadOnlyCollection<string>? Elements { get; init; }
}

/// <summary>
/// Refonte du Cuisinier (D-120) : recherche <b>systématique</b> au lieu d'une recherche au hasard (qui ne retrouvait pas
/// toujours ses meilleurs decks). 1) L'oracle estime <b>toutes</b> les combinaisons de cartes libres contre la méta ;
/// 2) les meilleurs talents sont cherchés pour les meilleures combinaisons ; 3) une course de duels contre la méta (4 ordres
/// tournants, le joueur de l'application) départage les meilleurs candidats ; 4) les 3 premiers, assez différents, sont proposés.
/// Le même résultat sort à chaque fois (seuls les duels de la course dépendent du hasard, et ils sont nombreux).
/// </summary>
public static class WideCook
{
    /// <param name="oracle">Null (essai du 04/12/2026, demande de l'utilisateur) : aucun oracle ; les decks sont triés par les
    /// liens entre leurs cartes (données), puis la course de duels décide.</param>
    public static CookResult Cook(SimKnowledge kb, IReadOnlyList<FixedCard> selection, DeckOracle? oracle,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, WideCookSettings s, CancellationToken cancel = default, IProgress<CookProgress>? progress = null)
    {
        var size = kb.Settings.CardsPerDeck;
        GrandCuisinier.Validate(kb, selection, size, s.Owned);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var fixedIds = selection.Select(f => f.CardId).ToHashSet();
        var wanted = s.Elements is { Count: > 0 } we ? we.ToHashSet() : null;
        // Orientation élémentaire : le Cuisinier Type 1 trie d'abord comme par défaut, puis garde les combinaisons orientées
        // (CookByLinks) ; le Type 2 ne garde que les cartes permises par l'orientation.
        var pool = kb.Cards.Select(c => c.Id).Where(id => !fixedIds.Contains(id) && (s.Owned is null || s.Owned.ContainsKey(id))
                && (wanted is null || oracle is null || Oriented(kb, id, wanted, s.NeedCorrections)))
            .Order(StringComparer.Ordinal).ToArray();
        var free = size - selection.Count;
        if (pool.Length < free) throw new ArgumentException(wanted is null ? $"Il faut au moins {size} cartes possédées pour cuisiner un deck."
            : $"Pas assez de cartes permises qui exploitent les éléments choisis (il en faut {free}).");
        if (oracle is null) return CookByLinks(kb, selection, pool, free, fixedIds, meta, s, watch, cancel, progress);
        var fast = oracle.Prepare(meta);
        var ds = fast.DeckSize;

        // 1. Toutes les combinaisons de cartes libres (sans talent), estimées par l'oracle.
        var imposed = selection.Select(f => new DuelSlot(f.CardId, f.TalentId)).ToList();
        var baseFirst = fast.Sum(imposed, 0);
        var baseSecond = fast.Sum(imposed, ds);
        var cardFirst = pool.Select(id => fast.Sum([new DuelSlot(id, null)], 0)).ToArray();
        var cardSecond = pool.Select(id => fast.Sum([new DuelSlot(id, null)], ds)).ToArray();
        var combos = TopCombos(fast, pool.Length, free, baseFirst, baseSecond, cardFirst, cardSecond, s.KeepCombos, cancel);
        var screened = combos.Count;
        progress?.Report(new CookProgress(CookStage.Screening, 0.15));

        // 2. Talents : pour chaque combinaison gardée, chaque carte (sauf talent imposé) prend tour à tour le talent qui monte le
        //    plus l'estimation (deux passages).
        var withTalents = new (IReadOnlyList<DuelSlot> Deck, double Score)[combos.Count];
        Parallel.For(0, combos.Count, new ParallelOptions { CancellationToken = cancel }, c =>
        {
            var deck = GrandCuisinier.WithFirstTalents(kb, imposed.Concat(combos[c].Cards.Select(k => new DuelSlot(pool[k], null))).ToList(), s.Owned);
            var best = fast.Score(deck);
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < deck.Count; i++)
                {
                    if (i < selection.Count && selection[i].TalentId is not null) continue;
                    foreach (var t in GrandCuisinier.TalentOptions(kb, deck[i].CardId, s.Owned))
                    {
                        if (t == deck[i].TalentId) continue;
                        var trial = deck.Select((x, k) => k == i ? x with { TalentId = t } : x).ToList();
                        var v = fast.Score(trial);
                        if (v > best + 1e-9) { best = v; deck = trial; }
                    }
                }
            withTalents[c] = (deck, best);
        });
        var ranked = withTalents.OrderByDescending(x => x.Score).ThenBy(x => GrandCuisinier.Key(x.Deck), StringComparer.Ordinal).ToList();
        var screenTime = watch.Elapsed;
        progress?.Report(new CookProgress(CookStage.Screening, 0.3));

        // 3. Liens de la carte imposée avec le reste du deck (ce qu'elle donne et reçoit, d'après les données). Seuls les decks
        //    bien reliés restent candidats (choix de l'utilisateur, 04/12/2026), puis les plus forts d'entre eux selon l'oracle.
        //    Puis toutes les cartes reliées entre elles : le lien le plus faible du deck (une carte à la fois) doit être assez fort.
        //    Le lien le plus faible n'est calculé que pour les decks déjà bien reliés à la carte imposée (vitesse).
        var links = new double[ranked.Count];
        var weakest = new double[ranked.Count];
        Parallel.For(0, ranked.Count, new ParallelOptions { CancellationToken = cancel }, k => links[k] = CookNeeds.Links(kb, ranked[k].Deck, fixedIds, s.NeedCorrections));
        var maxLinks = links.DefaultIfEmpty(0).Max();
        var floor = maxLinks >= s.MinLinks ? s.LinkShare * maxLinks : double.NegativeInfinity;
        var imposedOk = Enumerable.Range(0, ranked.Count).Where(k => links[k] >= floor).ToList();
        Parallel.ForEach(imposedOk, new ParallelOptions { CancellationToken = cancel },
            k => weakest[k] = CookNeeds.LinksEach(kb, ranked[k].Deck, fixedIds, s.NeedCorrections).Min());
        var maxWeakest = imposedOk.Select(k => weakest[k]).DefaultIfEmpty(0).Max();
        var floorAll = maxWeakest >= s.MinLinks ? s.AllLinkShare * maxWeakest : double.NegativeInfinity;
        var linked = imposedOk.Where(k => weakest[k] >= floorAll).Select(k => ranked[k].Deck).ToList();
        // Toujours assez de decks pour les propositions (D-120) : s'il en manque, les suivants les mieux reliés.
        if (linked.Count < s.Proposals)
            linked.AddRange(imposedOk.Where(k => weakest[k] < floorAll).OrderByDescending(k => weakest[k]).ThenBy(k => k)
                .Take(s.Proposals - linked.Count).Select(k => ranked[k].Deck));
        var candidates = GrandCuisinier.PickDiverse(linked, selection, s.Candidates, GrandCuisinier.MinDifference(free, strict: false), fill: true);
        var oracleScore = ranked.ToDictionary(x => GrandCuisinier.Key(x.Deck), x => x.Score);
        return Race(kb, selection, candidates, oracleScore, meta, s, free, screened, screenTime, watch, cancel, progress);
    }

    /// <summary>
    /// Essai du 04/12/2026 (demande de l'utilisateur) : Cuisinier sans oracle. 1) Toutes les combinaisons de cartes libres (sans
    /// talent) sont notées par leurs liens avec la carte imposée ; 2) parmi les mieux reliées, le lien le plus faible du deck
    /// (toutes les cartes reliées) ; 3) talents choisis pour les meilleurs decks, toujours par les liens ; 4) la même course de
    /// duels de l'intuition contre la méta départage. Les liens disent si le deck est cohérent, la course dit s'il est fort.
    /// </summary>
    /// <summary>Éléments exploités par la carte (sans talent) : utilisés (dégâts selon les niveaux, coûts, niveaux lus) ou générés
    /// (capacités, Cœurs, Sac de frappe) ; sans l'élément « au hasard ».</summary>
    public static IReadOnlySet<string> Exploited(SimKnowledge kb, string cardId) => CardSheet.Of(kb, cardId, null).AbilityElements;

    /// <summary>
    /// Carte permise par l'orientation élémentaire : elle exploite un élément choisi, ou elle apporte à ses alliées des bonus sans
    /// rapport avec les éléments (critique, précision, accélération, Immunité, protection, dégâts de base, PV max, Spamtons ;
    /// remarque de l'utilisateur du 06/12/2026 : Keria).
    /// </summary>
    public static bool Oriented(SimKnowledge kb, string cardId, IReadOnlySet<string> wanted, IReadOnlyDictionary<string, NeedCorrection>? corrections) =>
        Exploited(kb, cardId).Overlaps(wanted)
        || CardGifts.Of(kb, cardId, null, corrections).Gifts.Any(g => g is not (Gift.Elements or Gift.Resistance));

    /// <summary>🟡 Orientation élémentaire : combinaisons orientées gardées au moins, si peu passent le seuil du tri par défaut.</summary>
    public const int MinOriented = 3000;

    private static CookResult CookByLinks(SimKnowledge kb, IReadOnlyList<FixedCard> selection, string[] pool, int free, HashSet<string> fixedIds,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, WideCookSettings s, System.Diagnostics.Stopwatch watch, CancellationToken cancel, IProgress<CookProgress>? progress)
    {
        var imposed = selection.Select(f => new DuelSlot(f.CardId, f.TalentId)).ToList();
        var po = new ParallelOptions { CancellationToken = cancel };

        // 1. Toutes les combinaisons, notées par leurs liens avec la carte imposée.
        // Orientation élémentaire (06/12/2026) : chaque carte ajoutée est permise (Oriented) et, ensemble, elles exploitent tous
        // les éléments choisis (sinon le plus possible). Toutes les combinaisons sont notées comme par défaut : l'orientation ne
        // change que les éléments, pas les autres liens ni les priorités.
        var wanted = s.Elements is { Count: > 0 } we ? we.Order(StringComparer.Ordinal).ToList() : [];
        var wantedSet = wanted.ToHashSet();
        var masks = pool.Select(id => wanted.Select((e, b) => Exploited(kb, id).Contains(e) ? 1 << b : 0).Sum()).ToArray();
        var allowed = pool.Select(id => wanted.Count == 0 || Oriented(kb, id, wantedSet, s.NeedCorrections)).ToArray();
        int Covered(int m) => System.Numerics.BitOperations.PopCount((uint)m);
        var combos = new List<int[]>();
        var cover = new List<int>();   // éléments choisis couverts ; −1 : une carte non permise
        void Walk(int from, List<int> cur, int mask, bool ok)
        {
            if (cur.Count == free) { combos.Add([.. cur]); cover.Add(ok ? Covered(mask) : -1); return; }
            for (var i = from; i < pool.Length; i++) { cur.Add(i); Walk(i + 1, cur, mask | masks[i], ok && allowed[i]); cur.RemoveAt(cur.Count - 1); }
        }
        Walk(0, [], 0, true);
        IReadOnlyList<DuelSlot> DeckOf(int[] c) => imposed.Concat(c.Select(k => new DuelSlot(pool[k], null))).ToList();
        var links = new double[combos.Count];
        // Signature de la carte imposée (05/12/2026) : comptée dès ce tri, sinon les decks qui exploitent ses dons particuliers
        // (plusieurs éléments, critique donné…) n'arrivent jamais jusqu'à la note du deck.
        Parallel.For(0, combos.Count, po, k =>
        {
            var d = DeckOf(combos[k]);
            links[k] = CookNeeds.Links(kb, d, fixedIds, s.NeedCorrections) + s.SignatureScreen * CardGifts.ImposedSignature(kb, d, fixedIds, s.NeedCorrections);
        });
        var screened = combos.Count;
        progress?.Report(new CookProgress(CookStage.Screening, 0.1));
        // Sans seuil, 30 000 combinaisons gardées (05/12/2026) : les liens d'avant ne suivent pas les avis de l'utilisateur (0,45) ;
        // le seuil (60 % du meilleur lien) et 3 000 combinaisons écartaient des decks mieux notés par la tenue (Koala Fleuri,
        // Ephial). La tenue de 30 000 decks prend environ 1,5 s.
        var byLinks = Enumerable.Range(0, combos.Count).OrderByDescending(k => links[k]).ThenBy(k => k).ToList();
        var top = byLinks.Take(s.KeepByLinks).ToList();
        if (wanted.Count > 0)
        {
            // Même seuil que la cuisine par défaut ; au moins MinOriented combinaisons orientées si peu le passent.
            var bestCover = cover.Max();
            var oriented = byLinks.Where(k => cover[k] == bestCover && bestCover >= 0).ToList();
            var threshold = top.Count == 0 ? double.MinValue : links[top[^1]];
            top = oriented.TakeWhile(k => links[k] >= threshold).ToList();
            if (top.Count < MinOriented) top = oriented.Take(MinOriented).ToList();
            if (top.Count == 0) throw new ArgumentException("Aucun deck ne respecte l'orientation élémentaire avec les cartes permises.");
        }

        // 2. Tenue du deck (05/12/2026, d'après les 151 decks jugés par l'utilisateur : éléments, production, cohérence) avec des
        //    talents de départ ; remplace le lien le plus faible, qui classait à l'envers des avis (0,39).
        var bond = new double[top.Count];
        Parallel.For(0, top.Count, po, j => bond[j] = DeckBond.Bond(kb, GrandCuisinier.WithFirstTalents(kb, DeckOf(combos[top[j]]), s.Owned), fixedIds, s.NeedCorrections));
        var order = Enumerable.Range(0, top.Count).OrderByDescending(j => bond[j]).ThenBy(j => j)
            .Take(s.TalentDecks).Select(j => DeckOf(combos[top[j]])).ToList();
        progress?.Report(new CookProgress(CookStage.Screening, 0.2));

        // 3. Talents, par la tenue (et un peu les liens de la carte imposée), deux passages ; toute carte porte un talent si elle en a.
        double Value(IReadOnlyList<DuelSlot> d) => DeckBond.Bond(kb, d, fixedIds, s.NeedCorrections) + 0.02 * CookNeeds.Links(kb, d, fixedIds, s.NeedCorrections);
        var withTalents = new (IReadOnlyList<DuelSlot> Deck, double Score)[order.Count];
        Parallel.For(0, order.Count, po, c =>
        {
            var deck = GrandCuisinier.WithFirstTalents(kb, order[c], s.Owned);
            var best = Value(deck);
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < deck.Count; i++)
                {
                    if (i < selection.Count && selection[i].TalentId is not null) continue;
                    foreach (var t in GrandCuisinier.TalentOptions(kb, deck[i].CardId, s.Owned))
                    {
                        if (t == deck[i].TalentId) continue;
                        var trial = deck.Select((x, k) => k == i ? x with { TalentId = t } : x).ToList();
                        var v = Value(trial);
                        if (v > best + 1e-9) { best = v; deck = trial; }
                    }
                }
            withTalents[c] = (deck, best);
        });
        var ranked = withTalents.OrderByDescending(x => x.Score).ThenBy(x => GrandCuisinier.Key(x.Deck), StringComparer.Ordinal).ToList();
        // Diagnostic (SPAMDRAFTER_SUIVRE = identifiants des cartes ajoutées, séparés par des virgules) : où ce deck se perd-il ?
        if (Environment.GetEnvironmentVariable("SPAMDRAFTER_SUIVRE") is { Length: > 0 } follow)
        {
            var ids = follow.Split(',').ToHashSet();
            var k = combos.FindIndex(c => c.Select(i => pool[i]).ToHashSet().SetEquals(ids));
            var rankLinks = k < 0 ? -1 : Enumerable.Range(0, combos.Count).Count(j => links[j] > links[k]);
            var inTop = top.IndexOf(k);
            var rankBond = inTop < 0 ? -1 : Enumerable.Range(0, top.Count).Count(j => bond[j] > bond[inTop]);
            var rankFinal = ranked.FindIndex(x => x.Deck.Skip(selection.Count).Select(d => d.CardId).ToHashSet().SetEquals(ids));
            Console.Error.WriteLine($"suivi : combinaison {(k < 0 ? "absente" : "présente")}, 1er tri rang {rankLinks}/{combos.Count} (gardés {top.Count}), " +
                $"tenue rang {rankBond}/{top.Count} (gardés {s.TalentDecks}), final rang {rankFinal} note {(rankFinal < 0 ? 0 : ranked[rankFinal].Score):0.000} ; 1er {ranked[0].Score:0.000}");
        }
        var screenTime = watch.Elapsed;
        progress?.Report(new CookProgress(CookStage.Screening, 0.3));
        // Places : une carte qui aide ses voisines passe au milieu (K5).
        var candidates = GrandCuisinier.PickDiverse(ranked.Select(x => x.Deck).ToList(), selection, s.Candidates,
            GrandCuisinier.MinDifference(free, strict: false), fill: true).Select(d => DeckBond.Arrange(kb, d)).ToList();
        var scores = new Dictionary<string, double>();
        foreach (var x in ranked) { scores.TryAdd(GrandCuisinier.Key(x.Deck), x.Score); scores.TryAdd(GrandCuisinier.Key(DeckBond.Arrange(kb, x.Deck)), x.Score); }
        if (s.UseRace) return Race(kb, selection, candidates, scores, meta, s, free, screened, screenTime, watch, cancel, progress);
        // 4. Sans course de duels (demande de l'utilisateur du 05/12/2026) : les propositions suivent la note du deck (la meilleure
        //    d'abord), assez différentes ; aucun duel contre la méta.
        var chosen = GrandCuisinier.PickProposals(candidates, selection, s.Proposals, free);
        var proposals = chosen.Select(d => new CookProposal(d, scores[GrandCuisinier.Key(d)], new DeckEvaluation(d, [], TimeSpan.Zero))).ToList();
        progress?.Report(new CookProgress(CookStage.Done, 1));
        return new CookResult(proposals, screened, 0, watch.Elapsed, meta.Count, true, screenTime, TimeSpan.Zero);
    }

    /// <summary>Course éliminatoire de duels contre la méta (4 ordres tournants), puis les propositions.</summary>
    private static CookResult Race(SimKnowledge kb, IReadOnlyList<FixedCard> selection, IReadOnlyList<IReadOnlyList<DuelSlot>> candidates,
        Dictionary<string, double> oracleScore, IReadOnlyList<IReadOnlyList<DuelSlot>> meta, WideCookSettings s, int free, int screened,
        TimeSpan screenTime, System.Diagnostics.Stopwatch watch, CancellationToken cancel, IProgress<CookProgress>? progress)
    {
        var size = kb.Settings.CardsPerDeck;
        var field = ReferenceField.Of(meta);
        var games = candidates.ToDictionary(GrandCuisinier.Key, _ => new List<GameRecord>());
        var alive = candidates.ToList();
        var eliminated = new List<IReadOnlyList<DuelSlot>>();
        var duels = 0;
        for (var r = 0; r < s.Rounds.Count; r++)
        {
            cancel.ThrowIfCancellationRequested();
            var (pairs, keep) = s.Rounds[r];
            var rotations = alive.SelectMany(d => Enumerable.Range(0, size).Select(k => (Deck: d, Rot: (IReadOnlyList<DuelSlot>)d.Skip(k).Concat(d.Take(k)).ToList()))).ToList();
            var es = new EvaluationSettings { Player = s.Player, PairsPerOpponent = pairs, Seed = s.Seed * 1_000_003UL + (ulong)r * 7919UL };
            var evals = DeckEvaluator.EvaluateMany(kb, rotations.Select(x => x.Rot).ToList(), field, es, cancel);
            for (var k = 0; k < rotations.Count; k++) games[GrandCuisinier.Key(rotations[k].Deck)].AddRange(evals[k].Games);
            duels += rotations.Count * field.Decks.Count * pairs * 2;
            var order = alive.OrderByDescending(d => Value(games[GrandCuisinier.Key(d)])).ThenBy(GrandCuisinier.Key, StringComparer.Ordinal).ToList();
            if (r < s.Rounds.Count - 1)
            {
                var kept = order.Take(keep).ToList();
                eliminated.InsertRange(0, order.Where(d => !kept.Contains(d)));
                alive = kept;
            }
            else alive = order;
            progress?.Report(new CookProgress(CookStage.Confirming, Math.Min(0.99, 0.3 + 0.7 * (r + 1) / s.Rounds.Count)));
        }

        // 4. Propositions (toutes bien reliées) : d'abord les survivants de la dernière manche, puis les derniers éliminés ; assez différents.
        var orderAll = alive.Concat(eliminated).ToList();
        var chosen = GrandCuisinier.PickProposals(orderAll, selection, s.Proposals, free);
        var proposals = chosen.Select(d => new CookProposal(d, oracleScore[GrandCuisinier.Key(d)],
            new DeckEvaluation(d, games[GrandCuisinier.Key(d)], TimeSpan.Zero))).ToList();
        progress?.Report(new CookProgress(CookStage.Done, 1));
        return new CookResult(proposals, screened, duels, watch.Elapsed, meta.Count, true, screenTime, watch.Elapsed - screenTime);
    }

    private static double Value(List<GameRecord> g)
    {
        var counted = g.Where(x => x.Error is null).ToList();
        return counted.Count == 0 ? 0 : counted.Sum(x => x.Outcome > 0 ? 1.0 : x.Outcome == 0 ? 0.5 : 0) / counted.Count;
    }

    /// <summary>Les <paramref name="keep"/> meilleures combinaisons de <paramref name="free"/> cartes parmi le groupe (estimation de l'oracle).</summary>
    private static List<(int[] Cards, double Score)> TopCombos(DeckOracle.FastScorer fast, int n, int free, float[] baseFirst, float[] baseSecond,
        float[][] cardFirst, float[][] cardSecond, int keep, CancellationToken cancel)
    {
        if (free == 0) return [([], 0)];
        var h = fast.Hidden;
        var all = new System.Collections.Concurrent.ConcurrentBag<List<(int[], double)>>();
        Parallel.For(0, n, new ParallelOptions { CancellationToken = cancel },
            () => (Heap: new PriorityQueue<(int[], double), double>(), A: fast.Scratch(), B: fast.Scratch(), F: new float[h], S: new float[h], F2: new float[h], S2: new float[h]),
            (i, _, st) =>
            {
                void Offer(int[] cards, float[] f, float[] sc)
                {
                    var v = fast.Score(f, sc, st.A, st.B);
                    if (st.Heap.Count < keep) st.Heap.Enqueue((cards, v), v);
                    else if (v > st.Heap.Peek().Item2) { st.Heap.Dequeue(); st.Heap.Enqueue((cards, v), v); }
                }
                for (var k = 0; k < h; k++) { st.F[k] = baseFirst[k] + cardFirst[i][k]; st.S[k] = baseSecond[k] + cardSecond[i][k]; }
                if (free == 1) { Offer([i], (float[])st.F.Clone(), (float[])st.S.Clone()); return st; }
                for (var j = i + 1; j < n; j++)
                {
                    for (var k = 0; k < h; k++) { st.F2[k] = st.F[k] + cardFirst[j][k]; st.S2[k] = st.S[k] + cardSecond[j][k]; }
                    if (free == 2) { Offer([i, j], st.F2, st.S2); continue; }
                    var f3 = new float[h]; var s3 = new float[h];
                    for (var m = j + 1; m < n; m++)
                    {
                        for (var k = 0; k < h; k++) { f3[k] = st.F2[k] + cardFirst[m][k]; s3[k] = st.S2[k] + cardSecond[m][k]; }
                        Offer([i, j, m], f3, s3);
                    }
                }
                return st;
            },
            st => all.Add(st.Heap.UnorderedItems.Select(x => x.Element).ToList()));
        return all.SelectMany(x => x).OrderByDescending(x => x.Item2).ThenBy(x => string.Join(",", x.Item1)).Take(keep).ToList();
    }
}
