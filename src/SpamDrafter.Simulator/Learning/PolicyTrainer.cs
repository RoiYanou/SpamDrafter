using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Simulator.Learning;

/// <summary>Réglages de l'apprentissage d'une politique (phase 18, lot C).</summary>
public sealed record PolicyTrainerSettings
{
    public IReadOnlyList<int> Hidden { get; init; } = [128, 64];
    public int Epochs { get; init; } = 10;
    /// <summary>Parties par pas d'apprentissage (toutes leurs décisions comptent dans le même pas).</summary>
    public int GamesPerStep { get; init; } = 16;
    public float LearningRate { get; init; } = 1e-3f;
    public float WeightDecay { get; init; } = 1e-4f;
    /// <summary>Part des parties gardées pour le contrôle (jamais apprises).</summary>
    public double ValidationShare { get; init; } = 0.1;
    public ulong Seed { get; init; } = 1;
    public int MaxThreads { get; init; } = 0;
    /// <summary>Parties lues pour régler la normalisation des entrées.</summary>
    public int NormalizationGames { get; init; } = 300;
    public string Origin { get; init; } = "";
    /// <summary>Politique de départ (itération experte) : ses couches et sa normalisation sont gardées, <see cref="Hidden"/> est ignoré.</summary>
    public PolicyNetwork? Start { get; init; }
    /// <summary>
    /// Si le journal dit ce que la recherche pense de chaque choix étudié, apprendre la politique améliorée par la recherche
    /// (<see cref="PolicyTarget.Improved"/>) ; sinon, ou si faux, imiter le coup choisi.
    /// </summary>
    public bool UseStudied { get; init; } = true;
    /// <summary>Force de l'avis de la recherche (e^(force × écart de chance de gagner)) ; 100 = la règle de décision du joueur guidé.</summary>
    public double Strength { get; init; } = 100;
    /// <summary>Prudence : suites fictives ajoutées à chaque choix étudié, à la chance moyenne.</summary>
    public double Doubt { get; init; } = 8;
    /// <summary>Avis de départ minimal d'un choix étudié (choix exploré que la politique croyait nul).</summary>
    public double MinPrior { get; init; } = 0.003;

    /// <summary>Cible d'une décision ; null si elle n'apprend rien (aucun vrai choix étudié).</summary>
    internal PolicyTarget? TargetFor(PolicyGame game, int number, Duel duel, IReadOnlyList<DuelAction> options, int chosen)
    {
        if (options.Count == 0) return null;                                    // seul choix : finir le tour
        if (!UseStudied || game.Studied is null) return PolicyTarget.Chosen(options.Count + 1, chosen == PolicyJournal.EndTurn ? options.Count : chosen);
        var studied = game.Studied[number];
        return studied.Count < 2 ? null : PolicyTarget.Improved(duel, options, studied, Strength, Doubt, MinPrior);
    }
    /// <summary>
    /// Parties de contrôle choisies par une règle fixe (au lieu d'un tirage) : indispensable quand une politique déjà entraînée
    /// repart sur des parties qu'elle a peut-être apprises, pour que les parties de contrôle restent jamais vues.
    /// </summary>
    public Func<PolicyGame, bool>? IsValidation { get; init; }
    /// <summary>Phase R4 : notions de plus en entrée d'une nouvelle politique (nom inscrit dans <see cref="ActionNotions"/>) ; null = aucune.</summary>
    public string? Notions { get; init; }
    /// <summary>
    /// Refonte, étape 6 : codage « ordre libre » (cartes rangées par carte, voisines décrites). Depuis une politique d'origine,
    /// le réseau est repris tel quel (case k → k-ième carte) et élargi des chiffres des voisines (poids nuls au départ).
    /// </summary>
    public bool OrderFree { get; init; }
}

/// <summary>Bilan d'un passage : erreur (entropie croisée), et sur les parties de contrôle, part des décisions où la
/// politique choisit le même coup que le joueur du journal (1er choix, ou parmi ses 3 premiers).</summary>
public sealed record PolicyEpoch(int Epoch, double TrainLoss, double ValidationLoss, double ValidationTop1, double ValidationTop3);

public sealed record PolicyTrainingResult(PolicyNetwork Policy, IReadOnlyList<PolicyEpoch> Epochs, int BestEpoch,
    int TrainGames, int ValidationGames, long TrainDecisions, long ValidationDecisions);

/// <summary>
/// Apprentissage d'une politique par imitation (phase 18, lot C, D-102) : pour chaque décision du journal, la politique
/// doit donner la meilleure note au coup que le joueur du journal (la recherche) a choisi. Erreur = entropie croisée du
/// softmax des notes de tous les coups possibles (plus « finir le tour »).
/// <para>
/// Les positions ne sont pas gardées en mémoire : chaque partie est <b>rejouée</b> à chaque passage
/// (<see cref="PolicyJournal.Replay"/>). Les décisions sans vrai choix (un seul coup possible) sont ignorées.
/// Le contrôle se fait sur des <b>parties</b> jamais apprises (pas seulement des décisions), et le meilleur passage est
/// gardé (contre l'apprentissage « par cœur »).
/// </para>
/// </summary>
public static class PolicyTrainer
{
    public static PolicyTrainingResult Train(SimKnowledge kb, IReadOnlyList<PolicyGame> games, PolicyTrainerSettings s,
        IProgress<PolicyEpoch>? progress = null, CancellationToken cancel = default)
    {
        if (games.Count < 2) throw new ArgumentException("Il faut au moins 2 parties.", nameof(games));
        PositionEncoder pos;
        ActionEncoder act;
        var widen = false;
        if (s.Start is { } start0)
        {
            (pos, act) = start0.EncodersFor(kb);      // les codages de la politique de départ (notions comprises)
            // Phase R4 : départ sans notions, notions demandées → même réseau, élargi (les nouvelles entrées partent à zéro).
            if (act.Notions is null && s.Notions is { } add) { act = new ActionEncoder(kb, pos, ActionNotions.Create(add, kb)); widen = true; }
            if (s.OrderFree && !pos.OrderFree) { pos = new PositionEncoder(kb, true); act = new ActionEncoder(kb, pos, act.Notions); widen = true; }
        }
        else
        {
            pos = new PositionEncoder(kb, s.OrderFree);
            act = new ActionEncoder(kb, pos, s.Notions is { } nn ? ActionNotions.Create(nn, kb) : null);
        }
        var rng = new Rng(s.Seed);

        List<PolicyGame> validation;
        PolicyGame[] train;
        if (s.IsValidation is { } rule)
        {
            validation = games.Where(rule).ToList();
            train = games.Where(g => !rule(g)).ToArray();
            if (validation.Count == 0 || train.Length == 0) throw new ArgumentException("Il faut des parties à apprendre et des parties de contrôle.", nameof(games));
        }
        else
        {
            var order = Enumerable.Range(0, games.Count).ToArray();
            Shuffle(order, rng);
            var nVal = Math.Clamp((int)Math.Round(games.Count * s.ValidationShare), 1, games.Count - 1);
            validation = order[..nVal].Select(i => games[i]).ToList();
            train = order[nVal..].Select(i => games[i]).ToArray();
        }

        ValueNetwork net;
        if (s.Start is { } from)
        {
            from.EncodersFor(kb);                     // refuse une politique d'une autre version de SPAM ou du programme
            if (widen)
            {
                net = Widen(from.Network, pos.Size + act.Size, PolicyNetwork.SignatureOf(pos, act), s.Origin);
                // Normalisation des seules nouvelles entrées (les anciennes gardent celle de la politique de départ).
                var fresh = new ValueNetwork(net.Layers, net.EncoderSignature);
                FitNormalization(kb, train.Take(s.NormalizationGames).ToList(), pos, act, fresh);
                for (var i = from.Network.Inputs; i < net.Inputs; i++) { net.Mean[i] = fresh.Mean[i]; net.InvStd[i] = fresh.InvStd[i]; }
            }
            else net = from.Network.Clone();
            net.Origin = s.Origin;
        }
        else
        {
            var layers = new List<int> { pos.Size + act.Size };
            layers.AddRange(s.Hidden);
            layers.Add(1);
            net = new ValueNetwork(layers, PolicyNetwork.SignatureOf(pos, act), s.Origin);
            FitNormalization(kb, train.Take(s.NormalizationGames).ToList(), pos, act, net);
            ValueTrainer.Initialize(net, rng);
        }

        var asTrainer = new TrainerSettings { LearningRate = s.LearningRate, WeightDecay = s.WeightDecay };
        var adam = new ValueTrainer.Adam(net);
        var grads = Enumerable.Range(0, s.GamesPerStep).Select(_ => new ValueTrainer.Gradient(net)).ToArray();
        var counts = new long[s.GamesPerStep];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = s.MaxThreads > 0 ? s.MaxThreads : -1, CancellationToken = cancel };

        var reports = new List<PolicyEpoch>();
        var best = net.Clone();
        var bestLoss = double.MaxValue;
        var bestEpoch = 0;
        long trainDecisions = 0, valDecisions = 0;
        var step = 0;
        if (s.Start is not null)
        {
            // Passage 0 : la politique de départ. Elle est gardée si aucun passage ne fait mieux qu'elle.
            var (loss0, top1Start, top3Start, n0) = Evaluate(kb, new PolicyNetwork(net), validation, parallel, s);
            valDecisions = n0;
            var first = new PolicyEpoch(0, 0, loss0, top1Start, top3Start);
            reports.Add(first);
            progress?.Report(first);
            bestLoss = loss0;
        }
        for (var epoch = 1; epoch <= s.Epochs; epoch++)
        {
            Shuffle(train, rng);
            double loss = 0;
            long decisions = 0;
            for (var start = 0; start < train.Length; start += s.GamesPerStep)
            {
                cancel.ThrowIfCancellationRequested();
                var count = Math.Min(s.GamesPerStep, train.Length - start);
                Parallel.For(0, count, parallel, c =>
                {
                    var g = grads[c];
                    g.Clear();
                    counts[c] = 0;
                    var work = new Work(net, pos, act);
                    var game = train[start + c];
                    PolicyJournal.ReplayNumbered(kb, game, (duel, options, chosen, number) =>
                    {
                        if (s.TargetFor(game, number, duel, options, chosen) is not { } target) return;
                        g.Loss += work.Backward(duel, options, target, g);
                        counts[c]++;
                    });
                });
                long n = 0;
                for (var c = 0; c < count; c++) n += counts[c];
                for (var c = 1; c < count; c++) grads[0].Add(grads[c]);
                if (n == 0) continue;
                loss += grads[0].Loss;
                decisions += n;
                adam.Step(net, grads[0], (int)Math.Min(n, int.MaxValue), asTrainer, ++step);
            }
            trainDecisions = decisions;
            var (vLoss, top1, top3, vn) = Evaluate(kb, new PolicyNetwork(net), validation, parallel, s);
            valDecisions = vn;
            var report = new PolicyEpoch(epoch, decisions == 0 ? 0 : loss / decisions, vLoss, top1, top3);
            reports.Add(report);
            progress?.Report(report);
            if (vLoss < bestLoss) { bestLoss = vLoss; bestEpoch = epoch; best = net.Clone(); }
        }
        return new PolicyTrainingResult(new PolicyNetwork(best), reports, bestEpoch, train.Length, validation.Count, trainDecisions, valDecisions);
    }

    /// <summary>Erreur et accord (1er choix, 3 premiers) de la politique avec les choix du journal.</summary>
    public static (double Loss, double Top1, double Top3, long Decisions) Evaluate(SimKnowledge kb, PolicyNetwork policy,
        IReadOnlyList<PolicyGame> games, ParallelOptions? parallel = null, PolicyTrainerSettings? settings = null)
    {
        settings ??= new PolicyTrainerSettings();
        var loss = new double[games.Count];
        var top1 = new long[games.Count];
        var top3 = new long[games.Count];
        var n = new long[games.Count];
        Parallel.For(0, games.Count, parallel ?? new ParallelOptions(), i =>
        {
            PolicyJournal.ReplayNumbered(kb, games[i], (duel, options, chosen, number) =>
            {
                if (settings.TargetFor(games[i], number, duel, options, chosen) is not { } target) return;
                var y = chosen == PolicyJournal.EndTurn ? options.Count : chosen;
                var scores = policy.Scores(duel, options);
                loss[i] += target.Loss(scores.Select(v => (double)v).ToArray(), new double[scores.Length], new double[target.Mass.Length]);
                var better = scores.Count(v => v > scores[y]);
                if (better == 0) top1[i]++;
                if (better < 3) top3[i]++;
                n[i]++;
            });
        });
        var total = n.Sum();
        return total == 0 ? (0, 0, 0, 0) : (loss.Sum() / total, top1.Sum() / (double)total, top3.Sum() / (double)total, total);
    }

    /// <summary>
    /// Part des décisions du journal où un autre joueur (par exemple l'heuristique) aurait choisi le même coup : repère pour
    /// juger l'accord de la politique. Le joueur ne modifie pas la partie (il essaie ses coups sur des copies).
    /// </summary>
    public static (double Agreement, long Decisions) Agreement(SimKnowledge kb, IReadOnlyList<PolicyGame> games,
        Func<ulong, Players.IDuelPlayer> player, ParallelOptions? parallel = null)
    {
        var same = new long[games.Count];
        var n = new long[games.Count];
        Parallel.For(0, games.Count, parallel ?? new ParallelOptions(), i =>
        {
            var p = player(games[i].Seed ^ 0x5DEECE66DUL);
            PolicyJournal.Replay(kb, games[i], (duel, options, chosen) =>
            {
                if (options.Count == 0) return;
                var c = p.Choose(duel, options);
                var k = c is null ? PolicyJournal.EndTurn : IndexOf(duel, options, c);
                if (k == chosen) same[i]++;
                n[i]++;
            });
        });
        var total = n.Sum();
        return (total == 0 ? 0 : same.Sum() / (double)total, total);
    }

    private static int IndexOf(Duel duel, IReadOnlyList<DuelAction> options, DuelAction c)
    {
        for (var i = 0; i < options.Count; i++) if (ReferenceEquals(options[i], c)) return i;
        var r = duel.RefOf(c);
        for (var i = 0; i < options.Count; i++) if (duel.RefOf(options[i]) == r) return i;
        return -99;
    }

    /// <summary>Moyenne et écart type de chaque entrée (positions et coups vus dans quelques parties).</summary>
    private static void FitNormalization(SimKnowledge kb, IReadOnlyList<PolicyGame> games, PositionEncoder pos, ActionEncoder act, ValueNetwork net)
    {
        var dim = net.Inputs;
        var p = pos.Size;
        var sum = new double[dim];
        var sq = new double[dim];
        long nPos = 0, nAct = 0;
        var x = new float[dim];
        foreach (var g in games)
            PolicyJournal.Replay(kb, g, (duel, options, _) =>
            {
                if (options.Count == 0) return;
                pos.Encode(duel, duel.CurrentPlayer, x.AsSpan(0, p));
                var context = act.Begin(duel, duel.CurrentPlayer);
                for (var k = 0; k < p; k++) { sum[k] += x[k]; sq[k] += (double)x[k] * x[k]; }
                nPos++;
                for (var o = 0; o <= options.Count; o++)
                {
                    if (o < options.Count) act.Encode(duel, duel.CurrentPlayer, options[o], x.AsSpan(p), context);
                    else act.EncodeEndTurn(duel, duel.CurrentPlayer, x.AsSpan(p), context);
                    for (var k = p; k < dim; k++) { sum[k] += x[k]; sq[k] += (double)x[k] * x[k]; }
                    nAct++;
                }
            });
        for (var k = 0; k < dim; k++)
        {
            var n = Math.Max(1, k < p ? nPos : nAct);
            var mean = sum[k] / n;
            var std = Math.Sqrt(Math.Max(0, sq[k] / n - mean * mean));
            net.Mean[k] = (float)mean;
            net.InvStd[k] = std < 1e-6 ? 0 : (float)(1 / std);
        }
    }

    /// <summary>
    /// Phase R4 : copie d'un réseau avec des entrées de plus à la fin (poids nuls) : il donne exactement les mêmes notes tant que
    /// l'apprentissage n'a pas donné de poids aux nouvelles entrées.
    /// </summary>
    internal static ValueNetwork Widen(ValueNetwork from, int inputs, string signature, string origin)
    {
        if (inputs < from.Inputs) throw new ArgumentException("Le nouveau réseau doit avoir au moins autant d'entrées.", nameof(inputs));
        var layers = from.Layers.ToArray();
        layers[0] = inputs;
        var net = new ValueNetwork(layers, signature, origin);
        var n0 = from.Inputs;
        Array.Copy(from.Mean, net.Mean, n0);
        Array.Copy(from.InvStd, net.InvStd, n0);
        for (var o = 0; o < layers[1]; o++)
            Array.Copy(from.Weights[0], o * n0, net.Weights[0], o * inputs, n0);
        Array.Copy(from.Biases[0], net.Biases[0], from.Biases[0].Length);
        for (var l = 1; l < from.Weights.Length; l++)
        {
            Array.Copy(from.Weights[l], net.Weights[l], from.Weights[l].Length);
            Array.Copy(from.Biases[l], net.Biases[l], from.Biases[l].Length);
        }
        return net;
    }

    private static void Shuffle<T>(T[] a, Rng rng)
    {
        for (var i = a.Length - 1; i > 0; i--)
        {
            var j = rng.Next(0, i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
    }

    /// <summary>Brouillons d'un fil de calcul : activations de chaque coup d'une décision.</summary>
    private sealed class Work(ValueNetwork net, PositionEncoder pos, ActionEncoder act)
    {
        private readonly List<float[][]> _acts = new();
        private readonly float[] _x = new float[net.Inputs];

        private float[][] Acts(int k)
        {
            while (_acts.Count <= k) _acts.Add(net.Layers.Select(n => new float[n]).ToArray());
            return _acts[k];
        }

        /// <summary>Calcule les notes de tous les coups, ajoute le gradient de l'entropie croisée, renvoie l'erreur.</summary>
        public double Backward(Duel duel, IReadOnlyList<DuelAction> options, PolicyTarget target, ValueTrainer.Gradient g)
        {
            var me = duel.CurrentPlayer;
            var p = pos.Size;
            var layers = net.Weights.Length;
            pos.Encode(duel, me, _x.AsSpan(0, p));
            var context = act.Begin(duel, me);
            var k = options.Count + 1;
            var z = new double[k];
            for (var o = 0; o < k; o++)
            {
                if (o < options.Count) act.Encode(duel, me, options[o], _x.AsSpan(p), context);
                else act.EncodeEndTurn(duel, me, _x.AsSpan(p), context);
                var a = Acts(o);
                net.Normalize(_x, a[0]);
                for (var l = 0; l < layers; l++)
                {
                    net.Forward(l, a[l], a[l + 1]);
                    if (l < layers - 1) ValueNetwork.Relu(a[l + 1]);
                }
                z[o] = a[layers][0];
            }
            var prob = new double[k];
            var totals = new double[target.Mass.Length];
            var loss = target.Loss(z, prob, totals);

            // Dérivée de l'erreur par rapport à la note de chaque coup : p − part du groupe × p / probabilité du groupe.
            for (var o = 0; o < k; o++)
            {
                var t = target.Group[o];
                var d = (float)(prob[o] - target.Mass[t] * prob[o] / Math.Max(1e-12, totals[t]));
                if (Math.Abs(d) < 1e-7f) continue;
                BackwardOne(Acts(o), d, g);
            }
            return loss;
        }

        private void BackwardOne(float[][] acts, float dz, ValueTrainer.Gradient g)
        {
            var n = net.Weights.Length;
            var delta = g.Deltas;
            delta[n][0] = dz;
            for (var l = n - 1; l >= 0; l--)
            {
                var input = acts[l];
                var dOut = delta[l + 1];
                var inSize = net.Layers[l];
                var gw = g.Weights[l];
                var gb = g.Biases[l];
                for (var o = 0; o < dOut.Length; o++)
                {
                    var d = dOut[o];
                    if (d == 0) continue;
                    gb[o] += d;
                    ValueNetwork.Axpy(d, input, gw.AsSpan(o * inSize, inSize));
                }
                if (l == 0) break;
                var dIn = delta[l];
                Array.Clear(dIn);
                var w = net.Weights[l];
                for (var o = 0; o < dOut.Length; o++)
                    if (dOut[o] != 0) ValueNetwork.Axpy(dOut[o], w.AsSpan(o * inSize, inSize), dIn);
                for (var i = 0; i < inSize; i++) if (input[i] <= 0) dIn[i] = 0;
            }
        }
    }
}
