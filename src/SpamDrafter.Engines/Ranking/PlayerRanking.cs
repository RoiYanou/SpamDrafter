using System.Text.Json;
using SpamDrafter.Engines.Oracle;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Engines.Ranking;

/// <summary>Bilan d'une paire de joueurs (A contre B), enregistré dans <c>paires/A__B.json</c>.</summary>
public sealed record PairResult(string A, string B, int WinsA, int WinsB, int Draws, int Errors, int Unfinished,
    double Seconds, string Settings)
{
    public int Counted => WinsA + WinsB + Draws;
    /// <summary>Score de A : victoires + moitié des égalités (0 à 1).</summary>
    public double ScoreA => Counted == 0 ? 0.5 : (WinsA + 0.5 * Draws) / Counted;
    /// <summary>Banc « tout contre tout » seulement : score de A quand son deck contient chaque carte.</summary>
    public IReadOnlyList<CardScore>? Cards { get; init; }
}

/// <summary>
/// Score de A (0 à 1) sur les face-à-face (4 duels chacun) où la carte était dans l'un des deux decks ; <see cref="Spread"/> :
/// écart type du score d'un face-à-face (0 pour un ancien bilan, qui ne le gardait pas).
/// </summary>
public sealed record CardScore(string Card, int Games, double ScoreA)
{
    public double Spread { get; init; }
}

/// <summary>Écart de jeu sur une carte : score, écart à la moyenne, marge à 95 % et « z » (écart / erreur type ; négatif = moins bien).</summary>
public sealed record CardGap(string Card, int Games, double Score, double Gap, double Margin, double Z);

/// <summary>
/// Une carte vue par le détecteur de cartes mal jouées (phase 19, lot B) : écart de chaque joueur testé contre le joueur de
/// référence (le plus fort), du point de vue du joueur testé. <see cref="Worst"/> : le « z » le plus bas.
/// </summary>
public sealed record CardReviewRow(string Card, IReadOnlyDictionary<string, CardGap> ByPlayer)
{
    public double Worst => ByPlayer.Count == 0 ? 0 : ByPlayer.Values.Min(g => g.Z);
    /// <summary>« à travailler » (z ≤ −3 : très peu de chances d'être un hasard, même sur 151 cartes), « à surveiller » (z ≤ −2), sinon vide.</summary>
    public string Verdict => Worst <= -3 ? "à travailler" : Worst <= -2 ? "à surveiller" : "";
}

/// <summary>Une ligne du classement : Elo et marge à 95 % (rééchantillonnage).</summary>
public sealed record RatingRow(string Player, double Elo, double Low, double High);

/// <summary>Classement complet : lignes triées par Elo, bilans des paires, avertissements.</summary>
public sealed record RankingResult(IReadOnlyList<RatingRow> Rows, IReadOnlyList<PairResult> Pairs, IReadOnlyList<string> Warnings,
    int PairsPlayed, int PairsReused);

/// <summary>
/// Classement Elo des joueurs (phase 18, lot A, D-102 ; protocole : <c>PLAN_GRAND_JOUEUR_APPRENANT.md</c> §4.1.1).
/// Chaque paire de joueurs joue le même lot de decks <b>en miroir</b> (les deux joueurs ont le même deck : seul le jeu compte),
/// places échangées (<see cref="Bench.Run"/>). Variante « tout contre tout » (phase 19, D-104) : decks différents des deux côtés,
/// chaque joueur tenant chacun des deux decks (<see cref="Matchups"/>). Une paire déjà jouée avec les mêmes réglages n'est pas rejouée : ajouter
/// un joueur ne joue que ses paires. Elo par le modèle de Bradley-Terry (maximum de vraisemblance), heuristique = 1 500.
/// </summary>
public static class PlayerRanking
{
    public const string Anchor = "heuristique";
    public const double AnchorElo = 1500;
    /// <summary>Au-delà de ce score, l'écart d'Elo d'une paire est peu précis (presque toutes les parties gagnées).</summary>
    public const double Lopsided = 0.97;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Decks en miroir, tirés d'avance avec la graine : 40 % decks de la méta, 30 % variantes d'un deck de la méta
    /// (1 ou 2 cartes ou talents changés), 30 % decks au hasard. Sans méta : tous au hasard.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<DuelSlot>> Decks(SimKnowledge kb, IReadOnlyList<IReadOnlyList<DuelSlot>> meta, int count, ulong seed)
    {
        var rng = new Rng(seed * 7_919UL + 17);
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        var list = new List<IReadOnlyList<DuelSlot>>(count);
        for (var i = 0; i < count; i++)
        {
            var x = rng.NextDouble();
            if (meta.Count > 0 && x < 0.4) list.Add(meta[rng.Next(0, meta.Count)]);
            else if (meta.Count > 0 && x < 0.7) list.Add(OracleDuels.Variant(kb, ids, meta[rng.Next(0, meta.Count)], rng, rng.NextDouble() < 0.7 ? 1 : 2));
            else list.Add(Bench.RandomDeck(kb, rng));
        }
        return list;
    }

    /// <summary>
    /// Banc « tout contre tout » (phase 19, lot A, D-104) : face-à-face de decks DIFFÉRENTS, tirés d'avance avec la graine.
    /// Le 1ᵉʳ deck de chaque face-à-face prend ses cartes dans un paquet de toutes les cartes mélangées (on y repioche quand il
    /// est vide) : chaque carte apparaît aussi souvent que les autres. Le 2ᵉ : 30 % deck de la méta, 30 % variante d'un deck
    /// de la méta, 40 % tiré comme le 1ᵉʳ. Talents : au hasard parmi ceux de la carte, ou aucun.
    /// </summary>
    /// <summary>
    /// Face-à-face <b>équilibrés</b> (25/11/2026) : tirés comme <see cref="Matchups"/>, gardés seulement si l'oracle de deck prédit
    /// entre 50 % − <paramref name="band"/> et 50 % + <paramref name="band"/> pour le 1ᵉʳ deck. Là, c'est le jeu qui décide :
    /// mesuré sur 1.31 (intuition contre rapide), 62 % des face-à-face décidés par le jeu au lieu de 28 %, signal ≈ 2 fois plus fort
    /// par face-à-face. Même graine = mêmes face-à-face. Si trop peu sont trouvés, les derniers tirés complètent la liste.
    /// </summary>
    public static IReadOnlyList<(IReadOnlyList<DuelSlot> X, IReadOnlyList<DuelSlot> Y)> BalancedMatchups(SimKnowledge kb,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, int count, ulong seed, Func<IReadOnlyList<DuelSlot>, IReadOnlyList<DuelSlot>, double> win, double band)
    {
        var kept = new List<(IReadOnlyList<DuelSlot> X, IReadOnlyList<DuelSlot> Y)>(count);
        var rest = new List<(IReadOnlyList<DuelSlot> X, IReadOnlyList<DuelSlot> Y)>();
        for (var batch = 0; kept.Count < count && batch < 30; batch++)
            foreach (var m in Matchups(kb, meta, 10 * count, seed + (ulong)batch * 7_919UL))
            {
                if (kept.Count == count) break;
                if (Math.Abs(win(m.X, m.Y) - 0.5) <= band) kept.Add(m); else if (rest.Count < count) rest.Add(m);
            }
        return kept.Count == count ? kept : kept.Concat(rest).Take(count).ToList();
    }

    public static IReadOnlyList<(IReadOnlyList<DuelSlot> X, IReadOnlyList<DuelSlot> Y)> Matchups(SimKnowledge kb,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, int count, ulong seed)
    {
        var rng = new Rng(seed * 6_151UL + 29);
        var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        List<string> pileX = [], pileY = [];                 // un paquet par côté : chacun couvre toutes les cartes à parts égales
        IReadOnlyList<DuelSlot> Covering(List<string> pile)
        {
            var deck = new List<DuelSlot>();
            while (deck.Count < kb.Settings.CardsPerDeck)
            {
                if (pile.Count == 0) pile.AddRange(ids.OrderBy(_ => rng.NextULong()));
                var id = pile[^1];
                pile.RemoveAt(pile.Count - 1);
                if (deck.Any(s => s.CardId == id)) { pile.Insert(0, id); continue; }   // pas de doublon : la carte attend son tour
                var talents = kb.Card(id).Talents;
                var k = rng.Next(0, talents.Count + 1);
                deck.Add(new DuelSlot(id, k == 0 ? null : talents[k - 1]));
            }
            return deck;
        }
        var list = new List<(IReadOnlyList<DuelSlot>, IReadOnlyList<DuelSlot>)>(count);
        for (var i = 0; i < count; i++)
        {
            var x = Covering(pileX);
            var r = rng.NextDouble();
            var y = meta.Count > 0 && r < 0.3 ? meta[rng.Next(0, meta.Count)]
                : meta.Count > 0 && r < 0.6 ? OracleDuels.Variant(kb, ids, meta[rng.Next(0, meta.Count)], rng, rng.NextDouble() < 0.7 ? 1 : 2)
                : Covering(pileY);
            list.Add((x, y));
        }
        return list;
    }

    /// <summary>Réglages qui doivent être identiques pour qu'un bilan soit repris : version, poids du joueur, graine, nombre de duels.</summary>
    public static string SettingsKey(SimKnowledge kb, ulong seed, int games, int metaCount, bool allVsAll = false) =>
        $"v{kb.GameVersion}|p{PlayerWeightsFile.Fingerprint(kb.PlayerWeights)}|s{seed}|n{games}|m{metaCount}|" + (allVsAll ? "banc2" : "decks1");

    /// <summary>
    /// Cartes où A fait nettement mieux ou moins bien que sa moyenne contre B (banc « tout contre tout »), au moins
    /// <paramref name="minGames"/> duels : (carte, duels, score de A, écart à sa moyenne), les pires d'abord.
    /// </summary>
    public static IReadOnlyList<CardGap> CardGaps(PairResult p, int minGames = 40) =>
        (p.Cards ?? []).Where(c => c.Games >= minGames).Select(c =>
        {
            var se = c.Spread / Math.Sqrt(Math.Max(1, c.Games / 4.0));
            var gap = c.ScoreA - p.ScoreA;
            return new CardGap(c.Card, c.Games, c.ScoreA, gap, 1.96 * se, se > 0 ? gap / se : 0);
        }).OrderBy(c => c.Gap).ToList();

    /// <summary>
    /// Détecteur de cartes mal jouées (phase 19, lot B, D-104) : pour chaque carte, écart de chaque joueur testé contre
    /// <paramref name="reference"/> (paires du banc qui l'opposent à la référence), rangé du plus inquiétant au moins inquiétant.
    /// Un écart négatif : le joueur testé fait moins bien que d'habitude contre la référence quand cette carte est en jeu
    /// (dans son deck ou dans celui d'en face).
    /// </summary>
    public static IReadOnlyList<CardReviewRow> CardReview(IEnumerable<PairResult> pairs, string reference, int minGames = 40)
    {
        var rows = new Dictionary<string, Dictionary<string, CardGap>>(StringComparer.Ordinal);
        foreach (var p in pairs.Where(p => p.Cards is not null && (p.A == reference || p.B == reference) && p.A != p.B))
        {
            var tested = p.A == reference ? p.B : p.A;
            foreach (var g in CardGaps(p, minGames))
            {
                var mine = p.A == reference ? g with { Score = 1 - g.Score, Gap = -g.Gap, Z = -g.Z } : g;
                (rows.TryGetValue(g.Card, out var d) ? d : rows[g.Card] = new(StringComparer.Ordinal))[tested] = mine;
            }
        }
        return rows.Select(r => new CardReviewRow(r.Key, r.Value)).OrderBy(r => r.Worst).ThenBy(r => r.Card, StringComparer.Ordinal).ToList();
    }

    public static string PairPath(string dir, string a, string b) => Path.Combine(dir, "paires", $"{Safe(a)}__{Safe(b)}.json");
    private static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ':' ? '_' : c));

    /// <summary>Joue (ou reprend) toutes les paires, puis calcule le classement et l'écrit dans <c>classement.json</c>.</summary>
    /// <param name="factory">Fabrique d'un joueur par son nom (par défaut <see cref="PlayerCatalog.Factory"/>).</param>
    /// <param name="wanted">Paires à jouer (par défaut toutes) ; une paire déjà jouée compte toujours.</param>
    /// <param name="cancel">Arrêt demandé : pris en compte entre deux paires.</param>
    public static RankingResult Run(SimKnowledge kb, string dir, IReadOnlyList<string> players, int gamesPerPair, ulong seed,
        IReadOnlyList<IReadOnlyList<DuelSlot>> meta, Action<string>? report = null, int bootstrap = 200,
        Func<string, Func<ulong, IDuelPlayer>?>? factory = null, Func<string, string, bool>? wanted = null, CancellationToken cancel = default,
        bool allVsAll = false)
    {
        factory ??= PlayerCatalog.Factory;
        if (players.Count < 2) throw new ArgumentException("Il faut au moins deux joueurs.");
        if (players.Distinct(StringComparer.OrdinalIgnoreCase).Count() != players.Count) throw new ArgumentException("Un joueur est cité deux fois.");
        var factories = players.ToDictionary(p => p, p => factory(p) ?? throw new ArgumentException($"Joueur inconnu : {p}."));
        // Miroir : paires de 2 duels (places échangées). Tout contre tout : 4 duels par face-à-face (chaque joueur tient
        // chacun des deux decks, à chaque place), donc la force des decks s'annule et seul le jeu compte.
        var games = allVsAll ? (gamesPerPair + 3) / 4 * 4 : gamesPerPair + gamesPerPair % 2;
        var decks = allVsAll ? [] : Decks(kb, meta, games / 2, seed);
        var matchups = allVsAll ? Matchups(kb, meta, games / 4, seed) : [];
        var settings = SettingsKey(kb, seed, games, meta.Count, allVsAll);
        Directory.CreateDirectory(Path.Combine(dir, "paires"));

        var pairs = new List<PairResult>();
        int played = 0, reused = 0;
        for (var i = 0; i < players.Count; i++)
        for (var j = i + 1; j < players.Count; j++)
        {
            var (a, b) = (players[i], players[j]);
            var path = PairPath(dir, a, b);
            if (File.Exists(path) && JsonSerializer.Deserialize<PairResult>(File.ReadAllText(path)) is { } old && old.Settings == settings)
            {
                pairs.Add(old); reused++;
                report?.Invoke($"{a} contre {b} : déjà joué ({100 * old.ScoreA:0.0} %).");
                continue;
            }
            if (wanted is not null && !wanted(a, b)) continue;
            cancel.ThrowIfCancellationRequested();
            report?.Invoke($"{a} contre {b} : {games} duels…");
            var k = 0;
            var r = allVsAll
                ? Bench.Run(kb, factories[a], factories[b], games, seed, _ =>
                {
                    var (x, y) = matchups[k / 2];
                    return k++ % 2 == 0 ? (x, y) : (y, x);
                })
                : Bench.Run(kb, factories[a], factories[b], games, seed, _ => { var d = decks[k++]; return (d, d); });
            var res = new PairResult(a, b, r.WinsA, r.WinsB, r.Draws, r.Errors, r.Unfinished, Math.Round(r.Elapsed.TotalSeconds, 1), settings)
            {
                Cards = allVsAll ? ByCard(r, matchups) : null,
            };
            File.WriteAllText(path, JsonSerializer.Serialize(res, Json));
            pairs.Add(res); played++;
            report?.Invoke($"  {a} : {100 * res.ScoreA:0.0} % · erreurs {res.Errors} · non terminés {res.Unfinished} · {res.Seconds:0} s");
        }

        var result = Rank(players, pairs, bootstrap, seed) with { PairsPlayed = played, PairsReused = reused };
        File.WriteAllText(Path.Combine(dir, "classement.json"), JsonSerializer.Serialize(new
        {
            gameVersion = kb.GameVersion, seed, gamesPerPair = games, anchor = Anchor, anchorElo = AnchorElo,
            rows = result.Rows, pairs = result.Pairs, warnings = result.Warnings,
        }, Json));
        return result;
    }

    /// <summary>
    /// Score de A par carte (banc « tout contre tout ») : pour chaque face-à-face, le score de A sur ses 4 duels (A tient
    /// chacun des deux decks) est compté pour chaque carte présente dans l'un ou l'autre deck. La force des decks s'annule
    /// dans ces 4 duels : un écart à la moyenne de A indique que A joue (ou affronte) cette carte mieux ou moins bien que B.
    /// </summary>
    private static IReadOnlyList<CardScore> ByCard(BenchResult r, IReadOnlyList<(IReadOnlyList<DuelSlot> X, IReadOnlyList<DuelSlot> Y)> matchups)
    {
        var sum = new Dictionary<string, (int Games, double Won, double Sq)>(StringComparer.Ordinal);
        for (var m = 0; m < matchups.Count && 2 * m + 1 < r.PairByIndex.Count; m++)
        {
            if (r.PairByIndex[2 * m] is not { } s0 || r.PairByIndex[2 * m + 1] is not { } s1) continue;
            var q = (s0 + s1) / 2;
            foreach (var card in matchups[m].X.Concat(matchups[m].Y).Select(x => x.CardId).Distinct(StringComparer.Ordinal))
            {
                var (g, w, sq) = sum.GetValueOrDefault(card);
                sum[card] = (g + 4, w + 4 * q, sq + q * q);
            }
        }
        return sum.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x =>
        {
            var n = x.Value.Games / 4.0;
            var mean = x.Value.Won / x.Value.Games;
            var variance = n > 1 ? Math.Max(0, (x.Value.Sq - n * mean * mean) / (n - 1)) : 0.25;
            return new CardScore(x.Key, x.Value.Games, Math.Round(mean, 4)) { Spread = Math.Round(Math.Sqrt(variance), 4) };
        }).ToList();
    }

    /// <summary>Classement à partir des bilans : Elo (Bradley-Terry) et marges par rééchantillonnage des duels de chaque paire.</summary>
    public static RankingResult Rank(IReadOnlyList<string> players, IReadOnlyList<PairResult> pairs, int bootstrap = 200, ulong seed = 1)
    {
        var elo = FitElo(players, pairs);
        var rng = new Rng(seed * 31 + 5);
        var samples = players.ToDictionary(p => p, _ => new List<double>());
        for (var s = 0; s < bootstrap; s++)
        {
            var resampled = pairs.Select(p => Resample(p, rng)).ToList();
            var e = FitElo(players, resampled);
            foreach (var p in players) samples[p].Add(e[p]);
        }
        var rows = players.Select(p =>
        {
            var v = samples[p].Order().ToList();
            return v.Count == 0 ? new RatingRow(p, elo[p], elo[p], elo[p])
                : new RatingRow(p, Math.Round(elo[p], 1), Math.Round(v[(int)(0.025 * (v.Count - 1))], 1), Math.Round(v[(int)Math.Ceiling(0.975 * (v.Count - 1))], 1));
        }).OrderByDescending(r => r.Elo).ToList();
        var warnings = new List<string>();
        foreach (var p in pairs)
        {
            if (Math.Max(p.ScoreA, 1 - p.ScoreA) > Lopsided)
                warnings.Add($"{p.A} contre {p.B} : {100 * p.ScoreA:0.0} % — écart trop grand pour un Elo précis.");
            if (p.Errors > 0 || p.Unfinished > 0)
                warnings.Add($"{p.A} contre {p.B} : {p.Errors} erreur(s), {p.Unfinished} duel(s) non terminé(s).");
        }
        return new RankingResult(rows, pairs, warnings, 0, 0);
    }

    private static PairResult Resample(PairResult p, Rng rng)
    {
        int n = p.Counted, wa = 0, wb = 0, d = 0;
        if (n == 0) return p;
        double pa = (double)p.WinsA / n, pd = (double)p.Draws / n;
        for (var i = 0; i < n; i++)
        {
            var x = rng.NextDouble();
            if (x < pa) wa++; else if (x < pa + pd) d++; else wb++;
        }
        return p with { WinsA = wa, WinsB = wb, Draws = d };
    }

    /// <summary>
    /// Elo par le modèle de Bradley-Terry : P(A bat B) = 1 / (1 + 10^((Elo B − Elo A) / 400)), ajusté par maximum de
    /// vraisemblance (méthode « MM » de Hunter). Une égalité compte pour une demi-victoire de chaque côté. Chaque paire reçoit
    /// en plus <b>une égalité fictive</b> : sans elle, un joueur qui gagne tout aurait un Elo infini (effet négligeable à
    /// 400 duels par paire, sauf pour les écarts énormes, signalés par <see cref="Lopsided"/>). Repère : heuristique = 1 500
    /// (ou le premier joueur s'il n'y a pas d'heuristique). Les joueurs sans aucun duel reçoivent le repère.
    /// </summary>
    public static Dictionary<string, double> FitElo(IReadOnlyList<string> players, IReadOnlyList<PairResult> pairs)
    {
        var idx = players.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
        var n = players.Count;
        var wins = new double[n];
        var games = new double[n, n];
        foreach (var p in pairs)
        {
            if (!idx.TryGetValue(p.A, out var a) || !idx.TryGetValue(p.B, out var b)) continue;
            var count = p.Counted + 1.0;                  // + 1 égalité fictive
            wins[a] += p.WinsA + 0.5 * p.Draws + 0.5;
            wins[b] += p.WinsB + 0.5 * p.Draws + 0.5;
            games[a, b] += count; games[b, a] += count;
        }
        var strength = Enumerable.Repeat(1.0, n).ToArray();
        for (var iter = 0; iter < 10_000; iter++)
        {
            var change = 0.0;
            var next = new double[n];
            for (var i = 0; i < n; i++)
            {
                var denom = 0.0;
                for (var j = 0; j < n; j++) if (j != i && games[i, j] > 0) denom += games[i, j] / (strength[i] + strength[j]);
                next[i] = denom > 0 ? wins[i] / denom : strength[i];
            }
            // Normalisation (moyenne géométrique 1) : l'échelle est libre, seul le rapport compte.
            var g = Math.Exp(next.Where(v => v > 0).Select(v => Math.Log(v)).DefaultIfEmpty(0).Average());
            for (var i = 0; i < n; i++)
            {
                next[i] = next[i] > 0 ? next[i] / g : 1;
                change = Math.Max(change, Math.Abs(Math.Log(next[i] / strength[i])));
            }
            strength = next;
            if (change < 1e-10) break;
        }
        var anchor = idx.ContainsKey(Anchor) ? Anchor : players[0];
        var shift = AnchorElo - 400 * Math.Log10(strength[idx[anchor]]);
        return players.ToDictionary(p => p, p => 400 * Math.Log10(strength[idx[p]]) + shift);
    }

    /// <summary>Score d'un deck contre chaque deck de la méta, le même joueur jouant les deux camps (2 places × <paramref name="pairsPerOpponent"/>).</summary>
    public static (double Score, double Margin95, int Counted, int Errors, TimeSpan Elapsed) DeckVersusMeta(SimKnowledge kb,
        IReadOnlyList<DuelSlot> deck, IReadOnlyList<IReadOnlyList<DuelSlot>> meta, string player, int pairsPerOpponent, ulong seed)
    {
        var f = PlayerCatalog.Factory(player) ?? throw new ArgumentException($"Joueur inconnu : {player}.");
        double won = 0; int counted = 0, errors = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < meta.Count; i++)
        {
            var opponent = meta[i];
            var r = Bench.Run(kb, f, f, 2 * pairsPerOpponent, seed + (ulong)i * 1_000_003UL, _ => (deck, opponent));
            won += r.WinsA + 0.5 * r.Draws; counted += r.Counted; errors += r.Errors;
        }
        var score = counted == 0 ? 0 : won / counted;
        return (score, counted == 0 ? 1 : 1.96 * Math.Sqrt(score * (1 - score) / counted), counted, errors, watch.Elapsed);
    }
}
