using System.Runtime.CompilerServices;
using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;

namespace SpamDrafter.Engines.Planning;

/// <summary>
/// Phase R4 (D-114) : les notions des étages 1 et 2 (fiches R2, plan R3) données en entrée à l'intuition, en plus des anciennes
/// entrées. Le réseau apprend seul quand et combien s'en servir ; rien n'est écrit pour une carte (D-108).
/// Les divisions ne sont que des mises à l'échelle pour l'apprentissage.
/// </summary>
public sealed class PlanNotions : IActionNotions
{
    public const string Id = "plan-r4";

    public string Name => Id;

    public IReadOnlyList<string> Features { get; } =
    [
        // tout coup : où en est la partie selon le plan
        "plan.toursPourGagner", "plan.toursPourPerdre", "plan.avance",
        // achat (et bannissement) : utilité du Tox pour le deck
        "achat.utilite", "achat.inutile", "achat.nuisible", "achat.retire", "achat.gain", "achat.porteurValeur", "achat.porteurVictoire",
        "tox.utiliteMax", "tox.inutilePourTous",
        // lancer : cible et lanceur dans le plan
        "cible.rang", "cible.premiere", "cible.menace", "cible.cachee", "lanceur.victoire", "lanceur.partDesDegats", "lancer.frappe",
    ];

    public object Prepare(Duel duel, int me) => GamePlan.Of(duel, me);

    public void Write(object context, DuelAction? action, Span<float> x)
    {
        var plan = (GamePlan)context;
        var j = 0;
        x[j++] = Turns(plan.TurnsToWin);
        x[j++] = Turns(plan.TurnsToLose);
        x[j++] = double.IsInfinity(plan.TurnsToWin) ? -1 : double.IsInfinity(plan.TurnsToLose) ? 1
            : (float)Math.Clamp((plan.TurnsToLose - plan.TurnsToWin) / 10, -1, 1);
        switch (action)
        {
            case { Kind: ActionKind.Buy, Item: { } tox, Card: { } holder }:
            {
                var pv = plan.Purchase(holder, tox, action.Origin);
                x[j] = pv.Fit.Useful == false ? 0 : (float)pv.Fit.Score;
                x[j + 1] = pv.Fit.Useful == false ? 1 : 0;
                x[j + 2] = pv.Fit.Harmful ? 1 : 0;
                x[j + 3] = (float)pv.Removed;
                x[j + 4] = (float)pv.Gain;
                var i = plan.Allies.Select(a => a.Card).ToList().IndexOf(holder);
                if (i >= 0)
                {
                    x[j + 5] = (float)ToxProfiles.Worth(plan.Team, plan.Team[i]);
                    x[j + 6] = plan.Allies[i].Carrier ? 1 : 0;
                }
                WriteBest(plan, tox, x[(j + 7)..]);
                break;
            }
            case { Kind: ActionKind.Ban, Item: { } banned }:
                WriteBest(plan, banned, x[(j + 7)..]);
                break;
            case { Kind: ActionKind.Cast, Cast: { } cast }:
            {
                var k = j + 9;
                if (cast.Target is { } t && t.Owner != plan.Me)
                {
                    x[k] = (float)plan.PriorityShare(t);
                    var e = plan.Enemy(t);
                    x[k + 1] = e is { Rank: 1 } ? 1 : 0;
                    var maxThreat = plan.Enemies.Count == 0 ? 0 : plan.Enemies.Max(z => z.Threat);
                    x[k + 2] = e is not null && maxThreat > 0 ? (float)(e.Threat / maxThreat) : 0;
                    x[k + 3] = t.IsSmokeHidden ? 1 : 0;
                }
                var me = plan.Allies.FirstOrDefault(a => ReferenceEquals(a.Card, cast.Card));
                if (me is not null)
                {
                    x[k + 4] = me.Carrier ? 1 : 0;
                    x[k + 5] = plan.TeamKillPower > 0 ? (float)(me.KillPower / plan.TeamKillPower) : 0;
                }
                break;
            }
        }
        if (action is { Kind: ActionKind.Cast, Cast: { } c } && Hits(c)) x[j + 15] = 1;
    }

    private bool Hits(CastOption c) => _kb is { } kb && CommonSense.Damages(kb, c.Ability.Def);

    private readonly SimKnowledge? _kb;
    public PlanNotions(SimKnowledge kb) { _kb = kb; }

    /// <summary>Meilleure utilité de ce Tox sur une de mes cartes, et « inutile pour toutes ».</summary>
    private static void WriteBest(GamePlan plan, ToxDef tox, Span<float> x)
    {
        double best = 0;
        var anyUseful = false;
        foreach (var a in plan.Allies)
        {
            var fit = plan.Purchase(a.Card, tox, null).Fit;
            if (fit.Useful == false || fit.Harmful) continue;
            anyUseful = true;
            best = Math.Max(best, fit.Score);
        }
        x[0] = (float)best;
        x[1] = anyUseful ? 0 : 1;
    }

    private static float Turns(double t) => double.IsInfinity(t) ? 1 : (float)Math.Min(t, 30) / 30f;

    /// <summary>Inscrit les notions au chargement des moteurs (une politique apprise avec elles peut alors être lue).</summary>
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register() => ActionNotions.Register(Id, kb => new PlanNotions(kb));
#pragma warning restore CA2255
}
