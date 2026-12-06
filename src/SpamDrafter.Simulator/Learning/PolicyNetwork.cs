using System.Runtime.CompilerServices;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Politique apprise (phase 18, lot C, D-102) : une note pour chaque coup possible, « quel coup choisir ».
/// <para>
/// C'est un <see cref="ValueNetwork"/> dont l'entrée est la position (<see cref="PositionEncoder"/>, vue par le joueur qui
/// décide) suivie du coup (<see cref="ActionEncoder"/>) ; sa sortie est la note du coup. Les notes de tous les coups
/// possibles d'une décision (plus « finir le tour ») sont comparées entre elles (softmax) : seul leur écart compte.
/// </para>
/// Calcul : la part « position » de la 1ʳᵉ couche est faite une seule fois par décision, puis seule la part « coup » est
/// ajoutée pour chaque coup (même résultat que le calcul complet, plusieurs fois plus rapide).
/// </summary>
public sealed class PolicyNetwork
{
    private static readonly ConditionalWeakTable<SimKnowledge, System.Collections.Concurrent.ConcurrentDictionary<string, Encoders>> Cache = new();
    private sealed record Encoders(PositionEncoder Position, ActionEncoder Action, string Signature);

    public ValueNetwork Network { get; }

    public PolicyNetwork(ValueNetwork network) { Network = network; }

    public static PolicyNetwork Load(string path) => new(ValueNetwork.Load(path));
    public void Save(string path) => Network.Save(path);

    /// <summary>Empreinte attendue d'une politique pour ces codages (les deux empreintes réunies).</summary>
    public static string SignatureOf(PositionEncoder p, ActionEncoder a) => $"politique|{p.Signature}|{a.Signature}";

    /// <summary>Codages de cette base ; refuse une politique apprise avec d'autres codages (autre version de SPAM ou du programme).</summary>
    public (PositionEncoder Position, ActionEncoder Action) EncodersFor(SimKnowledge kb)
    {
        // Codage d'origine, ou avec des notions (phase R4) : celui dont l'empreinte est celle du réseau.
        var all = Cache.GetValue(kb, _ => new System.Collections.Concurrent.ConcurrentDictionary<string, Encoders>(StringComparer.Ordinal));
        // Clé : notions, puis « |libre » pour l'ordre libre (refonte, étape 6).
        Encoders Make(string notions, bool free) => all.GetOrAdd(notions + (free ? "|libre" : ""), _ =>
        {
            var p = new PositionEncoder(kb, free);
            var a = new ActionEncoder(kb, p, notions.Length == 0 ? null : ActionNotions.Create(notions, kb));
            return new Encoders(p, a, SignatureOf(p, a));
        });
        var e = Make("", false);
        foreach (var free in new[] { false, true })
        {
            if (e.Signature == Network.EncoderSignature) break;
            if (free && Make("", true) is var f && f.Signature == Network.EncoderSignature) { e = f; break; }
            foreach (var n in ActionNotions.Names)
                if (Make(n, free) is var m && m.Signature == Network.EncoderSignature) { e = m; break; }
        }
        if (e.Signature != Network.EncoderSignature || e.Position.Size + e.Action.Size != Network.Inputs)
            throw new InvalidOperationException(
                $"Cette politique a appris avec d'autres codages (empreinte {Network.EncoderSignature}, ici {e.Signature}) : " +
                "il faut une politique apprise sur cette version de SPAM et ce programme.");
        return (e.Position, e.Action);
    }

    /// <summary>
    /// Notes des coups possibles du joueur actif : une par action de <paramref name="options"/>, puis (dernière) celle de
    /// « finir le tour ».
    /// </summary>
    public float[] Scores(Duel duel, IReadOnlyList<DuelAction> options)
    {
        var (pos, act) = EncodersFor(duel.Knowledge);
        var net = Network;
        var me = duel.CurrentPlayer;
        var p = pos.Size;
        var n = net.Inputs;
        var x = new float[n];
        var norm = new float[n];
        pos.Encode(duel, me, x.AsSpan(0, p));
        var context = act.Begin(duel, me);
        net.Normalize(x, norm);                                      // la part « position » de norm est maintenant prête

        var h1 = net.Layers[1];
        var w0 = net.Weights[0];
        var posPart = new float[h1];
        for (var o = 0; o < h1; o++)
            posPart[o] = net.Biases[0][o] + ValueNetwork.Dot(w0.AsSpan(o * n, p), norm.AsSpan(0, p));

        var widest = net.Layers.Max();
        var a = new float[widest];
        var b = new float[widest];
        var scores = new float[options.Count + 1];
        for (var k = 0; k <= options.Count; k++)
        {
            if (k < options.Count) act.Encode(duel, me, options[k], x.AsSpan(p), context);
            else act.EncodeEndTurn(duel, me, x.AsSpan(p), context);
            net.NormalizeRange(x, norm, p, n);
            for (var o = 0; o < h1; o++)
                a[o] = posPart[o] + ValueNetwork.Dot(w0.AsSpan(o * n + p, n - p), norm.AsSpan(p, n - p));
            scores[k] = net.FinishFromFirstLayer(a, b);
        }
        return scores;
    }

    /// <summary>Numéro du meilleur coup selon la politique ; <c>options.Count</c> = finir le tour.</summary>
    public int Best(Duel duel, IReadOnlyList<DuelAction> options)
    {
        var s = Scores(duel, options);
        var best = 0;
        for (var k = 1; k < s.Length; k++) if (s[k] > s[best]) best = k;
        return best;
    }
}
