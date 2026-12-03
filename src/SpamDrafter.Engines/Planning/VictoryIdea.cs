using SpamDrafter.Engines.Profiles;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines.Planning;

/// <summary>Une carte du deck vue par l'idée de victoire : ses dégâts projetés et ce qu'elle fait pour les autres.</summary>
/// <param name="Early">Dégâts par tour projetés en début de partie (tours 1 à 3).</param>
/// <param name="Late">Dégâts par tour projetés en fin de partie (tours 8 à 10).</param>
/// <param name="Total">Dégâts projetés sur les 10 premiers tours.</param>
/// <param name="Jobs">Ce qu'elle fait pour son équipe ou contre l'adversaire, en phrases courtes.</param>
public sealed record IdeaCard(int Index, string Name, CardSheet Sheet, double Early, double Late, double Total, List<string> Jobs)
{
    /// <summary>🟡 Elle « scale » : ses dégâts de fin de partie valent au moins le double de ceux du début.</summary>
    public bool Scales => Early > 0 && Late >= 2 * Early;
}

/// <summary>
/// Étape 2 (plan P-034) : l'<b>idée de victoire</b> d'un deck, calculée avant la partie depuis les fiches des cartes (R2) et une
/// projection simple des 10 premiers tours. Rien n'est écrit pour une carte (D-108) : seulement des notions générales tirées des
/// données (dégâts, niveaux d'élément produits et utilisés, croissance à chaque utilisation, nombre de coups par attaque,
/// critique, recharges, Tox donnés).
/// <list type="bullet">
/// <item><b>Porteurs</b> (« carry ») : les cartes qui font l'essentiel des dégâts projetés sur 10 tours ; celle du début de partie
/// est signalée si ce n'est pas la même.</item>
/// <item><b>Rôles des autres cartes</b>, tournés vers les porteurs : moteur (niveaux qu'ils utilisent), soutien (dégâts de base,
/// critique : surtout pour la carte qui frappe le plus de coups), protection, accélération (recharges raccourcies), contrôle.</item>
/// <item><b>Faiblesses</b> du porteur et ce qui les couvre (PV max qui grandissent → dégâts en % des PV max → Immunité).</item>
/// <item><b>Tox clés</b> : ceux qui peuvent faire gagner, avec la raison chiffrée (Poison × nombre de coups, Multiplicateur sur un
/// porteur qui vit des niveaux…).</item>
/// </list>
/// </summary>
public sealed class VictoryIdea
{
    /// <summary>🔒 +10 % de dégâts par niveau de l'élément utilisé.</summary>
    public const double PerLevel = 0.1;
    /// <summary>🟡 Tours projetés.</summary>
    public const int Turns = 10;
    /// <summary>🟡 Éléments comptés pour un bonus « élément au hasard ».</summary>
    private static readonly string[] BaseElements = ["fire", "water", "earth", "nature", "shadow", "light"];

    public required IReadOnlyList<IdeaCard> Cards { get; init; }
    /// <summary>Porteurs, du plus fort au moins fort.</summary>
    public required IReadOnlyList<IdeaCard> Carriers { get; init; }
    /// <summary>Porteur du début de partie s'il n'est pas le porteur principal.</summary>
    public IdeaCard? EarlyCarrier { get; init; }
    public required IReadOnlyList<string> Weaknesses { get; init; }
    public required IReadOnlyList<string> KeyTox { get; init; }
    /// <summary>Sortes des Tox clés (StatusType), pour compter ceux que le Grand Joueur achète vraiment.</summary>
    public required IReadOnlySet<string> KeyToxTypes { get; init; }

    public static VictoryIdea Of(SimKnowledge kb, IReadOnlyList<DuelSlot> deck)
    {
        var team = deck.Select(d => CardSheet.Of(kb, d.CardId, d.TalentId)).ToList();
        var names = deck.Select(d => kb.CardName(kb.Card(d.CardId))).ToList();
        string El(string e) => e == "*" ? "élément au hasard" : SheetText.Element(kb, e);

        // Niveaux d'élément de l'équipe au tour t : production par tour × t, plus la hausse des bonus qui grandissent (× t²/2).
        var elements = BaseElements.Concat(team.SelectMany(s => s.LevelWeight.Keys.Concat(s.Generates.Keys))).Where(e => e != "*" && e != "poison").Distinct().ToList();
        double Gen(string el) => team.Sum(s => s.Generates.GetValueOrDefault(el) + s.Generates.GetValueOrDefault("*") / BaseElements.Length);
        double Grow(string el) => team.Sum(s => s.GenerationGrowth.GetValueOrDefault(el) + s.GenerationGrowth.GetValueOrDefault("*") / BaseElements.Length);
        double Level(string el, int t) => el == "*" ? elements.Average(e => Level(e, t)) : Gen(el) * t + Grow(el) * t * t / 2.0;
        var teamCrit = team.Sum(s => s.TeamCritPerTurn);

        // Accélération (temporalité) : recharges raccourcies par tour, données à la carte dont la force tient dans de longues
        // recharges. 🟡 Une recharge c devient c / (1 + accélération par tour).
        static double Tempo(CardSheet s) => s.GivesTempo + (s.Innate.Contains("Temporality") && s.HealPerTurn > 0 ? 1.0 / 4 : 0);
        var givers = Enumerable.Range(0, team.Count).Where(k => Tempo(team[k]) > 0).ToList();
        // Un moteur dont la production grandit à chaque utilisation passe avant tout : l'accélérer accélère toute l'équipe.
        var tempoTarget = Enumerable.Range(0, team.Count).Where(k => team[k].GenerationGrowth.Values.Sum() > 0 && !(givers.Count == 1 && givers[0] == k)).Cast<int?>().FirstOrDefault()
            ?? Enumerable.Range(0, team.Count).Where(k => team[k].PowerByCooldown.Count > 0 && !(givers.Count == 1 && givers[0] == k))
            .OrderByDescending(k => team[k].PowerByCooldown.Sum(kv => kv.Key * kv.Value)).Cast<int?>().FirstOrDefault();
        var tempo = givers.Sum(k => Tempo(team[k]));

        double Damage(CardSheet s, int t, double speed)
        {
            var spread = s.HitsAll ? CardSheet.BoardTargets : 1;
            var v = 0.0;
            foreach (var (el, d) in s.Damage)
            {
                if (el == "poison") { v += d; continue; }
                var scaled = Math.Min(d, s.LevelWeight.GetValueOrDefault(el) * spread);
                v += (d - scaled) + scaled * (1 + PerLevel * Level(el, t));
            }
            if (s.Hits) v += s.SelfDamageGrowth * t * spread;
            v += s.PercentHpDamage * (CardSheet.TypicalHp / 100 - 1);   // dégâts en % des PV max : comptés sur une carte typique
            var chance = Math.Clamp(s.CritChance + (s.SelfCritGrowth + teamCrit) * t, 0, 100);
            v = (v - s.Damage.GetValueOrDefault("poison")) * (1 + (s.CritRatio - 1) * chance / 100) + s.Damage.GetValueOrDefault("poison");
            v += CardSheet.TypicalHp * (s.DestroysPerTurn + s.HpCutPerTurn);
            // 🔒 Une capacité démarre à « recharge − 1 » : celles à longue recharge ne servent qu'à partir de ce tour.
            var all = s.PowerByCooldown.Values.Sum();
            if (all <= 0) return v;
            // Chaque capacité de recharge c sert à partir du tour c' = c / vitesse, et c / c' fois plus souvent.
            var ready = s.PowerByCooldown.Sum(kv =>
            {
                var fast = Math.Max(1, kv.Key / speed);
                return t >= fast ? kv.Value * kv.Key / fast : 0;
            });
            return v * ready / all;
        }

        var cards = team.Select((s, k) =>
        {
            var speed = tempoTarget == k ? 1 + tempo : 1;
            var per = Enumerable.Range(1, Turns).Select(t => Damage(s, t, speed)).ToList();
            return new IdeaCard(k, names[k], s, per.Take(3).Average(), per.Skip(Turns - 3).Average(), per.Sum(), []);
        }).ToList();

        var total = cards.Sum(c => c.Total);
        var carriers = new List<IdeaCard>();
        var acc = 0.0;
        foreach (var c in cards.Where(c => c.Total > 0).OrderByDescending(c => c.Total))
        {
            if (acc >= GamePlan.CarrierShare * total) break;
            carriers.Add(c);
            acc += c.Total;
        }
        var main = carriers.FirstOrDefault();
        var early = cards.Where(c => c.Early > 0).OrderByDescending(c => c.Early).FirstOrDefault();
        if (early is not null && main is not null && (early == main || early.Early < 1.3 * main.Early)) early = null;
        // Receveur des bonus par coup (dégâts de base, critique) : le porteur qui frappe le plus de coups.
        var receiver = carriers.Where(c => c.Sheet.Hits).OrderByDescending(c => c.Sheet.HitLines).ThenByDescending(c => c.Total).FirstOrDefault();
        var growers = carriers.Where(c => c.Sheet.SelfHpGrowth >= 15 || c.Sheet.SelfHpGain).ToList();
        var immunity = cards.Where(c => c.Sheet.GivesImmunity).ToList();

        foreach (var c in cards)
        {
            var s = c.Sheet;
            var jobs = c.Jobs;
            if (carriers.Contains(c))
            {
                var how = new List<string>();
                if (s.DestroysPerTurn > 0 || s.HpCutPerTurn > 0) how.Add("élimine ou ampute directement");
                if (s.HitsAll) how.Add("frappe tout le plateau");
                else if (s.Hits) how.Add(s.HitLines > 1 ? $"frappe une cible en {s.HitLines} coups" : "frappe une cible");
                if (s.CritChance >= 20) how.Add($"critique {s.CritChance:0} % × {s.CritRatio:0.#}");
                if (s.SelfDamageGrowth > 0) how.Add("ses dégâts de base grandissent à chaque attaque");
                if (s.SelfHpGrowth >= 15 || s.SelfHpGain) how.Add("ses PV max grandissent");
                if (s.SelfCritGrowth < 0) how.Add("perd du critique en critiquant");
                jobs.Add((c == main ? "porteur principal" : "porteur secondaire") + (c.Scales ? " qui grandit au fil des tours" : "")
                         + $" ({c.Early:0} → {c.Late:0} dégâts par tour)" + (how.Count > 0 ? " : " + string.Join(", ", how) : ""));
            }
            else if (c == early) jobs.Add($"porte les dégâts en début de partie ({c.Early:0} par tour, contre {main!.Early:0})");
            else if (c.Total > 0.12 * total) jobs.Add($"source de dégâts en plus ({c.Early:0} → {c.Late:0} par tour)");

            // Moteur : niveaux produits que les porteurs utilisent.
            var used = carriers.SelectMany(x => x.Sheet.LevelWeight.Keys).ToHashSet();
            var feeds = s.Generates.Where(kv => kv.Value > 0 && (used.Contains(kv.Key) || kv.Key == "*" || used.Contains("*"))).Select(kv => El(kv.Key)).ToList();
            if (feeds.Count > 0)
                jobs.Add($"moteur : niveaux {string.Join(", ", feeds)} pour les porteurs"
                         + (s.GenerationGrowth.Values.Sum() > 0 ? " ; sa production grandit à chaque utilisation" : "")
                         + (s.Generates.Values.Sum() >= 2 ? $" ({s.Generates.Values.Sum():0.#} par tour)" : ""));
            else if (s.Generates.Values.Sum() > 0) jobs.Add($"produit des niveaux {string.Join(", ", s.Generates.Keys.Select(El))} (peu utiles aux porteurs)");

            // Soutien : dégâts de base et critique donnés aux autres.
            var target = receiver is not null && receiver != c ? receiver : carriers.FirstOrDefault(x => x != c);
            var others = s.GivesBaseDamage - s.SelfBaseGiven;
            if (others > 0 && target is not null) jobs.Add($"soutien : dégâts de base en plus, surtout pour {target.Name} ({target.Sheet.HitLines} coup(s) par attaque)");
            if ((s.GivesCrit > 0 || s.TeamCritPerTurn > 0) && target is not null) jobs.Add($"soutien : chance de critique pour {target.Name}");
            if (s.GivesAccuracy > 0 && target is not null) jobs.Add($"soutien : précision pour {target.Name}");
            if (s.Innate.Contains("Berserk") || s.GivesTox.Contains("Berserk")) jobs.Add("soutien : Berserk, plus de dégâts pour toute l'équipe");
            if (s.GivesResistance > 0) jobs.Add("protection : résistances pour les alliées");
            if (s.Taunts) jobs.Add("protection : provocation (attire les coups)");
            if (s.Shields) jobs.Add("protection : bouclier");
            if (s.HealPerTurn > 0) jobs.Add($"soins ({s.HealPerTurn:0} par tour) : fait durer la partie");
            // Accélération (temporalité) : recharges raccourcies d'une alliée, à donner au porteur.
            // La carte à accélérer : celle dont la force tient dans des capacités à longue recharge.
            if (Tempo(s) > 0 && tempoTarget is { } tk && tk != c.Index)
                jobs.Add($"accélère une alliée (recharges raccourcies) : idéalement {cards[tk].Name}"
                         + (cards[tk].Sheet.GenerationGrowth.Values.Sum() > 0 ? ", dont la production de niveaux grandit à chaque utilisation" : ""));
            // Contrôle du plateau entier, alliées comprises : l'Immunité en protège une.
            if (s.SlowsWholeBoard)
                jobs.Add("contrôle : allonge les recharges de tout le plateau, alliées comprises"
                         + (immunity.Count > 0 && main is not null ? $" ; une carte immunisée y échappe ({(growers.FirstOrDefault(g => g != c) ?? carriers.FirstOrDefault(x => x != c) ?? main).Name} de préférence)" : ""));
            if (s.GivesImmunity && main is not null)
                jobs.Add($"peut rendre une alliée immunisée ({(growers.FirstOrDefault(g => g != c) ?? carriers.FirstOrDefault(x => x != c) ?? main).Name} de préférence)");
            if (ControlText(s).ToList() is { Count: > 0 } ctl) jobs.Add("contrôle : " + string.Join(", ", ctl));
            if (s.ControlOnCrit)
            {
                var critters = cards.Where(x => x != c && (x.Sheet.GivesCrit > 0 || x.Sheet.TeamCritPerTurn > 0)).Select(x => x.Name).ToList();
                jobs.Add("son contrôle ne marche qu'en critique : plus il a de chances de critique, plus il contrôle"
                         + (critters.Count > 0 ? $" (critique donné par {string.Join(", ", critters)})" : ""));
            }
            if (deck[c.Index].TalentId is { } tal && kb.Text("Talent.Description." + tal) is { Length: > 0 } td)
                jobs.Add($"talent « {kb.Text("Talent.Name." + tal) ?? tal} » : {Clean(td)}");
            if (s.SelfHpCost > 0) jobs.Add($"se blesse elle-même ({s.SelfHpCost:0} PV par tour)");
            if (s.LiftsAllyTo > 0)
                jobs.Add($"peut remonter une alliée à {s.LiftsAllyTo:0} % de ses PV max"
                         + (cards.FirstOrDefault(x => x != c && x.Sheet.SelfHpCost > 0) is { } hurt ? $" (utile pour {hurt.Name}, qui se blesse)" : ""));
            foreach (var t in s.Innate.Distinct()) if (InnateText(t) is { } it) jobs.Add(it);
            if (jobs.Count == 0) jobs.Add("pas de rôle marqué");
        }

        var weak = new List<string>();
        foreach (var g in growers)
            weak.Add($"{g.Name} grandit par ses PV max : les dégâts en % des PV max (poison) le contrent"
                     + (immunity.Count > 0 ? $" ; couvert par l'Immunité de {string.Join(", ", immunity.Where(i => i != g).Select(i => i.Name))}" : g.Sheet.Innate.Contains("ImunityStatus") ? " ; il est déjà immunisé" : " ; rien ne le couvre dans le deck"));
        if (main is not null && carriers.Count == 1 && !cards.Any(c => c != main && (c.Sheet.Taunts || c.Sheet.HealPerTurn > 0 || c.Sheet.GivesResistance > 0)))
            weak.Add($"tout repose sur {main.Name}, sans protection");

        var tox = new List<string>();
        // Poison : posé à chaque coup ; il compte s'il est posé au moins une fois par tour en moyenne (coups × fréquence).
        foreach (var c in cards.Where(c => c.Sheet.Hits && c.Sheet.HitsPerTurn >= 1 && c.Sheet.HitLines >= 2).OrderByDescending(c => c.Sheet.HitsPerTurn))
            tox.Add($"Poison sur {c.Name} : posé {c.Sheet.HitLines} fois par attaque ({c.Sheet.HitsPerTurn:0.#} par tour)");
        foreach (var c in carriers.Where(c => c.Scales && c.Sheet.LevelWeight.Count > 0))
            tox.Add($"Multiplicateur sur {c.Name} : ses dégâts vivent des niveaux d'élément");
        foreach (var g in growers)
            tox.Add($"Soin primitif ou Immunité sur {g.Name} : il garde les PV max qu'il gagne");
        foreach (var c in cards.Where(c => c.Sheet.DestroysPerTurn > 0 || c.Sheet.HpCutPerTurn > 0))
            tox.Add($"Reset sur {c.Name} : une élimination lui rend son attaque");
        foreach (var c in cards.Where(c => c.Sheet.Hits && LongStrong(kb, deck[c.Index])))
            tox.Add($"Vengeur ou Reset sur {c.Name} : sa grosse attaque à longue recharge revient plus vite");
        if (carriers.Any(c => c.Sheet.LevelWeight.ContainsKey("*") || c.Sheet.LevelWeight.Count >= 3))
            tox.Add("Cimetière : les porteurs utilisent plusieurs éléments");

        var types = new HashSet<string>();
        foreach (var t in tox)
        {
            if (t.StartsWith("Poison")) types.Add("Poisoned");
            if (t.StartsWith("Multiplicateur")) types.Add("Multiplicator");
            if (t.StartsWith("Soin primitif")) { types.Add("SoinPrimitif"); types.Add("ImunityStatus"); }
            if (t.StartsWith("Reset")) types.Add("Reset");
            if (t.StartsWith("Vengeur")) { types.Add("Vengeur"); types.Add("Reset"); }
            if (t.StartsWith("Cimetière")) types.Add("Cimetierre");
        }
        return new VictoryIdea { Cards = cards, Carriers = carriers, EarlyCarrier = early, Weaknesses = weak, KeyTox = tox.Distinct().ToList(), KeyToxTypes = types };
    }

    /// <summary>Une capacité qui frappe fort (≥ 60 de base) avec une recharge d'au moins 5 tours.</summary>
    private static bool LongStrong(SimKnowledge kb, DuelSlot d) =>
        kb.Card(d.CardId).Abilities.Where(kb.HasAbility).Select(kb.Ability).Any(a => a.Cooldown >= 5 && a.Actions.Any(x => x.Min >= 60 && kb.Effect(x.Effect)?.Class is "EffectDamage" or "EffectDamageAll"));

    /// <summary>Ce qu'un Tox de départ apporte, en quelques mots (null = rien à dire ici).</summary>
    private static string? InnateText(string type) => type switch
    {
        "CoeurResistance" => "protection : résistances pour toute l'équipe à chaque tour (Tox de départ)",
        "Cimetierre" => "moteur : niveaux dans tous les éléments à chaque mort de carte (Tox de départ)",
        "SpamLand" => "Spamtons en plus pour la boutique (Tox de départ)",
        "CoeurElement" => "moteur : niveaux d'élément à chaque tour (Cœur de départ)",
        "SacDeFrappe" => "rarement visée : la frapper donne des niveaux à son joueur (Tox de départ)",
        "Renvoie" => "rarement visée : elle renvoie une part des dégâts reçus (Tox de départ)",
        "ContreCoup" => "malus de départ (Contre-coup : elle subit une part de ses propres dégâts) : à retirer vite",
        "ImunityStatus" => "immunisée aux effets adverses (Tox de départ)",
        "Tenacite" or "Phoenix" or "SoinPrimitif" or "CoeurVital" => "survit mieux (Tox de départ)",
        "Erosion" => "ses coups retirent des PV max (Tox de départ)",
        "Protection" => null,
        _ => null,
    };

    /// <summary>Texte du jeu sans ses balises (« &lt;value1&gt; », « FEU[FEU] »).</summary>
    private static string Clean(string t) =>
        System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(t.Replace('\n', ' ').Replace('\r', ' '), @"<[^>]*>", "…"), @"\[[^\]]*\]", "").Trim();

    private static IEnumerable<string> ControlText(CardSheet s)
    {
        foreach (var t in s.OnHit.Concat(s.GivesTox).Distinct().Where(t => t is "Frozen" or "Silenced" or "Smoked" or "Eternity" or "Disparition"))
            yield return t switch { "Frozen" => "gel", "Silenced" => "silence", "Smoked" => "Fumée", "Eternity" => "Éternité", _ => "Disparition" };
        if (s.EnemyCooldown > 0) yield return "recharges adverses allongées";
        if (s.EnemyMiss > 0) yield return "ratés adverses";
        if (s.EnemyLevelsDrain > 0) yield return "vole des niveaux";
        if (s.EnemyResistanceDown > 0) yield return "baisse les résistances adverses";
    }

    // ================================================================ ce que montrent les parties (D-116)

    /// <summary>🟡 Part des dégâts du deck sous laquelle un porteur « sur le papier » est signalé.</summary>
    public const double LowCarrierShare = 0.15;

    /// <summary>
    /// Ce que montrent les duels simulés (D-116) : part des dégâts, des soins et des dégâts reçus de chaque carte, morts, talents
    /// activés, Tox achetés ; puis les écarts avec l'idée calculée (porteur qui frappe peu, carte qui frappe plus que prévu, carte
    /// rarement visée). Un écart signale un deck peut-être mal joué par le Grand Joueur, ou une notion qui manque.
    /// </summary>
    public IReadOnlyList<string> Observe(SimKnowledge kb, SpamDrafter.Engines.Evaluation.DeckEvaluation ev)
    {
        var lines = new List<string>();
        var avg = ev.CardAverages();
        if (avg.Count == 0) return lines;
        double Share(Func<SpamDrafter.Engines.Evaluation.CardAverages, double> f, int k) { var t = avg.Sum(f); return t > 0 ? f(avg[k]) / t : 0; }
        var bought = ev.Games.Where(g => g.Error is null && g.Stats is not null)
            .SelectMany(g => g.Stats!.Purchases.Where(p => p.Player == g.Me)).GroupBy(p => p.DeckIndex)
            .ToDictionary(g => g.Key, g => g.GroupBy(p => p.ToxUuid).OrderByDescending(x => x.Count()).Take(2)
                .Select(x => kb.Tox(x.Key) is { } t ? ToxProfiles.Name(kb, t) : x.Key).ToList());
        var all = ev.Games.Where(g => g.Error is null && g.Stats is not null).SelectMany(g => g.Stats!.Purchases.Where(p => p.Player == g.Me)).ToList();
        var key = all.Count(p => kb.Tox(p.ToxUuid) is { } t && KeyToxTypes.Contains(t.StatusType));
        lines.Add($"En partie ({ev.Counted} duels contre les decks des joueurs) : {100 * ev.Score:0} % de victoires, {ev.AverageRounds:0} tours en moyenne ; "
                  + $"{(double)all.Count / Math.Max(1, ev.Counted):0.#} Tox achetés par partie, dont {100.0 * key / Math.Max(1, all.Count):0} % de Tox clés.");
        foreach (var c in Cards)
        {
            var k = c.Index;
            var a = avg[k];
            var dmg = Share(x => x.DamageDone, k);
            var txt = $"{c.Name} : {100 * dmg:0} % des dégâts, {100 * Share(x => x.HealingDone, k):0} % des soins, {100 * Share(x => x.DamageTaken, k):0} % des dégâts reçus, meurt dans {100 * a.DeathRate:0} % des parties";
            if (a.TalentActivations >= 0.3) txt += $", talent activé {a.TalentActivations:0.#} fois par partie";
            if (bought.TryGetValue(k, out var b) && a.ToxBought >= 0.3) txt += $", Tox achetés : {string.Join(", ", b)}";
            lines.Add(txt);
            if (Carriers.Contains(c) && dmg < LowCarrierShare)
                lines.Add($"  ⚠ {c.Name} est un porteur d'après les fiches mais fait peu de dégâts en partie : deck mal joué, ou idée mal lue.");
            if (!Carriers.Contains(c) && dmg >= 0.3)
                lines.Add($"  ⚠ {c.Name} fait plus de dégâts que prévu par les fiches.");
            if (Share(x => x.DamageTaken, k) < 0.6 / Cards.Count && a.DeathRate < 0.5)
                lines.Add($"  {c.Name} est rarement visée en partie.");
        }
        return lines;
    }

    /// <summary>L'idée en quelques phrases simples.</summary>
    public string Text()
    {
        var sb = new System.Text.StringBuilder();
        if (Carriers.Count == 0) return "Aucune carte ne peut éliminer l'adversaire : le deck ne gagne qu'au temps.";
        sb.AppendLine($"Gagne avec {string.Join(" et ", Carriers.Select(c => c.Name))}."
                      + (EarlyCarrier is { } e ? $" En début de partie, c'est {e.Name} qui frappe le plus." : ""));
        foreach (var c in Cards) sb.AppendLine($"  • {c.Name} : {string.Join(" ; ", c.Jobs)}");
        foreach (var w in Weaknesses) sb.AppendLine("  Faiblesse : " + w);
        if (KeyTox.Count > 0) sb.AppendLine("  Tox clés : " + string.Join(" · ", KeyTox));
        return sb.ToString().TrimEnd();
    }
}
