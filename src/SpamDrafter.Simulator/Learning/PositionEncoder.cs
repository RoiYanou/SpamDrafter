using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Phase 17, lot A : décrit une position du duel en chiffres, du point de vue d'un joueur, pour la note de position apprise.
/// <para>
/// Ordre : partie générale, puis mon camp, puis le camp adverse ; dans chaque camp, les ressources du joueur puis ses
/// cartes des emplacements x = 1 à 4. Les cartes sont décrites par leurs <b>caractéristiques</b> (PV, élément, dégâts par
/// tour, statuts, Tox…) et non par leur identifiant : le réseau peut ainsi juger une carte qu'il a rarement vue.
/// </para>
/// <para>
/// Information cachée (🔒 Card.IsSmokeHidden, KI-030) : le joueur ne sait pas quelle carte adverse enfumée est à quel
/// emplacement ; les cartes adverses cachées sont donc rangées entre elles dans l'ordre du deck, pas dans l'ordre réel.
/// Comme la note actuelle (KI-030), leurs PV restent les vrais PV.
/// </para>
/// Les éléments viennent des données (cartes, résistances, éléments tirés au hasard) : rien n'est codé en dur (règle n° 9).
/// Les divisions (÷ 1000 pour des PV…) ne sont que des mises à l'échelle pour l'apprentissage, pas des réglages du jeu.
/// </summary>
public sealed class PositionEncoder
{
    /// <summary>Version de la disposition des chiffres : à augmenter à chaque changement (les réseaux appris deviennent incompatibles).</summary>
    public const int LayoutVersion = 1;
    public const int CardsPerSide = 4;

    private const int GlobalSize = 4;
    private static readonly string[] Rarities = ["rarity-common", "rarity-rare", "rarity-epic", "rarity-legendary"];

    private readonly SimKnowledge _kb;
    private readonly Dictionary<string, int> _elementIndex;
    private readonly ConcurrentDictionary<AbilityDef, AbilityInfo> _abilities = new(ReferenceEqualityComparer.Instance);

    /// <summary>Éléments connus (ordre alphabétique) : un chiffre par élément pour les niveaux, résistances et dégâts.</summary>
    public IReadOnlyList<string> Elements { get; }
    /// <summary>Nombre de chiffres décrivant une carte.</summary>
    public int CardSize { get; }
    /// <summary>Nombre de chiffres décrivant les ressources d'un joueur (sans ses cartes).</summary>
    public int PlayerSize { get; }
    /// <summary>Nombre de chiffres d'un camp (ressources + 4 cartes).</summary>
    public int SideSize { get; }
    /// <summary>Nombre total de chiffres d'une position.</summary>
    public int Size { get; }
    /// <summary>Nom de chaque chiffre (pour les contrôles et, plus tard, les explications de l'Analyseur).</summary>
    public IReadOnlyList<string> FeatureNames { get; }
    /// <summary>
    /// Empreinte de la disposition (version, éléments, taille) : un réseau appris avec une autre empreinte ne peut pas
    /// être utilisé avec ce codage.
    /// </summary>
    public string Signature { get; }
    /// <summary>
    /// Refonte, étape 6 : « ordre libre ». Les cartes d'un camp sont rangées <b>par carte</b> (identifiant) et non par case :
    /// la place d'une carte n'entre plus dans la position (ce qui dépend vraiment de la place, les voisines, est décrit coup
    /// par coup par <see cref="ActionEncoder"/>). Faux = codage d'origine (cartes par case).
    /// </summary>
    public bool OrderFree { get; }

    public PositionEncoder(SimKnowledge kb, bool orderFree = false)
    {
        _kb = kb;
        OrderFree = orderFree;
        var elements = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var c in kb.Cards)
        {
            if (!string.IsNullOrEmpty(c.Element)) elements.Add(c.Element);
            foreach (var r in c.Resistances.Keys) elements.Add(r);
        }
        foreach (var e in kb.Settings.RandomElements) elements.Add(e);
        Elements = elements.ToList();
        _elementIndex = Elements.Select((e, i) => (e, i)).ToDictionary(x => x.e, x => x.i, StringComparer.Ordinal);

        var names = new List<string> { "round", "overtime", "monTour", "jaiCommence" };
        var player = PlayerNames().ToList();
        var card = CardNames().ToList();
        PlayerSize = player.Count;
        CardSize = card.Count;
        SideSize = PlayerSize + CardsPerSide * CardSize;
        foreach (var side in new[] { "moi", "adv" })
        {
            names.AddRange(player.Select(n => $"{side}.{n}"));
            for (var s = 1; s <= CardsPerSide; s++) names.AddRange(card.Select(n => orderFree ? $"{side}.c{s}.{n}" : $"{side}.x{s}.{n}"));
        }
        FeatureNames = names;
        Size = names.Count;
        System.Diagnostics.Debug.Assert(Size == GlobalSize + 2 * SideSize);

        var text = $"v{LayoutVersion}|{string.Join(',', Elements)}|{Size}" + (orderFree ? "|libre" : "");
        Signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    private IEnumerable<string> PlayerNames()
    {
        yield return "spamtons"; yield return "chance"; yield return "elimines"; yield return "vivantes";
        yield return "pv"; yield return "revenu";
        foreach (var e in Elements) yield return "niveau." + e;
    }

    private IEnumerable<string> CardNames()
    {
        yield return "vivante"; yield return "pv"; yield return "pvMax"; yield return "sante"; yield return "revenu";
        foreach (var e in Elements) yield return "element." + e;
        foreach (var e in Elements) yield return "resistance." + e;
        yield return "bouclier"; yield return "poison";
        yield return "gel"; yield return "silence"; yield return "paralysie"; yield return "sommeil";
        yield return "provocation"; yield return "furtivite"; yield return "fumee"; yield return "revelee";
        yield return "camouflee"; yield return "epuisee";
        foreach (var r in Rarities) yield return "tox." + r[7..];
        yield return "tox.autre";
        yield return "talents"; yield return "statutsTalent";
        yield return "capacites"; yield return "pretes"; yield return "degatsParTour"; yield return "degatsPrets";
        yield return "rechargeMin"; yield return "bonusDegats"; yield return "bonusCritique"; yield return "bonusPuissanceCrit";
        yield return "ratioDegats"; yield return "soutiens"; yield return "soutiensPrets";
        foreach (var e in Elements) yield return "degats." + e;
    }

    /// <summary>Nouveau tableau de <see cref="Size"/> chiffres.</summary>
    public float[] Encode(Duel duel, int me)
    {
        var x = new float[Size];
        Encode(duel, me, x);
        return x;
    }

    /// <summary>Écrit la position dans <paramref name="into"/> (au moins <see cref="Size"/> chiffres ; tout est réécrit).</summary>
    public void Encode(Duel duel, int me, Span<float> into)
    {
        if (into.Length < Size) throw new ArgumentException($"Il faut {Size} chiffres.", nameof(into));
        var x = into[..Size];
        x.Clear();
        var s = _kb.Settings;
        x[0] = duel.Round / 20f;
        x[1] = Math.Max(0, duel.Round - s.TurnAfterOvertime) / 10f;
        x[2] = duel.CurrentPlayer == me ? 1 : 0;
        x[3] = duel.FirstPlayer == me ? 1 : 0;
        EncodeSide(duel, duel.Players[me], me, x.Slice(GlobalSize, SideSize));
        EncodeSide(duel, duel.Players[1 - me], me, x.Slice(GlobalSize + SideSize, SideSize));
    }

    private void EncodeSide(Duel duel, PlayerState p, int viewer, Span<float> x)
    {
        // Cartes rangées par emplacement ; une carte vivante passe avant une carte morte au même emplacement.
        Span<int> bySlot = stackalloc int[CardsPerSide];
        bySlot.Fill(-1);
        int alive = 0, hp = 0, income = 0;
        for (var i = 0; i < p.Board.Count; i++)
        {
            var c = p.Board[i];
            if (c.IsAlive) { alive++; hp += c.Hp; income += c.Income; }
            if (c.Slot < 1 || c.Slot > CardsPerSide) continue;
            ref var cur = ref bySlot[c.Slot - 1];
            if (cur == -1 || (!p.Board[cur].IsAlive && c.IsAlive)) cur = i;
        }

        if (OrderFree)
        {
            // Ordre libre : cartes vivantes rangées par carte (la place n'est plus visible, l'information cachée est donc gardée).
            bySlot.Fill(-1);
            var n = 0;
            foreach (var i in Ranked(p)) bySlot[n++] = i;
        }
        // Information cachée : les cartes adverses enfumées sont rangées entre elles dans l'ordre du deck (Uid).
        else if (p.Id != viewer)
        {
            Span<int> hiddenSlots = stackalloc int[CardsPerSide];
            var n = 0;
            for (var k = 0; k < CardsPerSide; k++)
                if (bySlot[k] >= 0 && p.Board[bySlot[k]].IsSmokeHidden && p.Board[bySlot[k]].IsAlive) hiddenSlots[n++] = k;
            if (n > 1)
            {
                var cards = new int[n];
                for (var k = 0; k < n; k++) cards[k] = bySlot[hiddenSlots[k]];
                Array.Sort(cards, (a, b) => string.CompareOrdinal(p.Board[a].Uid, p.Board[b].Uid));
                for (var k = 0; k < n; k++) bySlot[hiddenSlots[k]] = cards[k];
            }
        }

        var j = 0;
        x[j++] = p.Spamtons / 50f;
        x[j++] = (float)(p.Luck / 100);
        x[j++] = p.KillCount / (float)CardsPerSide;
        x[j++] = alive / (float)CardsPerSide;
        x[j++] = hp / 4000f;
        x[j++] = income / 20f;
        foreach (var (el, level) in p.ElementLevels)
            if (_elementIndex.TryGetValue(el, out var e)) x[j + e] = (float)(level / 10);
        j += Elements.Count;

        for (var k = 0; k < CardsPerSide; k++)
        {
            var block = x.Slice(PlayerSize + k * CardSize, CardSize);
            if (bySlot[k] >= 0 && p.Board[bySlot[k]].IsAlive) EncodeCard(duel, p.Board[bySlot[k]], block);
        }
    }

    /// <summary>Ordre libre : cartes vivantes du plateau (cases 1 à 4) rangées par identifiant de carte (puis Uid).</summary>
    internal static List<int> Ranked(PlayerState p)
    {
        var list = new List<int>(CardsPerSide);
        for (var i = 0; i < p.Board.Count; i++)
        {
            var c = p.Board[i];
            if (c.IsAlive && c.Slot >= 1 && c.Slot <= CardsPerSide) list.Add(i);
        }
        list.Sort((a, b) =>
        {
            var d = string.CompareOrdinal(p.Board[a].Def.Id, p.Board[b].Def.Id);
            return d != 0 ? d : string.CompareOrdinal(p.Board[a].Uid, p.Board[b].Uid);
        });
        if (list.Count > CardsPerSide) list.RemoveRange(CardsPerSide, list.Count - CardsPerSide);
        return list;
    }

    /// <summary>Ordre libre : rang (1 à 4) de la carte parmi les cartes vivantes de son camp ; 0 si elle n'y est pas.</summary>
    internal static int RankOf(PlayerState p, CardState c)
    {
        var r = Ranked(p);
        for (var k = 0; k < r.Count; k++) if (ReferenceEquals(p.Board[r[k]], c)) return k + 1;
        return 0;
    }

    private void EncodeCard(Duel duel, CardState c, Span<float> x)
    {
        var e = Elements.Count;
        var j = 0;
        x[j++] = 1;
        x[j++] = c.Hp / 1000f;
        x[j++] = c.HpMax / 1000f;
        x[j++] = c.HpMax > 0 ? Math.Clamp(c.Hp / (float)c.HpMax, 0, 1) : 0;
        x[j++] = c.Income / 10f;
        if (_elementIndex.TryGetValue(c.Element, out var el)) x[j + el] = 1;
        j += e;
        foreach (var (r, v) in c.Resistances)
            if (_elementIndex.TryGetValue(r, out var ri)) x[j + ri] = v / 100f;
        j += e;

        float shield = 0, poison = 0;
        bool frozen = false, silenced = false, paralysed = false, sleep = false, taunt = false, stealth = false, smoked = false, revealed = false;
        foreach (var st in c.Statuses)
        {
            switch (st.Kind)
            {
                case StatusKind.Shield: shield += st.Value; break;
                // Comme la note actuelle : poison restant ≈ valeur × tours restants (au plus les PV de la carte).
                case StatusKind.Poisoned: poison += st.Value * Math.Max(1, (st.Duration + 1) / 2); break;
                case StatusKind.Frozen: frozen = true; break;
                case StatusKind.Silenced: silenced = true; break;
                case StatusKind.Paralysed: paralysed = true; break;
                case StatusKind.Sleep: sleep = true; break;
                case StatusKind.Taunt: taunt = true; break;
                case StatusKind.Stealth: stealth = true; break;
                case StatusKind.Smoked: smoked = true; break;
                case StatusKind.Revealed: revealed = true; break;
            }
        }
        x[j++] = shield / 100f;
        x[j++] = Math.Min(poison, c.Hp) / 1000f;
        x[j++] = frozen ? 1 : 0;
        x[j++] = silenced ? 1 : 0;
        x[j++] = paralysed ? 1 : 0;
        x[j++] = sleep ? 1 : 0;
        x[j++] = taunt ? 1 : 0;
        x[j++] = stealth ? 1 : 0;
        x[j++] = smoked ? 1 : 0;
        x[j++] = revealed ? 1 : 0;
        x[j++] = c.IsCamouflaged ? 1 : 0;
        x[j++] = c.Exhausted ? 1 : 0;

        foreach (var t in c.Toxes)
        {
            var r = Array.IndexOf(Rarities, t.Def.Rarity);
            x[j + (r < 0 ? Rarities.Length : r)] += 1;
        }
        j += Rarities.Length + 1;
        x[j++] = c.Talents.Count;
        x[j++] = c.TalentStatuses.Count;

        int active = 0, ready = 0, support = 0, supportReady = 0;
        float dpt = 0, dmgReady = 0, minCd = 10, baseBonus = 0, crit = 0, critRatio = 0, ratio = 0;
        var dptStart = j + 11;
        foreach (var a in c.Abilities)
        {
            var info = Info(a.Def);
            baseBonus += (float)a.BaseDamageBonus;
            crit += (float)a.BonusCrit;
            critRatio += (float)a.BonusCritRatio;
            ratio += (float)(a.DamageRatio - 1);
            if (!a.Def.IsActive) continue;
            active++;
            dpt += info.DamagePerTurn;
            minCd = Math.Min(minCd, a.CurrentCooldown);
            var isReady = a.CurrentCooldown <= 0 && a.ActivationsLeft is not 0;
            if (isReady) { ready++; dmgReady += info.Damage; }
            if (info.Friendly) { support++; if (isReady) supportReady++; }
            foreach (var (de, v) in info.ByElement) x[dptStart + de] += v / 100f;
        }
        x[j++] = active;
        x[j++] = ready;
        x[j++] = dpt / 100f;
        x[j++] = dmgReady / 200f;
        x[j++] = active == 0 ? 0 : minCd / 5f;
        x[j++] = baseBonus / 50f;
        x[j++] = crit / 100f;
        x[j++] = critRatio;
        x[j++] = ratio;
        x[j++] = support;
        x[j++] = supportReady;
    }

    private sealed record AbilityInfo(float DamagePerTurn, float Damage, bool Friendly, (int Element, float Value)[] ByElement);

    private AbilityInfo Info(AbilityDef def) => _abilities.GetOrAdd(def, d =>
    {
        var damage = d.Actions.Where(a => _kb.Effect(a.Effect)?.Class is { } cls && cls.Contains("Damage")).Sum(a => (a.Min + a.Max) / 2);
        var byElement = Evaluator.ElementDamage(_kb, d)
            .Where(kv => _elementIndex.ContainsKey(kv.Key))
            .Select(kv => (_elementIndex[kv.Key], (float)kv.Value)).ToArray();
        return new AbilityInfo((float)Evaluator.DamagePerTurn(_kb, d), (float)damage, RuleDecider.IsFriendly(_kb, d), byElement);
    });
}
