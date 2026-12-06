using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Phase 18, lot B (D-102) : décrit un <b>coup possible</b> en chiffres, du point de vue du joueur qui le joue, pour la
/// politique apprise (« quel coup choisir »). Le réseau reçoit la position (<see cref="PositionEncoder"/>) et, pour chaque
/// coup permis, ces chiffres ; il donne une note à chaque coup.
/// <para>
/// Comme pour les cartes de la position, un coup est décrit par ses <b>caractéristiques</b> (ce que fait la capacité,
/// sur quelle carte, dans quel état) et pas par un identifiant : le réseau peut juger un coup qu'il a rarement vu.
/// Les familles d'effets (classes d'effet des capacités) et de Tox (types de statut) sont lues dans les données
/// (règle n° 9) : une nouvelle version de SPAM change donc la <see cref="Signature"/>.
/// </para>
/// <para>
/// Information cachée (🔒 Card.IsSmokeHidden, KI-030) : pour une cible adverse enfumée, l'emplacement, l'élément et les
/// résistances ne sont pas donnés (le joueur ne sait pas quelle carte est là) ; ses PV restent les vrais PV, comme dans
/// la position et la note actuelle (KI-030).
/// </para>
/// Les divisions (÷ 200 pour des dégâts…) ne sont que des mises à l'échelle pour l'apprentissage, pas des réglages du jeu.
/// </summary>
/// <summary>
/// Phase R4 (D-114) : notions de plus décrivant un coup (fournies par les moteurs : utilité d'un Tox pour le deck, menace de la
/// cible…). Une politique apprise avec des notions garde leur nom dans son empreinte.
/// </summary>
public interface IActionNotions
{
    /// <summary>Nom (entre dans l'empreinte du codage).</summary>
    string Name { get; }
    IReadOnlyList<string> Features { get; }
    /// <summary>Calcul commun à tous les coups d'une décision (le plan du joueur, par exemple).</summary>
    object Prepare(Duel duel, int me);
    /// <summary>Écrit les notions du coup (null = finir le tour) ; <paramref name="into"/> est déjà à zéro.</summary>
    void Write(object context, DuelAction? action, Span<float> into);
}

/// <summary>Notions connues par leur nom (les moteurs les inscrivent au chargement).</summary>
public static class ActionNotions
{
    private static readonly ConcurrentDictionary<string, Func<SimKnowledge, IActionNotions>> Factories = new(StringComparer.Ordinal);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SimKnowledge, ConcurrentDictionary<string, IActionNotions>> Made = new();

    public static void Register(string name, Func<SimKnowledge, IActionNotions> factory) => Factories[name] = factory;
    public static IReadOnlyCollection<string> Names => Factories.Keys.ToList();

    /// <summary>Notions de ce nom pour cette base (une seule par base).</summary>
    public static IActionNotions Create(string name, SimKnowledge kb) =>
        Made.GetValue(kb, _ => new(StringComparer.Ordinal)).GetOrAdd(name, n =>
            Factories.TryGetValue(n, out var f) ? f(kb) : throw new InvalidOperationException($"Notions inconnues : {n}."));
}

public sealed class ActionEncoder
{
    /// <summary>Version de la disposition : à augmenter à chaque changement (les politiques apprises deviennent incompatibles).</summary>
    public const int LayoutVersion = 1;
    public const int Slots = PositionEncoder.CardsPerSide;
    private static readonly ActionKind[] Kinds = [ActionKind.Cast, ActionKind.Buy, ActionKind.Reroll, ActionKind.Skip, ActionKind.Ban];
    private static readonly string[] Rarities = ["rarity-common", "rarity-rare", "rarity-epic", "rarity-legendary"];

    private readonly SimKnowledge _kb;
    private readonly Dictionary<string, int> _elementIndex;
    private readonly Dictionary<string, int> _effectIndex;
    private readonly Dictionary<string, int> _toxIndex;
    private readonly ConcurrentDictionary<AbilityDef, AbilityProfile> _profiles = new(ReferenceEqualityComparer.Instance);

    private readonly int _kind, _caster, _target, _ability, _tox, _toxCard, _toxReplaced, _shop, _notionStart, _neighbors;
    private readonly bool _free;
    /// <summary>Ordre libre (refonte, étape 6) : chiffres sur les voisines, à la fin du coup.</summary>
    private static readonly string[] NeighborNames =
        ["voisines.lanceur", "voisines.cible", "voisines.ciblePv", "voisines.cibleVoisineDuLanceur", "voisines.eclaboussure"];
    private readonly IActionNotions? _notions;

    /// <summary>Notions de plus (phase R4) ; null = codage d'origine.</summary>
    public IActionNotions? Notions => _notions;

    /// <summary>Éléments (mêmes que la position), familles d'effets et types de Tox, lus dans les données.</summary>
    public IReadOnlyList<string> Elements { get; }
    public IReadOnlyList<string> EffectClasses { get; }
    public IReadOnlyList<string> ToxTypes { get; }
    /// <summary>Nombre de chiffres d'un coup.</summary>
    public int Size { get; }
    public IReadOnlyList<string> FeatureNames { get; }
    /// <summary>Empreinte de la disposition (version, éléments, familles, taille).</summary>
    public string Signature { get; }

    public ActionEncoder(SimKnowledge kb, PositionEncoder? position = null, IActionNotions? notions = null)
    {
        _kb = kb;
        _notions = notions;
        position ??= new PositionEncoder(kb);
        Elements = position.Elements;
        _free = position.OrderFree;
        _elementIndex = Elements.Select((e, i) => (e, i)).ToDictionary(x => x.e, x => x.i, StringComparer.Ordinal);
        EffectClasses = kb.Abilities.Concat(kb.Talents).SelectMany(a => a.Actions)
            .Select(a => kb.Effect(a.Effect)?.Class).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        _effectIndex = EffectClasses.Select((e, i) => (e, i)).ToDictionary(x => x.e, x => x.i, StringComparer.Ordinal);
        ToxTypes = kb.AllTox.Select(t => t.StatusType).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        _toxIndex = ToxTypes.Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i, StringComparer.Ordinal);

        var names = new List<string>();
        _kind = names.Count; names.AddRange(Kinds.Select(k => "coup." + k)); names.Add("coup.finDuTour");
        _caster = names.Count; names.AddRange(CasterNames());
        _target = names.Count; names.AddRange(TargetNames());
        _ability = names.Count; names.AddRange(AbilityNames("capacite"));
        _tox = names.Count; names.AddRange(ToxNames());
        _toxCard = names.IndexOf("tox.carte.x1");
        _toxReplaced = names.IndexOf("emplacement.capacite");
        _shop = names.Count; names.AddRange(["boutique.prixRelance", "boutique.spamtonsApres"]);
        _notionStart = names.Count;
        if (notions is not null) names.AddRange(notions.Features.Select(f => "notion." + f));
        _neighbors = names.Count;
        if (_free) names.AddRange(NeighborNames);
        FeatureNames = names;
        Size = names.Count;
        var text = $"a{LayoutVersion}|{string.Join(',', Elements)}|{string.Join(',', EffectClasses)}|{string.Join(',', ToxTypes)}|{Size}"
                   + (notions is null ? "" : $"|n:{notions.Name}:{string.Join(',', notions.Features)}") + (_free ? "|libre" : "");
        Signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    private static IEnumerable<string> CasterNames()
    {
        for (var s = 1; s <= Slots; s++) yield return $"lanceur.x{s}";
        yield return "lanceur.sante"; yield return "lanceur.capacitesPretes";
    }

    private IEnumerable<string> TargetNames()
    {
        yield return "cible.aucune"; yield return "cible.alliee"; yield return "cible.adverse"; yield return "cible.soiMeme";
        for (var s = 1; s <= Slots; s++) yield return $"cible.x{s}";
        yield return "cible.cachee";
        yield return "cible.pv"; yield return "cible.pvMax"; yield return "cible.sante"; yield return "cible.manque";
        yield return "cible.bouclier"; yield return "cible.provocation"; yield return "cible.furtivite";
        yield return "cible.revenu"; yield return "cible.degatsParTour"; yield return "cible.capacitesPretes";
        foreach (var e in Elements) yield return "cible.element." + e;
        yield return "cible.resistanceAuCoup"; yield return "cible.degatsAttendus"; yield return "cible.peutMourir";
        yield return "cible.plusFaibleAdverse"; yield return "cible.plusBlesseeAlliee";
    }

    private IEnumerable<string> AbilityNames(string p)
    {
        yield return p + ".degats"; yield return p + ".degatsParTour"; yield return p + ".soin"; yield return p + ".amicale";
        yield return p + ".recharge"; yield return p + ".rate"; yield return p + ".critique"; yield return p + ".puissanceCrit";
        yield return p + ".actions"; yield return p + ".couts"; yield return p + ".enchainement"; yield return p + ".combo";
        yield return p + ".epuise"; yield return p + ".talent"; yield return p + ".renfort"; yield return p + ".activationsLimitees";
        yield return p + ".valeurs"; yield return p + ".active";
        foreach (var e in Elements) yield return $"{p}.degats.{e}";
        yield return p + ".elementHasard";
        foreach (var c in EffectClasses) yield return $"{p}.effet.{c}";
    }

    private IEnumerable<string> ToxNames()
    {
        foreach (var r in Rarities) yield return "tox." + r[7..];
        yield return "tox.autre"; yield return "tox.prix"; yield return "tox.valeur";
        foreach (var e in Elements) yield return "tox.element." + e;
        foreach (var t in ToxTypes) yield return "tox.type." + t;
        for (var s = 1; s <= Slots; s++) yield return $"tox.carte.x{s}";
        // Emplacement retiré par un achat (carte pleine) ou visé par une capacité « choosesSlot » : capacité ou Tox.
        yield return "emplacement.capacite"; yield return "emplacement.tox";
        yield return "emplacement.rarete";
        yield return "emplacement.degats"; yield return "emplacement.degatsParTour"; yield return "emplacement.soin";
        yield return "emplacement.recharge"; yield return "emplacement.renfort"; yield return "emplacement.amicale";
        yield return "emplacement.active"; yield return "emplacement.valeurs"; yield return "emplacement.talent";
        foreach (var e in Elements) yield return "emplacement.element." + e;
        foreach (var t in ToxTypes) yield return "emplacement.type." + t;
    }

    /// <summary>
    /// « Finir le tour » (lot C) : ce n'est pas une action du moteur (<see cref="Duel.EndTurn"/>), mais c'est un choix du
    /// joueur à chaque décision ; il est décrit par son seul genre et les Spamtons gardés.
    /// </summary>
    public void EncodeEndTurn(Duel duel, int me, Span<float> into, object? context = null)
    {
        if (into.Length < Size) throw new ArgumentException($"Il faut {Size} chiffres.", nameof(into));
        var x = into[..Size];
        x.Clear();
        x[_kind + Kinds.Length] = 1;
        x[_shop + 1] = duel.Players[me].Spamtons / 50f;
        _notions?.Write(context ?? _notions.Prepare(duel, me), null, x[_notionStart..]);
    }

    /// <summary>Calcul commun à tous les coups d'une décision (null sans notions), à passer à chaque codage de la décision.</summary>
    public object? Begin(Duel duel, int me) => _notions?.Prepare(duel, me);

    /// <summary>Nouveau tableau de <see cref="Size"/> chiffres.</summary>
    public float[] Encode(Duel duel, int me, DuelAction action)
    {
        var x = new float[Size];
        Encode(duel, me, action, x);
        return x;
    }

    /// <summary>Écrit le coup dans <paramref name="into"/> (au moins <see cref="Size"/> chiffres ; tout est réécrit).</summary>
    public void Encode(Duel duel, int me, DuelAction action, Span<float> into, object? context = null)
    {
        if (into.Length < Size) throw new ArgumentException($"Il faut {Size} chiffres.", nameof(into));
        var x = into[..Size];
        x.Clear();
        x[_kind + Array.IndexOf(Kinds, action.Kind)] = 1;
        var p = duel.Players[me];
        switch (action.Kind)
        {
            case ActionKind.Cast: EncodeCast(duel, me, action.Cast!, x); break;
            case ActionKind.Buy:
                EncodeTox(action.Item!, x);
                if (action.Card is { } card)
                {
                    if (Place(duel, card) is >= 1 and <= Slots and var ps) x[_toxCard + ps - 1] = 1;
                    EncodeReplaced(card, action.Origin, x);
                }
                x[_shop + 1] = (p.Spamtons - action.Item!.Cost) / 50f;
                break;
            case ActionKind.Ban: EncodeTox(action.Item!, x); break;
            case ActionKind.Reroll:
                x[_shop] = duel.RerollPrice(p) / 50f;
                x[_shop + 1] = (p.Spamtons - duel.RerollPrice(p)) / 50f;
                break;
            case ActionKind.Skip: x[_shop + 1] = p.Spamtons / 50f; break;
        }
        _notions?.Write(context ?? _notions.Prepare(duel, me), action, x[_notionStart..]);
    }

    private void EncodeCast(Duel duel, int me, CastOption cast, Span<float> x)
    {
        var caster = cast.Card;
        if (Place(duel, caster) is >= 1 and <= Slots and var cs) x[_caster + cs - 1] = 1;
        x[_caster + Slots] = caster.HpMax > 0 ? Math.Clamp(caster.Hp / (float)caster.HpMax, 0, 1) : 0;
        x[_caster + Slots + 1] = ReadyCount(caster);

        var profile = Profile(cast.Ability.Def);
        WriteProfile(profile, cast.Ability, x.Slice(_ability, AbilitySize));
        if (cast.Target is { } slotTarget) EncodeReplaced(slotTarget, cast.Origin, x);

        var t = _target;
        if (cast.Target is not { } target) { x[t] = 1; return; }
        var ally = target.Owner == caster.Owner;
        x[t + 1] = ally ? 1 : 0;
        x[t + 2] = ally ? 0 : 1;
        x[t + 3] = ReferenceEquals(target, caster) ? 1 : 0;
        var hidden = !ally && target.IsSmokeHidden;
        if (!hidden && Place(duel, target) is >= 1 and <= Slots and var ts) x[t + 4 + ts - 1] = 1;
        if (_free) WriteNeighbors(duel, caster, target, ally, hidden, x);
        var j = t + 4 + Slots;
        x[j++] = hidden ? 1 : 0;
        x[j++] = target.Hp / 1000f;
        x[j++] = target.HpMax / 1000f;
        x[j++] = target.HpMax > 0 ? Math.Clamp(target.Hp / (float)target.HpMax, 0, 1) : 0;
        x[j++] = Math.Max(0, target.HpMax - target.Hp) / 1000f;
        float shield = 0; bool taunt = false, stealth = false;
        foreach (var st in target.Statuses)
        {
            if (st.Kind == StatusKind.Shield) shield += st.Value;
            else if (st.Kind == StatusKind.Taunt) taunt = true;
            else if (st.Kind == StatusKind.Stealth) stealth = true;
        }
        x[j++] = shield / 100f;
        x[j++] = taunt ? 1 : 0;
        x[j++] = stealth ? 1 : 0;
        x[j++] = target.Income / 10f;
        float dpt = 0;
        foreach (var a in target.Abilities) if (a.Def.IsActive) dpt += (float)Evaluator.DamagePerTurn(_kb, a.Def);
        x[j++] = dpt / 100f;
        x[j++] = ReadyCount(target);
        if (!hidden && _elementIndex.TryGetValue(target.Element, out var el)) x[j + el] = 1;
        j += Elements.Count;

        // Résistance de la cible aux éléments des dégâts du coup (moyenne pondérée), dégâts attendus, mort possible.
        float resistance = 0, expected = 0;
        if (profile.Damage > 0)
        {
            foreach (var (de, v) in profile.ByElement)
            {
                var r = hidden ? 0 : target.Resistances.GetValueOrDefault(Elements[de]);
                resistance += r * v / profile.ElementDamageTotal;
                expected += v * (1 - r / 100f);
            }
            expected += Math.Max(0, profile.Damage - profile.ElementDamageTotal);   // élément tiré au hasard : sans résistance
            expected += (float)cast.Ability.BaseDamageBonus;
        }
        x[j++] = resistance / 100f;
        x[j++] = expected / 200f;
        x[j++] = !ally && expected > 0 && expected >= target.Hp + shield ? 1 : 0;
        x[j++] = !ally && IsWeakest(duel, target) ? 1 : 0;
        x[j++] = ally && IsMostHurt(duel, target) ? 1 : 0;
    }

    /// <summary>Place d'une carte : sa case (codage d'origine) ou, en ordre libre, son rang parmi les cartes de son camp.</summary>
    private int Place(Duel duel, CardState c) => _free ? PositionEncoder.RankOf(duel.Players[c.Owner], c) : c.Slot;

    /// <summary>
    /// Ordre libre : ce que la place change vraiment (🔒 voisines x ± 1 : éclaboussures AoE, effets aux voisines). Pour une
    /// cible adverse enfumée, sa place est inconnue : ses voisines ne sont pas données.
    /// </summary>
    private void WriteNeighbors(Duel duel, CardState caster, CardState target, bool ally, bool hidden, Span<float> x)
    {
        static (int Count, int Hp) Around(PlayerState p, CardState c)
        {
            int n = 0, hp = 0;
            foreach (var o in p.Board)
                if (o.IsAlive && !ReferenceEquals(o, c) && Math.Abs(o.Slot - c.Slot) == 1) { n++; hp += o.Hp; }
            return (n, hp);
        }
        var j = _neighbors;
        x[j] = Around(duel.Players[caster.Owner], caster).Count / 2f;
        if (hidden) return;
        var (count, hp) = Around(duel.Players[target.Owner], target);
        x[j + 1] = count / 2f;
        x[j + 2] = hp / 1000f;
        x[j + 3] = ally && Math.Abs(target.Slot - caster.Slot) == 1 ? 1 : 0;
        x[j + 4] = caster.HasTox("Aoe") ? count / 2f : 0;
    }

    private int AbilitySize => 18 + Elements.Count + 1 + EffectClasses.Count;

    private void WriteProfile(AbilityProfile a, AbilityState? state, Span<float> x)
    {
        var j = 0;
        x[j++] = a.Damage / 200f;
        x[j++] = a.DamagePerTurn / 100f;
        x[j++] = a.Heal / 200f;
        x[j++] = a.Friendly ? 1 : 0;
        x[j++] = a.Def.Cooldown / 10f;
        x[j++] = (float)Math.Clamp(a.Def.ChanceOfMiss + (state?.BonusMiss ?? 0), 0, 100) / 100f;
        x[j++] = (float)Math.Clamp(a.Def.ChanceOfCrit + (state?.BonusCrit ?? 0), 0, 100) / 100f;
        x[j++] = (float)(a.Def.CritDamageRatio + (state?.BonusCritRatio ?? 0)) / 4f;
        x[j++] = a.Def.Actions.Count / 5f;
        x[j++] = a.Def.Costs.Count;
        x[j++] = a.Def.ChainAbilities.Count > 0 ? 1 : 0;
        x[j++] = a.Def.ComboAbilities.Count > 0 ? 1 : 0;
        x[j++] = a.Def.Exhaust ? 1 : 0;
        x[j++] = a.Def.IsTalent ? 1 : 0;
        x[j++] = a.Buff / 50f;
        x[j++] = state?.ActivationsLeft is { } left ? Math.Min(left, 5) / 5f : 0;
        x[j++] = a.Values / 100f;
        x[j++] = a.Def.IsActive ? 1 : 0;
        foreach (var (de, v) in a.ByElement) x[j + de] = v / 100f;
        j += Elements.Count;
        x[j++] = a.RandomElement ? 1 : 0;
        foreach (var c in a.Classes) x[j + c] = 1;
    }

    private void EncodeTox(ToxDef item, Span<float> x)
    {
        var j = _tox;
        var r = Array.IndexOf(Rarities, item.Rarity);
        x[j + (r < 0 ? Rarities.Length : r)] = 1;
        j += Rarities.Length + 1;
        x[j++] = item.Cost / 50f;
        x[j++] = (float)item.Value / 100f;
        if (item.Element is { } e && _elementIndex.TryGetValue(e, out var el)) x[j + el] = 1;
        j += Elements.Count;
        if (_toxIndex.TryGetValue(item.StatusType, out var ti)) x[j + ti] = 1;
    }

    /// <summary>
    /// Emplacement d'une carte (« A:capacité » ou « T:n° de Tox ») : celui qu'un achat retire d'une carte pleine, ou celui
    /// que vise une capacité « choosesSlot ». Pour une cible adverse enfumée, l'emplacement reste décrit : le jeu le montre
    /// au moment du choix 🟡 (comme la note actuelle, qui voit les vraies capacités).
    /// </summary>
    private void EncodeReplaced(CardState card, string? origin, Span<float> x)
    {
        if (origin is null) return;
        var j = _toxReplaced;
        if (origin.StartsWith("A:", StringComparison.Ordinal))
        {
            x[j] = 1;
            var id = origin[2..];
            if (card.Abilities.FirstOrDefault(s => s.Def.Id == id) is { } a)
            {
                var pr = Profile(a.Def);
                x[j + 3] = pr.Damage / 200f;
                x[j + 4] = pr.DamagePerTurn / 100f;
                x[j + 5] = pr.Heal / 200f;
                x[j + 6] = a.Def.Cooldown / 10f;
                x[j + 7] = pr.Buff / 50f;
                x[j + 8] = pr.Friendly ? 1 : 0;
                x[j + 9] = a.Def.IsActive ? 1 : 0;
                x[j + 10] = pr.Values / 100f;
                x[j + 11] = a.Def.IsTalent ? 1 : 0;
                // Élément : dégâts d'un lancer par élément (sinon l'élément de la capacité).
                if (pr.ByElement.Length > 0) foreach (var (de, v) in pr.ByElement) x[j + 12 + de] = v / 100f;
                else if (a.Def.Element is { } ae && _elementIndex.TryGetValue(ae, out var aei)) x[j + 12 + aei] = 1;
            }
        }
        else if (origin.StartsWith("T:", StringComparison.Ordinal) && int.TryParse(origin.AsSpan(2), out var k) && k >= 0 && k < card.Toxes.Count)
        {
            x[j + 1] = 1;
            var old = card.Toxes[k].Def;
            var r = Array.IndexOf(Rarities, old.Rarity);
            x[j + 2] = (r + 1) / (float)Rarities.Length;
            x[j + 10] = (float)old.Value / 100f;
            if (old.Element is { } te && _elementIndex.TryGetValue(te, out var tei)) x[j + 12 + tei] = 1;
            if (_toxIndex.TryGetValue(old.StatusType, out var oti)) x[j + 12 + Elements.Count + oti] = 1;
        }
    }

    private static float ReadyCount(CardState c)
    {
        var n = 0;
        foreach (var a in c.Abilities) if (a.Def.IsActive && a.CurrentCooldown <= 0 && a.ActivationsLeft is not 0) n++;
        return n / 3f;
    }

    private static bool IsWeakest(Duel duel, CardState target)
    {
        foreach (var c in duel.Players[target.Owner].Board)
            if (c.IsAlive && !ReferenceEquals(c, target) && !(c.IsSmokeHidden) && c.Hp < target.Hp) return false;
        return true;
    }

    private static bool IsMostHurt(Duel duel, CardState target)
    {
        var missing = target.HpMax - target.Hp;
        if (missing <= 0) return false;
        foreach (var c in duel.Players[target.Owner].Board)
            if (c.IsAlive && !ReferenceEquals(c, target) && c.HpMax - c.Hp > missing) return false;
        return true;
    }

    private sealed record AbilityProfile(AbilityDef Def, float Damage, float DamagePerTurn, float Heal, bool Friendly, float Buff,
        (int Element, float Value)[] ByElement, float ElementDamageTotal, bool RandomElement, int[] Classes, float Values);

    private AbilityProfile Profile(AbilityDef def) => _profiles.GetOrAdd(def, d =>
    {
        float damage = 0, heal = 0, values = 0;
        var classes = new SortedSet<int>();
        var random = false;
        var perElement = new float[Elements.Count];
        foreach (var a in d.Actions)
        {
            var cls = _kb.Effect(a.Effect)?.Class;
            if (cls is null) continue;
            if (_effectIndex.TryGetValue(cls, out var ci)) classes.Add(ci);
            var mean = (float)(a.Min + a.Max) / 2;
            values += Math.Abs(mean);
            if (cls.Contains("Damage", StringComparison.Ordinal))
            {
                damage += mean;
                // Dégâts d'un lancer par élément (élément de l'action, sinon de la capacité ; aucun = tiré au hasard).
                if ((a.Element ?? d.Element) is { } e && _elementIndex.TryGetValue(e, out var ei)) perElement[ei] += mean;
                else random = true;
            }
            else if (cls.Contains("Heal", StringComparison.Ordinal)) heal += mean;
        }
        var byElement = perElement.Select((v, i) => (i, v)).Where(b => b.v > 0).ToArray();
        var total = byElement.Sum(b => b.v);
        return new AbilityProfile(d, damage, (float)Evaluator.DamagePerTurn(_kb, d), heal, RuleDecider.IsFriendly(_kb, d),
            (float)FastPlayer.BuffValue(_kb, d), byElement, total, random, classes.ToArray(), values);
    });
}
