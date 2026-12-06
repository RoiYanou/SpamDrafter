using System.Collections.Concurrent;
using System.Text.Json;
using SpamDrafter.Engines.Cooking;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Meta;

/// <summary>Réglages du calcul de la méta par équilibre (réglages de l'outil, pas du jeu).</summary>
public sealed record EquilibriumSettings
{
    /// <summary>Joueur des duels du tableau des face-à-face (les deux camps) : l'intuition du Grand Joueur en pratique.</summary>
    public string Player { get; init; } = "heuristique";
    /// <summary>Paires de duels (places échangées) par face-à-face du tableau.</summary>
    public int Pairs { get; init; } = 2;
    /// <summary>Paires de duels par adversaire pour juger une meilleure réponse contre la méta pondérée.</summary>
    public int CandidatePairs { get; init; } = 4;
    /// <summary>
    /// Phase 22, lot A : les meilleures réponses qui dépassent 50 % au premier tri sont <b>rejouées</b> avec ce nombre de
    /// paires par adversaire (≈ 10 fois plus), avec d'autres graines, avant d'être admises. Garder la meilleure de ≈ 145
    /// mesures bruitées surestime toujours la gagnante (« malédiction du gagnant ») : seule la mesure rejouée compte.
    /// </summary>
    public int VerifyPairs { get; init; } = 40;
    /// <summary>Au plus ce nombre de meilleures réponses rejouées par tour (les meilleures du premier tri).</summary>
    public int VerifyMax { get; init; } = 40;
    /// <summary>Une meilleure réponse entre dans le groupe si elle fait plus que 50 % + cette marge contre la méta pondérée.</summary>
    public double Margin { get; init; } = 0.02;
    /// <summary>Au plus ce nombre de meilleures réponses entrent dans le groupe à chaque tour (les plus fortes) : le tableau
    /// des face-à-face grandit comme le carré du groupe.</summary>
    public int MaxAdded { get; init; } = 40;
    /// <summary>Nombre maximal de tours « parts de jeu → meilleures réponses ».</summary>
    public int MaxIterations { get; init; } = 8;
    /// <summary>Cartes imposées essayées à chaque tour (une meilleure réponse par carte) ; null = toutes les cartes.</summary>
    public int? CardsPerIteration { get; init; }
    /// <summary>Réglages du Cuisinier pour les meilleures réponses (une seule proposition gardée).</summary>
    public CookSettings Cook { get; init; } = CookSettings.Fast with { Proposals = 1 };
    /// <summary>Nombre de copies de la méta pondérée donnée au Cuisinier (un deck à 10 % y figure ≈ 3 fois sur 30).</summary>
    public int WeightedSlots { get; init; } = 30;
    /// <summary>Pas du calcul des parts (« fictitious play ») : plus il y en a, plus les parts sont précises.</summary>
    public int ShareSteps { get; init; } = 200_000;
    /// <summary>Part minimale d'un deck de la méta livrée, et nombre maximal de decks.</summary>
    public double MinShare { get; init; } = 0.01;
    public int MaxDecks { get; init; } = 30;
    /// <summary>
    /// Demande de l'utilisateur (24/11/2026) : une seule version par combinaison de 4 cartes dans la méta livrée — celle dont
    /// les talents et l'ordre font le meilleur score contre la méta ; les parts sont ensuite recalculées entre ces seules versions.
    /// </summary>
    /// <remarks>Faux par défaut depuis le 24/11/2026 : les versions d'une même combinaison se contrent entre elles, une seule
    /// version rend la méta battable (≈ 60 %) ; l'utilisateur a choisi de garder les versions et de les regrouper à l'affichage.</remarks>
    public bool OneVariantPerCards { get; init; }
    /// <summary>
    /// Tableau affiné (24/11/2026) : à la fin du calcul, les face-à-face entre les decks qui comptent (decks joués, toutes leurs
    /// versions, meilleurs candidats) sont rejoués avec ce nombre de paires (≈ 10 fois plus que le tableau de base), puis les
    /// versions et les parts sont recalculées ; on recommence jusqu'à ce que plus rien ne manque. 0 = pas d'affinage.
    /// </summary>
    public int RefinePairs { get; init; } = 20;
    /// <summary>Nombre maximal de passages d'affinage.</summary>
    public int RefineRounds { get; init; } = 5;
    /// <summary>Meilleurs decks du groupe (contre la méta du moment) ajoutés aux decks affinés à chaque passage.</summary>
    public int RefineTop { get; init; } = 20;
    /// <summary>Part à partir de laquelle un deck « compte » pour l'affinage.</summary>
    public double RefineMinShare { get; init; } = 0.005;
    public int Threads { get; init; } = 0;
    public ulong Seed { get; init; } = 1;
    /// <summary>Étape 6 B (D-118) : une meilleure réponse n'est essayée que si sa cohérence par le plan de victoire
    /// (<see cref="Cooking.IdeaCook.JudgedCoherence"/>, chance d'être jugé cohérent) atteint ce seuil ; 0 = toutes.</summary>
    public double MinCoherence { get; init; }
    /// <summary>
    /// Refonte du Cuisinier (D-120, 04/12/2026) : si ces réglages et <see cref="Oracle"/> sont donnés, les meilleures réponses
    /// sont cherchées par la recherche systématique de l'application (<see cref="WideCook"/> : toutes les combinaisons, decks
    /// toujours bien reliés à la carte imposée, course de duels) au lieu de l'ancien Cuisinier.
    /// </summary>
    public WideCookSettings? Wide { get; init; }
    public Oracle.DeckOracle? Oracle { get; init; }
    /// <summary>Copies de la méta pondérée données à la recherche systématique (moins que <see cref="WeightedSlots"/> : la course
    /// joue chaque copie).</summary>
    public int WideSlots { get; init; } = 12;
}

/// <summary>Un deck du groupe : ses cartes et d'où il vient (méta d'avant, proposition, meilleure réponse du tour n).</summary>
public sealed record PoolDeck(IReadOnlyList<DuelSlot> Deck, string Origin);

/// <summary>Bilan d'un tour : taille du groupe, écart à l'équilibre, meilleures réponses essayées et gardées, duels, durée.</summary>
/// <param name="BestResponse">Meilleure réponse <b>rejouée</b> (lot 22 A) ; sans candidate rejouée, la meilleure du premier tri.</param>
/// <param name="ScreenBest">Meilleure réponse au premier tri (mesure courte, optimiste).</param>
/// <param name="Verified">Nombre de meilleures réponses rejouées.</param>
public sealed record EquilibriumRound(int Iteration, int Pool, double Gap, int Support, int Tried, int Added, double BestResponse,
    long Duels, int Errors, double Minutes, double ScreenBest = double.NaN, int Verified = 0);

public sealed record EquilibriumProgress(int Iteration, string Step, double Fraction);

/// <summary>
/// Méta par équilibre (phase 21, plan §0 bis.4, méthode « double oracle ») : une méta = des decks <b>avec leur part de jeu</b>.
/// <list type="number">
/// <item>Tableau des face-à-face : chaque deck du groupe contre chaque autre, joué par <see cref="EquilibriumSettings.Player"/> ;</item>
/// <item>Parts de jeu : équilibre du tableau (« fictitious play ») ; un deck qui en contre un autre garde sa place ;</item>
/// <item>Meilleures réponses : pour des cartes imposées, le Cuisinier cherche le deck qui bat le mieux la méta pondérée ;
/// celles qui dépassent 50 % + marge entrent dans le groupe, et on recommence ;</item>
/// <item>Fin : quand aucune meilleure réponse ne passe la barre (ou après le nombre maximal de tours).</item>
/// </list>
/// L'état est enregistré après chaque étape (<c>etat.json</c>) : un calcul arrêté reprend là où il s'était arrêté.
/// Chaque duel a sa graine, tirée des deux decks : le résultat ne dépend ni de l'ordre ni des reprises.
/// </summary>
public static class EquilibriumMeta
{
    public sealed record SavedSlot(string Card, string? Talent);
    public sealed record SavedDeck(string Origin, List<SavedSlot> Cards);
    /// <summary>Résultats du tableau : pour chaque face-à-face « i|j » (i &lt; j), victoires de i (égalité = ½) et duels joués.</summary>
    public sealed record SavedState(string GameVersion, string Key, int Iteration, List<SavedDeck> Pool, Dictionary<string, double[]> Results,
        List<EquilibriumRound> Rounds, List<string> TriedCards, bool Finished, bool Converged = false,
        Dictionary<string, double[]>? Refined = null);

    public static string StatePath(string dir) => Path.Combine(dir, "etat.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>Calcule (ou reprend) la méta par équilibre dans <paramref name="dir"/>. Renvoie l'état final.</summary>
    public static SavedState Run(SimKnowledge kb, string dir, EquilibriumSettings s, IReadOnlyList<PoolDeck> start,
        Action<string>? log = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(dir);
        var key = $"{kb.GameVersion}|{s.Player}|{s.Pairs}|{s.Seed}";
        var state = File.Exists(StatePath(dir)) ? JsonSerializer.Deserialize<SavedState>(File.ReadAllText(StatePath(dir)), Json) : null;
        if (state is not null && (state.Key != key || state.GameVersion != kb.GameVersion))
            throw new InvalidOperationException($"Le dossier {dir} contient un calcul fait avec d'autres réglages ({state.Key}) : choisir un autre dossier.");
        if (state is null)
        {
            var pool = new List<SavedDeck>();
            var seen = new HashSet<string>();
            foreach (var d in start)
                if (seen.Add(GrandCuisinier.Key(d.Deck)))
                    pool.Add(new SavedDeck(d.Origin, d.Deck.Select(x => new SavedSlot(x.CardId, x.TalentId)).ToList()));
            state = new SavedState(kb.GameVersion, key, 0, pool, new Dictionary<string, double[]>(), [], [], false);
            Save(dir, state);
            log?.Invoke($"Groupe de départ : {pool.Count} decks ({string.Join(", ", pool.GroupBy(p => p.Origin.Split(' ')[0]).Select(g => $"{g.Count()} {g.Key}"))}).");
        }
        else log?.Invoke($"Reprise : tour {state.Iteration}, {state.Pool.Count} decks, {state.Results.Count} face-à-face déjà joués.");
        if (state.Finished && !state.Converged && s.MaxIterations > state.Iteration)
        {
            // Calcul arrêté au nombre maximal de tours, relancé avec plus de tours : il continue (le bilan du tour d'arrêt,
            // sans meilleures réponses, est retiré).
            var rounds = state.Rounds.Where(r => !(r.Iteration == state.Iteration + 1 && r.Tried == 0)).ToList();
            state = state with { Finished = false, Rounds = rounds };
            log?.Invoke($"Équilibre pas encore atteint : le calcul continue jusqu'à {s.MaxIterations} tours.");
        }

        var factory = Planning.EnginePlayers.Factory(s.Player) ?? throw new ArgumentException($"Joueur inconnu : {s.Player}.");
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        while (!state.Finished)
        {
            cancel.ThrowIfCancellationRequested();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            long duels = 0;
            var errors = 0;
            var decks = Decks(state);

            // 1. Tableau des face-à-face (seulement ceux qui manquent).
            var (played, err) = FillMatrix(kb, decks, state.Results, s, factory, log, () => Save(dir, state), cancel);
            duels += played; errors += err;
            Save(dir, state);

            // 2. Parts de jeu.
            var matrix = Matrix(decks, state.Results, state.Refined);
            var shares = Shares(matrix, s.ShareSteps);
            var gap = Gap(matrix, shares);
            var support = Enumerable.Range(0, decks.Count).Where(i => shares[i] > 1e-4).OrderByDescending(i => shares[i]).ToList();
            log?.Invoke($"Tour {state.Iteration + 1} : {decks.Count} decks, {support.Count} joués (part > 0,01 %), écart à l'équilibre dans le groupe {100 * gap:0.0} points.");
            foreach (var i in support.Take(8))
                log?.Invoke($"   {100 * shares[i]:0.0} % · {Describe(kb, decks[i])} ({state.Pool[i].Origin})");

            if (state.Iteration >= s.MaxIterations)
            {
                state = state with { Finished = true, Rounds = [.. state.Rounds, new EquilibriumRound(state.Iteration + 1, decks.Count, gap, support.Count, 0, 0, double.NaN, duels, errors, watch.Elapsed.TotalMinutes)] };
                Save(dir, state);
                log?.Invoke($"Nombre maximal de tours atteint ({s.MaxIterations}).");
                break;
            }

            // 3. Meilleures réponses à la méta pondérée.
            var weighted = Weighted(support.Select(i => (decks[i], shares[i])).ToList(), s.WeightedSlots);
            var rng = new Rng(s.Seed * 7919UL + (ulong)state.Iteration);
            var cards = s.CardsPerIteration is { } n && n < ids.Count ? ids.OrderBy(_ => rng.NextULong()).Take(n).Order(StringComparer.Ordinal).ToList() : ids;
            // L'équilibre ne peut être déclaré qu'après un tour où toutes les cartes ont été essayées (lot 22 A).
            var allCards = cards.Count == ids.Count;
            var known = decks.Select(GrandCuisinier.Key).ToHashSet();
            var candidates = new List<(IReadOnlyList<DuelSlot> Deck, string Card)>();
            var wide = s.Wide is not null && s.Oracle is not null;
            var wideMeta = wide ? Weighted(support.Select(i => (decks[i], shares[i])).ToList(), s.WideSlots) : [];
            for (var k = 0; k < cards.Count; k++)
            {
                cancel.ThrowIfCancellationRequested();
                var cardSeed = Mix(s.Seed, (ulong)state.Iteration, (ulong)k);
                CookResult res;
                try
                {
                    res = wide
                        ? WideCook.Cook(kb, [new FixedCard(cards[k])], s.Oracle!, wideMeta, s.Wide! with { Seed = cardSeed, Proposals = 1 }, cancel)
                        : GrandCuisinier.Cook(kb, [new FixedCard(cards[k])], s.Cook with { Seed = cardSeed, Meta = weighted, Proposals = 1 }, cancel);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Une carte qui fait échouer le Cuisinier ne doit pas arrêter un calcul de plusieurs heures.
                    log?.Invoke($"   carte {cards[k]} sautée : {e.Message}");
                    errors++;
                    continue;
                }
                duels += res.Duels;
                if (res.Proposals.Count > 0 && (s.MinCoherence <= 0 || Cooking.IdeaCook.JudgedCoherence(kb, res.Proposals[0].Deck) >= s.MinCoherence)
                    && known.Add(GrandCuisinier.Key(res.Proposals[0].Deck))) candidates.Add((res.Proposals[0].Deck, cards[k]));
                if ((k + 1) % 25 == 0) log?.Invoke($"   meilleures réponses : {k + 1}/{cards.Count} cartes, {candidates.Count} decks nouveaux, {watch.Elapsed.TotalMinutes:0} min");
            }

            // 4. Chaque meilleure réponse jouée contre la méta pondérée (decks joués seulement).
            var supportDecks = support.Select(i => decks[i]).ToList();
            var supportShares = support.Select(i => shares[i]).ToList();
            var values = new double[candidates.Count];
            var cErrors = 0;
            Parallel.For(0, candidates.Count, Options(s, cancel), c =>
            {
                double v = 0;
                for (var j = 0; j < supportDecks.Count; j++)
                {
                    var (w, g, e) = PlayMatch(kb, candidates[c].Deck, supportDecks[j], s.CandidatePairs, s.Seed ^ 0xCA2D1DA7EUL, factory);
                    if (e > 0) Interlocked.Add(ref cErrors, e);
                    v += supportShares[j] * (g > 0 ? w / g : 0.5);
                }
                values[c] = v;
            });
            duels += (long)candidates.Count * supportDecks.Count * s.CandidatePairs * 2;
            errors += cErrors;
            var screenBest = candidates.Count == 0 ? double.NaN : values.Max();

            // 5. Lot 22 A : les meilleures du premier tri (au-dessus de 50 %) sont rejouées avec beaucoup plus de duels et
            //    d'autres graines ; seule cette mesure décide de leur entrée (fin de la « malédiction du gagnant »).
            var shortlist = Enumerable.Range(0, candidates.Count).Where(c => values[c] > 0.5)
                .OrderByDescending(c => values[c]).Take(s.VerifyMax).ToList();
            var verified = new double[candidates.Count];
            var vErrors = 0;
            Parallel.ForEach(shortlist, Options(s, cancel), c =>
            {
                double v = 0;
                for (var j = 0; j < supportDecks.Count; j++)
                {
                    var (w, g, e) = PlayMatch(kb, candidates[c].Deck, supportDecks[j], s.VerifyPairs, s.Seed ^ 0x7E21F1EDUL, factory);
                    if (e > 0) Interlocked.Add(ref vErrors, e);
                    v += supportShares[j] * (g > 0 ? w / g : 0.5);
                }
                verified[c] = v;
            });
            duels += (long)shortlist.Count * supportDecks.Count * s.VerifyPairs * 2;
            errors += vErrors;
            var above = shortlist.Where(c => verified[c] > 0.5 + s.Margin).OrderByDescending(c => verified[c]).ToList();
            var added = above.Take(s.MaxAdded).ToList();
            var best = shortlist.Count > 0 ? shortlist.Max(c => verified[c]) : screenBest;
            log?.Invoke($"   {candidates.Count} meilleures réponses nouvelles ; meilleure au premier tri : {(double.IsNaN(screenBest) ? "—" : $"{100 * screenBest:0.0} %")} ; " +
                        $"{shortlist.Count} rejouée(s) ({s.VerifyPairs} paires par adversaire), meilleure rejouée : {(shortlist.Count == 0 ? "—" : $"{100 * best:0.0} %")} ; " +
                        $"{above.Count} au-dessus de {100 * (0.5 + s.Margin):0.0} %, {added.Count} entrent dans le groupe.");
            foreach (var c in added.Take(5))
                log?.Invoke($"   + {100 * verified[c]:0.0} % (premier tri {100 * values[c]:0.0} %) · {Describe(kb, candidates[c].Deck)}");

            var pool2 = state.Pool.Concat(added.Select(c => new SavedDeck($"réponse {state.Iteration + 1} ({kb.CardName(kb.Card(candidates[c].Card))})",
                candidates[c].Deck.Select(x => new SavedSlot(x.CardId, x.TalentId)).ToList()))).ToList();
            var round = new EquilibriumRound(state.Iteration + 1, decks.Count, gap, support.Count, candidates.Count, added.Count, best, duels, errors, watch.Elapsed.TotalMinutes,
                screenBest, shortlist.Count);
            state = state with { Iteration = state.Iteration + 1, Pool = pool2, Rounds = [.. state.Rounds, round], Finished = added.Count == 0 && allCards, Converged = added.Count == 0 && allCards };
            Save(dir, state);
            if (added.Count == 0)
                log?.Invoke(allCards ? "Aucune meilleure réponse ne bat nettement la méta pondérée : équilibre atteint."
                                     : "Aucune meilleure réponse gardée, mais toutes les cartes n'ont pas été essayées : le calcul continue avec d'autres cartes.");
        }
        if (s.RefinePairs > 0) state = Refine(kb, dir, state, s, factory, log, cancel);
        return state;
    }

    /// <summary>
    /// Tableau affiné : rejoue avec <see cref="EquilibriumSettings.RefinePairs"/> paires les face-à-face entre les decks qui
    /// comptent, puis recalcule versions et parts ; recommence tant que de nouveaux decks deviennent importants.
    /// Les résultats affinés remplacent ceux du tableau de base (état : <c>Refined</c>).
    /// </summary>
    private static SavedState Refine(SimKnowledge kb, string dir, SavedState state, EquilibriumSettings s, Func<ulong, IDuelPlayer> factory,
        Action<string>? log, CancellationToken cancel)
    {
        var refined = state.Refined ?? new Dictionary<string, double[]>();
        state = state with { Refined = refined };
        var decks = Decks(state);
        for (var pass = 1; pass <= s.RefineRounds; pass++)
        {
            cancel.ThrowIfCancellationRequested();
            var m = Matrix(decks, state.Results, refined);
            var (chosen, sh) = Equilibrium(decks, m, s);
            var mix = new double[decks.Count];
            for (var a = 0; a < chosen.Count; a++) mix[chosen[a]] = sh[a];
            var value = Values(m, mix);
            var support = Enumerable.Range(0, chosen.Count).Where(a => sh[a] >= s.RefineMinShare).Select(a => chosen[a]).ToList();
            var families = support.Select(i => CardsKey(decks[i])).ToHashSet();
            var important = support
                .Concat(Enumerable.Range(0, decks.Count).Where(i => families.Contains(CardsKey(decks[i]))))
                .Concat(Enumerable.Range(0, decks.Count).OrderByDescending(i => value[i]).Take(s.RefineTop))
                .Distinct().OrderBy(i => i).ToList();
            var todo = new List<(int I, int J)>();
            for (var x = 0; x < important.Count; x++)
                for (var y = x + 1; y < important.Count; y++)
                {
                    var (i, j) = (important[x], important[y]);
                    if (!refined.ContainsKey(PairKey(decks[i], decks[j])) && !refined.ContainsKey(PairKey(decks[j], decks[i]))) todo.Add((i, j));
                }
            log?.Invoke($"Affinage {pass} : {support.Count} decks joués, {important.Count} decks qui comptent, meilleur contre la méta {100 * value.Max():0.0} % ; " +
                        $"{todo.Count} face-à-face à rejouer ({todo.Count * s.RefinePairs * 2} duels).");
            if (todo.Count == 0) break;
            var bag = new ConcurrentQueue<(string Key, double[] Value)>();
            var errors = 0;
            Parallel.ForEach(todo, Options(s, cancel), t =>
            {
                var (w, g, e) = PlayMatch(kb, decks[t.I], decks[t.J], s.RefinePairs, s.Seed ^ 0x5EF1AEDUL, factory);
                if (e > 0) Interlocked.Add(ref errors, e);
                bag.Enqueue((PairKey(decks[t.I], decks[t.J]), [w, g]));
            });
            lock (state.Results) while (bag.TryDequeue(out var r)) refined[r.Key] = r.Value;
            if (errors > 0) log?.Invoke($"   {errors} erreur(s) pendant l'affinage.");
            Save(dir, state);
        }
        var final = Matrix(decks, state.Results, refined);
        var (fc, fs) = Equilibrium(decks, final, s);
        var fmix = new double[decks.Count];
        for (var a = 0; a < fc.Count; a++) fmix[fc[a]] = fs[a];
        var fv = Values(final, fmix);
        log?.Invoke($"Après affinage : {fc.Count(a => fs[fc.IndexOf(a)] >= s.MinShare)} decks à 1 % ou plus ; le meilleur deck essayé fait {100 * fv.Max():0.0} % contre la méta.");
        return state;
    }

    /// <summary>Valeur de chaque deck contre un mélange (parts) : Σ part(j) × score(i contre j).</summary>
    private static double[] Values(double[,] m, double[] mix)
    {
        var n = mix.Length;
        var v = new double[n];
        for (var i = 0; i < n; i++)
        {
            double x = 0;
            for (var j = 0; j < n; j++) if (mix[j] > 0) x += mix[j] * m[i, j];
            v[i] = x;
        }
        return v;
    }

    /// <summary>
    /// Équilibre du tableau, avec (si demandé) une seule version par combinaison de 4 cartes : la meilleure contre la méta du
    /// moment ; on recommence tant que le choix des versions change. Renvoie les decks retenus et leurs parts.
    /// </summary>
    private static (List<int> Chosen, double[] Shares) Equilibrium(List<IReadOnlyList<DuelSlot>> decks, double[,] m, EquilibriumSettings s)
    {
        var all = Enumerable.Range(0, decks.Count).ToList();
        var full = Shares(m, s.ShareSteps);
        if (!s.OneVariantPerCards) return (all, full);
        var mix = full;
        List<int>? chosen = null;
        double[] sub = full;
        for (var it = 0; it < 6; it++)
        {
            var value = Values(m, mix);
            var next = all.GroupBy(i => CardsKey(decks[i]))
                .Select(g => g.OrderByDescending(i => value[i]).ThenBy(i => GrandCuisinier.Key(decks[i]), StringComparer.Ordinal).First())
                .OrderBy(i => i).ToList();
            var sm = new double[next.Count, next.Count];
            for (var a = 0; a < next.Count; a++)
                for (var b = 0; b < next.Count; b++) sm[a, b] = m[next[a], next[b]];
            sub = Shares(sm, s.ShareSteps);
            mix = new double[decks.Count];
            for (var a = 0; a < next.Count; a++) mix[next[a]] = sub[a];
            if (chosen is not null && chosen.SequenceEqual(next)) break;
            chosen = next;
        }
        return (chosen!, sub);
    }

    /// <summary>Méta finale : decks dont la part dépasse <see cref="EquilibriumSettings.MinShare"/> (au plus MaxDecks), parts recalculées sur eux.</summary>
    public static IReadOnlyList<MetaDeck> FinalMeta(SavedState state, EquilibriumSettings s)
    {
        var decks = Decks(state);
        var matrix = Matrix(decks, state.Results, state.Refined);
        // Decks retenus : tous, ou une seule version (talents et ordre) par combinaison de 4 cartes : la meilleure contre la méta.
        var (chosen, subShares) = Equilibrium(decks, matrix, s);
        var sub = new double[chosen.Count, chosen.Count];
        for (var a = 0; a < chosen.Count; a++)
            for (var b = 0; b < chosen.Count; b++) sub[a, b] = matrix[chosen[a], chosen[b]];

        var keep = Enumerable.Range(0, chosen.Count).Where(a => subShares[a] >= s.MinShare).OrderByDescending(a => subShares[a]).Take(s.MaxDecks).ToList();
        var total = keep.Sum(a => subShares[a]);
        return keep.Select(a => new MetaDeck(decks[chosen[a]], Enumerable.Range(0, chosen.Count).Sum(b => subShares[b] * sub[a, b]), state.Pool[chosen[a]].Origin)
        { Share = subShares[a] / total }).ToList();
    }

    /// <summary>Combinaison de cartes d'un deck, sans les talents ni l'ordre.</summary>
    public static string CardsKey(IReadOnlyList<DuelSlot> deck) => string.Join("|", deck.Select(x => x.CardId).Order(StringComparer.Ordinal));

    /// <summary>
    /// Écart d'une méta livrée contre <b>tous</b> les decks essayés pendant le calcul : ce que gagne le meilleur d'entre eux contre
    /// elle (parts de la méta), au-delà de 50 %, d'après le tableau des face-à-face. Négatif ou proche de 0 = rien ne la bat nettement.
    /// </summary>
    public static (double Gap, IReadOnlyList<DuelSlot> Best) GapAgainstPool(SavedState state, IReadOnlyList<MetaDeck> meta)
    {
        var decks = Decks(state);
        var matrix = Matrix(decks, state.Results, state.Refined);
        var index = decks.Select((d, i) => (GrandCuisinier.Key(d), i)).ToDictionary(x => x.Item1, x => x.i);
        var weights = meta.Select(m => (index[GrandCuisinier.Key(m.Deck)], m.Share ?? 1.0 / meta.Count)).ToList();
        var bestValue = double.MinValue;
        var best = 0;
        for (var i = 0; i < decks.Count; i++)
        {
            var v = weights.Sum(w => w.Item2 * matrix[i, w.Item1]);
            if (v > bestValue) { bestValue = v; best = i; }
        }
        return (bestValue - 0.5, decks[best]);
    }

    // ------------------------------------------------------------------ tableau

    internal static List<IReadOnlyList<DuelSlot>> Decks(SavedState state) =>
        state.Pool.Select(p => (IReadOnlyList<DuelSlot>)p.Cards.Select(c => new DuelSlot(c.Card, c.Talent)).ToList()).ToList();

    private static string PairKey(IReadOnlyList<DuelSlot> a, IReadOnlyList<DuelSlot> b) => GrandCuisinier.Key(a) + "#" + GrandCuisinier.Key(b);

    private static (long Played, int Errors) FillMatrix(SimKnowledge kb, List<IReadOnlyList<DuelSlot>> decks, Dictionary<string, double[]> results,
        EquilibriumSettings s, Func<ulong, IDuelPlayer> factory, Action<string>? log, Action save, CancellationToken cancel)
    {
        var todo = new List<(int I, int J)>();
        for (var i = 0; i < decks.Count; i++)
            for (var j = i + 1; j < decks.Count; j++)
                if (!results.ContainsKey(PairKey(decks[i], decks[j])) && !results.ContainsKey(PairKey(decks[j], decks[i]))) todo.Add((i, j));
        if (todo.Count == 0) return (0, 0);
        log?.Invoke($"   tableau : {todo.Count} face-à-face à jouer ({todo.Count * s.Pairs * 2} duels)…");
        var bag = new ConcurrentQueue<(string Key, double[] Value)>();
        var errors = 0;
        var done = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var lastLog = 0L;
        Parallel.ForEach(todo, Options(s, cancel), t =>
        {
            var (w, g, e) = PlayMatch(kb, decks[t.I], decks[t.J], s.Pairs, s.Seed, factory);
            if (e > 0) Interlocked.Add(ref errors, e);
            bag.Enqueue((PairKey(decks[t.I], decks[t.J]), [w, g]));
            var k = Interlocked.Increment(ref done);
            if (watch.ElapsedMilliseconds - Volatile.Read(ref lastLog) <= 120_000) return;
            lock (results)
            {
                if (watch.ElapsedMilliseconds - lastLog <= 120_000) return;
                lastLog = watch.ElapsedMilliseconds;
                while (bag.TryDequeue(out var x)) results[x.Key] = x.Value;
                save();
                log?.Invoke($"   tableau : {k}/{todo.Count} face-à-face, {k * s.Pairs * 2 / Math.Max(1, watch.Elapsed.TotalSeconds):0} duels/s");
            }
        });
        lock (results) while (bag.TryDequeue(out var x)) results[x.Key] = x.Value;
        return ((long)todo.Count * s.Pairs * 2, errors);
    }

    /// <summary>Face-à-face : <paramref name="pairs"/> paires de duels (places échangées, même graine). Victoires de a (égalité = ½), duels comptés, erreurs.</summary>
    internal static (double Wins, int Games, int Errors) PlayMatch(SimKnowledge kb, IReadOnlyList<DuelSlot> a, IReadOnlyList<DuelSlot> b, int pairs,
        ulong seed, Func<ulong, IDuelPlayer> factory)
    {
        var rng = new Rng(seed ^ Hash(GrandCuisinier.Key(a)) ^ (Hash(GrandCuisinier.Key(b)) * 0x9E3779B97F4A7C15UL));
        double wins = 0;
        int games = 0, errors = 0;
        for (var p = 0; p < pairs; p++)
        {
            var duelSeed = rng.NextULong();
            var s0 = rng.NextULong();
            var s1 = rng.NextULong();
            for (var side = 0; side < 2; side++)
            {
                try
                {
                    var duel = side == 0 ? new Duel(kb, a, b, duelSeed) : new Duel(kb, b, a, duelSeed);
                    duel.Log.Enabled = false;
                    var r = DuelRunner.Play(duel, factory(s0), factory(s1));
                    var aSide = side == 0 ? 0 : 1;
                    wins += r.Winner is null ? 0.5 : r.Winner == aSide ? 1 : 0;
                    games++;
                }
                catch (Exception) { errors++; }
            }
        }
        return (wins, games, errors);
    }

    /// <summary>Tableau des scores : m[i,j] = part des points de i contre j (m[j,i] = 1 − m[i,j], m[i,i] = ½).</summary>
    internal static double[,] Matrix(List<IReadOnlyList<DuelSlot>> decks, Dictionary<string, double[]> results,
        Dictionary<string, double[]>? refined = null)
    {
        var n = decks.Count;
        var m = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            m[i, i] = 0.5;
            for (var j = i + 1; j < n; j++)
            {
                double v = 0.5;
                // Tableau affiné d'abord (beaucoup plus de duels), sinon tableau de base.
                if (refined is not null && refined.TryGetValue(PairKey(decks[i], decks[j]), out var f) && f[1] > 0) v = f[0] / f[1];
                else if (refined is not null && refined.TryGetValue(PairKey(decks[j], decks[i]), out var f2) && f2[1] > 0) v = 1 - f2[0] / f2[1];
                else if (results.TryGetValue(PairKey(decks[i], decks[j]), out var r) && r[1] > 0) v = r[0] / r[1];
                else if (results.TryGetValue(PairKey(decks[j], decks[i]), out var q) && q[1] > 0) v = 1 - q[0] / q[1];
                m[i, j] = v;
                m[j, i] = 1 - v;
            }
        }
        return m;
    }

    /// <summary>
    /// Parts de jeu à l'équilibre du tableau, par « fictitious play » : à chaque pas, on ajoute le deck qui bat le mieux le
    /// mélange des pas précédents ; les fréquences tendent vers un équilibre (jeu à somme nulle).
    /// </summary>
    public static double[] Shares(double[,] m, int steps)
    {
        var n = m.GetLength(0);
        var count = new double[n];
        var value = new double[n];   // value[i] = Σ_t (m[i, br_t] − ½)
        var br = 0;
        var bestStart = double.MinValue;
        for (var i = 0; i < n; i++)
        {
            double v = 0;
            for (var j = 0; j < n; j++) v += m[i, j];
            if (v > bestStart) { bestStart = v; br = i; }
        }
        for (var t = 0; t < steps; t++)
        {
            count[br]++;
            var next = 0;
            var best = double.MinValue;
            for (var i = 0; i < n; i++)
            {
                value[i] += m[i, br] - 0.5;
                if (value[i] > best) { best = value[i]; next = i; }
            }
            br = next;
        }
        var total = count.Sum();
        return count.Select(c => c / total).ToArray();
    }

    /// <summary>Écart à l'équilibre : ce que gagne le meilleur deck du groupe contre la méta pondérée, au-delà de 50 %.</summary>
    public static double Gap(double[,] m, double[] shares)
    {
        var n = shares.Length;
        var best = double.MinValue;
        for (var i = 0; i < n; i++)
        {
            double v = 0;
            for (var j = 0; j < n; j++) v += shares[j] * m[i, j];
            best = Math.Max(best, v);
        }
        return best - 0.5;
    }

    /// <summary>Méta pondérée sous forme de liste : chaque deck répété selon sa part (plus forts restes), au moins une fois.</summary>
    public static IReadOnlyList<IReadOnlyList<DuelSlot>> Weighted(IReadOnlyList<(IReadOnlyList<DuelSlot> Deck, double Share)> meta, int slots)
    {
        if (meta.Count == 0) return [];
        var total = meta.Sum(m => m.Share);
        var exact = meta.Select(m => m.Share / total * slots).ToList();
        var copies = exact.Select(e => Math.Max(1, (int)Math.Floor(e))).ToList();
        var order = Enumerable.Range(0, meta.Count).OrderByDescending(i => exact[i] - Math.Floor(exact[i])).ToList();
        for (var k = 0; copies.Sum() < slots && k < order.Count; k++) copies[order[k]]++;
        return Enumerable.Range(0, meta.Count).SelectMany(i => Enumerable.Repeat(meta[i].Deck, copies[i])).ToList();
    }

    /// <summary>Score pondéré de la méta A contre la méta B (chaque deck de A contre chaque deck de B, poids = parts).</summary>
    public static (double Score, int Duels, int Errors) Versus(SimKnowledge kb, IReadOnlyList<MetaDeck> a, IReadOnlyList<MetaDeck> b, string player, int pairs, ulong seed, int threads = 0)
    {
        var factory = PlayerCatalog.Factory(player) ?? throw new ArgumentException($"Joueur inconnu : {player}.");
        double Wa(MetaDeck m) => m.Share ?? 1.0 / a.Count;
        double Wb(MetaDeck m) => m.Share ?? 1.0 / b.Count;
        var cells = a.SelectMany((x, i) => b.Select((y, j) => (i, j))).ToList();
        var res = new double[cells.Count];
        var errors = 0;
        Parallel.For(0, cells.Count, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount - 2) }, k =>
        {
            var (i, j) = cells[k];
            var (w, g, e) = PlayMatch(kb, a[i].Deck, b[j].Deck, pairs, seed, factory);
            if (e > 0) Interlocked.Add(ref errors, e);
            res[k] = g > 0 ? w / g : 0.5;
        });
        var sa = a.Sum(Wa);
        var sb = b.Sum(Wb);
        var score = cells.Select((c, k) => Wa(a[c.i]) / sa * Wb(b[c.j]) / sb * res[k]).Sum();
        return (score, cells.Count * pairs * 2, errors);
    }

    // ------------------------------------------------------------------ outils

    private static ParallelOptions Options(EquilibriumSettings s, CancellationToken cancel) => new()
    {
        MaxDegreeOfParallelism = s.Threads > 0 ? s.Threads : Math.Max(1, Environment.ProcessorCount - 2),
        CancellationToken = cancel,
    };

    private static void Save(string dir, SavedState state)
    {
        var path = StatePath(dir);
        var tmp = path + ".tmp";
        lock (state.Results) File.WriteAllText(tmp, JsonSerializer.Serialize(state, Json));
        File.Move(tmp, path, overwrite: true);
    }

    private static string Describe(SimKnowledge kb, IReadOnlyList<DuelSlot> d) =>
        string.Join(" · ", d.Select(x => kb.CardName(kb.Card(x.CardId)) + (x.TalentId is null ? "" : $" ({x.TalentId})")));

    private static ulong Hash(string text)
    {
        var h = 14695981039346656037UL;
        foreach (var c in text) { h ^= c; h *= 1099511628211UL; }
        return h;
    }

    private static ulong Mix(ulong seed, ulong a, ulong b) =>
        new Rng(seed ^ (0x9E3779B97F4A7C15UL * (a + 1)) ^ (0xD1B54A32D192ED03UL * (b + 1))).NextULong();
}
