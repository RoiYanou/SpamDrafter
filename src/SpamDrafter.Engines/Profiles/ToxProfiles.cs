using SpamDrafter.Simulator.Data;

namespace SpamDrafter.Engines.Profiles;

/// <summary>Familles de Tox (phase R2, D-112).</summary>
public enum ToxFamily { Attack, Defense, Resources, Team, Control, Special, TalentOnly }

/// <summary>
/// Ce que fait une sorte de Tox (🔒 règle du duel, voir le simulateur ; « {v} » = valeur du Tox) et ce dont elle a besoin
/// pour servir.
/// </summary>
public sealed record ToxInfo(string Type, ToxFamily Family, string What, string Needs);

/// <summary>
/// Utilité d'un Tox posé sur une carte, dans un deck (phase R2) : note de 0 à 1 (🟡 échelle de notre choix), « aucun effet
/// possible » (<see cref="Useful"/> = false, 🔒), nuisible (le Tox fait du tort à son propre camp), et la raison en clair.
/// </summary>
public sealed record ToxFit(double Score, bool? Useful, string Reason, bool Harmful = false);

/// <summary>Profils des Tox (phase R2, D-112) : une fiche par sorte de Tox, et son utilité pour un porteur et un deck.</summary>
public static class ToxProfiles
{
    private static readonly Dictionary<string, ToxInfo> Infos = new ToxInfo[]
    {
        // ---------------------------------------------------------------- attaque : agissent quand le porteur frappe
        new("Aoe", ToxFamily.Attack, "Ses dégâts touchent aussi les cartes voisines de la cible ({v} % des dégâts).", "un porteur qui frappe"),
        new("LifeSteal", ToxFamily.Attack, "Il récupère {v} % des dégâts qu'il inflige.", "un porteur qui frappe"),
        new("Brut", ToxFamily.Attack, "Ses coups ignorent bouclier, résistances et provocation adverses.", "un porteur qui frappe"),
        new("Erosion", ToxFamily.Attack, "Une part de ses dégâts ({v} %, tout si 0) retire des PV max au lieu de PV.", "un porteur qui frappe"),
        new("Multiplicator", ToxFamily.Attack, "Ses dégâts et ses PV max comptent les niveaux d'élément ×{v}.", "un porteur dont les dégâts dépendent des niveaux d'élément"),
        new("Optimisation", ToxFamily.Attack, "Ses dégâts, soins et effets à fourchette prennent toujours la valeur la plus forte.", "un porteur aux valeurs à fourchette"),
        new("Reset", ToxFamily.Attack, "Quand il élimine une carte, la capacité utilisée reste disponible.", "un porteur qui frappe"),
        new("Berserk", ToxFamily.Team, "Toutes les cartes de son joueur font {v} % de dégâts en plus.", "des cartes qui frappent"),
        new("Poisoned", ToxFamily.Control, "Chaque coup ou soin du porteur empoisonne la carte touchée ({v} % de ses PV max par tour, 6 tours).", "un porteur qui frappe (sur un soigneur, il empoisonne ses alliées)"),
        new("Frozen", ToxFamily.Control, "Chaque coup ou soin du porteur gèle la carte touchée (elle ne joue plus).", "un porteur qui frappe (sur un soigneur, il gèle ses alliées)"),
        new("Silenced", ToxFamily.Control, "Chaque coup ou soin du porteur réduit la carte touchée au silence.", "un porteur qui frappe (sur un soigneur, il réduit ses alliées au silence)"),
        new("Eternity", ToxFamily.Control, "Chaque coup ou soin du porteur allonge d'un tour les recharges de la carte touchée.", "un porteur qui frappe"),
        new("Temporality", ToxFamily.Control, "Chaque coup ou soin du porteur raccourcit d'un tour les recharges de la carte touchée.", "un porteur qui soigne ses alliées (sur un attaquant, il aide l'adversaire)"),
        new("Disparition", ToxFamily.Control, "Chaque coup ou soin du porteur retire un Tox à la carte touchée.", "un porteur qui frappe"),
        new("Smoked", ToxFamily.Defense, "Après chacun de ses coups, les cartes de son joueur changent de place et sont cachées par la Fumée.", "un porteur qui frappe"),
        new("Protection", ToxFamily.Defense, "Après chacun de ses coups, il provoque (attire les attaques) pendant 2 tours.", "un porteur qui frappe et qui encaisse"),
        new("ContreCoup", ToxFamily.Attack, "Il subit lui-même {v} % des dégâts qu'il inflige.", "aucun : c'est un malus pour un porteur qui frappe"),
        new("Inversement", ToxFamily.Special, "Ses dégâts soignent et ses soins blessent.", "un usage réfléchi (soins visés sur l'adversaire)"),
        // ---------------------------------------------------------------- défense : agissent quand le porteur est visé ou meurt
        new("Shield", ToxFamily.Defense, "À chaque tour adverse, il retrouve un bouclier qui absorbe {v} % du prochain coup.", "un porteur à protéger"),
        new("Renvoie", ToxFamily.Defense, "Il renvoie {v} % des dégâts reçus à l'attaquant.", "un porteur qui reçoit des coups"),
        new("Tenacite", ToxFamily.Defense, "Un coup mortel le laisse à 1 PV (sauf s'il y est déjà).", "un porteur à protéger"),
        new("Phoenix", ToxFamily.Defense, "À sa mort, il revient avec {v} % de ses PV (une fois).", "un porteur à protéger"),
        new("CoeurVital", ToxFamily.Defense, "Au début de chaque tour, il gagne {v} PV max.", "un porteur à protéger"),
        new("SoinPrimitif", ToxFamily.Defense, "Au début de chaque tour, il se soigne de {v} % de ses PV max.", "un porteur à protéger"),
        new("ImunityStatus", ToxFamily.Defense, "Il est insensible aux effets de l'adversaire ; ses statuts sont effacés à la pose.", "un porteur à protéger"),
        new("Revanche", ToxFamily.Defense, "À sa mort (s'il n'est ni gelé ni réduit au silence), il riposte contre son tueur.", "un porteur qui frappe"),
        new("SolCamouflage", ToxFamily.Defense, "Il ne peut pas être visé tant qu'il n'a pas agi (révélé jusqu'à son tour suivant).", "un porteur à protéger"),
        new("Bomba", ToxFamily.Attack, "À sa mort, il inflige {v} dégâts à une carte adverse au hasard.", "rien"),
        new("Vengeur", ToxFamily.Attack, "Quand une autre carte meurt, toutes ses capacités sont prêtes à nouveau.", "un porteur aux capacités fortes à longue recharge"),
        // ---------------------------------------------------------------- ressources
        new("CoeurElement", ToxFamily.Resources, "Au début de chaque tour, son joueur gagne {v} niveau(x) de l'élément du Cœur.", "des cartes vivantes dont les dégâts ou soins utilisent cet élément"),
        new("SacDeFrappe", ToxFamily.Resources, "Chaque coup adverse reçu donne {v} niveau(x) de son élément à son joueur.", "un porteur qui reçoit des coups, et des cartes qui utilisent son élément"),
        new("Cimetierre", ToxFamily.Resources, "À chaque mort de carte, son joueur gagne {v} niveau(x) dans tous les éléments.", "des cartes dont les dégâts ou soins utilisent les niveaux d'élément"),
        new("Mimetisme", ToxFamily.Resources, "Quand l'adversaire gagne des niveaux d'élément, son joueur en gagne 1 aussi.", "des cartes qui utilisent les niveaux d'élément"),
        new("SpamLand", ToxFamily.Resources, "Au début de chaque tour, son joueur gagne {v} Spamtons.", "rien (argent pour la boutique)"),
        new("Chance", ToxFamily.Resources, "Au début de chaque tour, la chance de son joueur augmente de {v} (Tox plus rares en boutique).", "rien (meilleure boutique)"),
        new("CoeurResistance", ToxFamily.Team, "Au début de chaque tour, toutes les cartes de son joueur gagnent {v} de résistance.", "rien"),
        // ---------------------------------------------------------------- spéciaux
        new("Mystere", ToxFamily.Special, "Devient un Tox tiré au hasard.", "le hasard"),
        new("Metamorph", ToxFamily.Special, "La carte se change en une autre carte du même élément (choix parmi 3).", "une carte faible à remplacer"),
        new("MetamorphSimple", ToxFamily.Special, "La carte se change en une autre carte au hasard.", "une carte faible à remplacer"),
        new("Decouverte", ToxFamily.Special, "La carte gagne une capacité (choix parmi 3).", "rien"),
        new("CoeurCorrompu", ToxFamily.Special, "Devient un autre Cœur tiré au hasard (depuis SPAM 1.34 : vital rare ou résistance commun ; avant : élément épique).", "toute l'équipe, selon le Cœur tiré"),
        new("StealTox", ToxFamily.Special, "Vole un Tox au hasard à l'adversaire.", "un adversaire qui a des Tox"),
    }.ToDictionary(i => i.Type);

    /// <summary>Statuts de talent (jamais vendus en boutique) : seulement décrits.</summary>
    private static readonly HashSet<string> TalentOnly =
        ["AttackMultiColor", "Aveuglement", "Casino", "ChanceVitale", "Changement", "CoeurAcier", "InsensibleDisparition",
         "InsensibleEternity", "Paradoxe", "PetitPrix", "PlumePhoenix", "Resonance", "Roulette", "ToxChanceux"];

    public static ToxInfo Info(string type) => Infos.TryGetValue(type, out var i) ? i
        : new ToxInfo(type, TalentOnly.Contains(type) ? ToxFamily.TalentOnly : ToxFamily.Special,
            TalentOnly.Contains(type) ? "Statut donné par un talent (pas vendu en boutique)." : "Effet non décrit.", "—");

    /// <summary>Toutes les sortes décrites.</summary>
    public static IEnumerable<ToxInfo> All => Infos.Values;

    /// <summary>Nom du Tox dans le jeu (texte « Card.Passif.… »), sinon son nom de fichier.</summary>
    public static string Name(SimKnowledge kb, ToxDef t) => kb.Text("Card.Passif." + t.AssetName.Split('_')[0]) ?? t.AssetName;

    /// <summary>Ce que fait ce Tox précis (valeur comprise).</summary>
    public static string What(ToxDef t) => Info(t.StatusType).What.Replace("{v}", t.Value.ToString("0.##"));

    public static string FamilyLabel(ToxFamily f) => f switch
    {
        ToxFamily.Attack => "attaque",
        ToxFamily.Defense => "défense",
        ToxFamily.Resources => "ressources",
        ToxFamily.Team => "équipe",
        ToxFamily.Control => "contrôle",
        ToxFamily.Special => "spécial",
        _ => "talent",
    };

    // ================================================================ utilité pour un porteur et un deck

    /// <summary>
    /// Utilité du Tox s'il est posé sur <paramref name="holder"/>, dans l'équipe <paramref name="team"/> (fiches des cartes
    /// vivantes du joueur, porteur compris). <paramref name="names"/> donne le nom d'une carte pour les raisons écrites.
    /// </summary>
    public static ToxFit Fit(IReadOnlyList<CardSheet> team, CardSheet holder, ToxDef tox, Func<CardSheet, string> names,
        Func<string, string>? elementName = null)
    {
        string E(string el) => elementName?.Invoke(el) ?? el;
        var info = Info(tox.StatusType);
        var teamDamage = team.Sum(s => s.DamagePerTurn + s.HealPerTurn);
        var maxDamage = Math.Max(1e-9, team.Max(s => s.DamagePerTurn));
        var hitShare = holder.DamagePerTurn / maxDamage;                         // 1 = la plus grosse frappeuse de l'équipe
        var worth = Worth(team, holder);                                         // 1 = la carte la plus précieuse
        string N(CardSheet s) => names(s);

        // Poids des niveaux d'un élément pour l'équipe (élément au hasard : un sixième pour chaque élément 🟡).
        double LevelUse(string el) => team.Sum(s => s.LevelWeight.GetValueOrDefault(el) + s.LevelWeight.GetValueOrDefault("*") / 6.0);
        bool Uses(string el) => team.Any(s => s.LevelsUsed.Contains(el) || s.LevelsUsed.Contains("*"));
        string Users(string el) => string.Join(", ", team.Where(s => s.LevelsUsed.Contains(el) || s.LevelsUsed.Contains("*")).Select(N));

        switch (tox.StatusType)
        {
            case "CoeurElement" or "CoeurCorrompu":
            {
                if (tox.StatusType == "CoeurCorrompu") return new(0.3, null, "Cœur tiré au hasard.");
                var el = tox.Element ?? holder.Element;
                if (!Uses(el)) return new(0, false, $"Aucune carte vivante n'utilise les niveaux de cet élément ({E(el)}).");
                var share = teamDamage > 0 ? LevelUse(el) / teamDamage : 0;
                return new(Math.Min(1, 0.2 + 1.6 * share), true, $"Sert à {Users(el)} ({share:P0} des dégâts et soins de l'équipe dans cet élément).");
            }
            case "Multiplicator":
            {
                if (holder.LevelWeight.Count == 0) return new(0, false, $"{N(holder)} n'a aucun dégât qui dépend des niveaux d'élément.");
                var w = holder.LevelWeight.Values.Sum() / maxDamage;
                return new(Math.Min(1, 0.2 + 0.8 * w), true, $"{N(holder)} frappe avec les niveaux d'élément.");
            }
            case "Mimetisme" or "Cimetierre":
            {
                var any = team.Sum(s => s.LevelWeight.Values.Sum());
                if (any <= 0) return new(0, false, "Aucune carte vivante n'utilise les niveaux d'élément.");
                return new(Math.Min(1, 0.2 + any / Math.Max(1e-9, teamDamage)), true, "Des cartes de l'équipe utilisent les niveaux d'élément.");
            }
            case "SacDeFrappe":
            {
                var el = holder.Element;
                if (!Uses(el)) return new(0, false, $"Aucune carte vivante n'utilise l'élément de {N(holder)} ({E(el)}).");
                var share = teamDamage > 0 ? LevelUse(el) / teamDamage : 0;
                return new(Math.Min(1, (0.2 + share) * (holder.Taunts ? 1.3 : 0.8)), true, $"{N(holder)} donne son élément, utilisé par {Users(el)}.");
            }
            case "Reset":
                // 🔒 Reset agit à toute élimination par le porteur (destruction comprise).
                if (!holder.Kills) return new(0, false, $"{N(holder)} n'élimine jamais de carte.");
                return holder.DestroysPerTurn > 0 && !holder.Hits
                    ? new(0.8, true, $"{N(holder)} détruit des cartes : sa capacité resterait disponible.")
                    : new(0.15 + 0.85 * hitShare, true, $"{N(holder)} frappe ({hitShare:P0} de la meilleure frappeuse).");
            case "Aoe" or "LifeSteal" or "Brut" or "Erosion" or "Revanche":
                if (!holder.Hits) return new(0, false, $"{N(holder)} ne frappe pas.");
                return new(0.15 + 0.85 * hitShare, true, hitShare >= 0.99 ? $"{N(holder)} est la plus grosse frappeuse de l'équipe." : $"{N(holder)} frappe ({hitShare:P0} de la meilleure frappeuse).");
            case "Poisoned" or "Frozen" or "Silenced" or "Eternity" or "Disparition":
                if (!holder.Hits)
                    return holder.HealPerTurn > 0
                        ? new(0, false, $"{N(holder)} ne fait que soigner : le Tox toucherait ses alliées.", Harmful: true)
                        : new(0, false, $"{N(holder)} ne frappe pas.");
                return new(0.15 + 0.85 * hitShare, true, $"{N(holder)} frappe : chaque coup applique l'effet.");
            case "Temporality":
                if (holder.HealPerTurn > 0 && !holder.Hits) return new(0.6, true, $"{N(holder)} soigne : ses alliées rejouent plus vite.");
                return holder.Hits ? new(0, false, $"{N(holder)} frappe : l'adversaire rejouerait plus vite.", Harmful: true)
                    : new(0, false, $"{N(holder)} ne touche aucune carte.");
            case "ContreCoup":
                return holder.Hits ? new(0, false, $"{N(holder)} se blesserait à chaque coup.", Harmful: true)
                    : new(0, false, $"{N(holder)} ne frappe pas : aucun effet.");
            case "Inversement":
                return new(0.05, null, "Ses dégâts soigneraient l'adversaire et ses soins blesseraient ses alliées, sauf usage réfléchi.", Harmful: holder.Hits);
            case "Optimisation":
                if (holder.Spread <= 0) return new(0, false, $"{N(holder)} n'a aucune valeur à fourchette.");
                return new(Math.Min(1, 0.2 + holder.Spread / Math.Max(1e-9, holder.DamagePerTurn + holder.HealPerTurn)), true, $"{N(holder)} a des valeurs à fourchette.");
            case "Smoked" or "Protection":
                if (!holder.Hits) return new(0, false, $"{N(holder)} ne frappe pas : l'effet ne se déclenche jamais.");
                return tox.StatusType == "Protection"
                    ? new(0.2 + 0.6 * HpShare(team, holder), true, $"{N(holder)} attire les coups après avoir frappé ({holder.Hp} PV).")
                    : new(0.4, true, "Cache les cartes de l'équipe après ses coups.");
            case "Berserk":
                return team.Any(s => s.Hits) ? new(0.5 + 0.3 * HpShare(team, holder), true, "Toute l'équipe frappe plus fort ; le porteur doit survivre.")
                    : new(0, false, "Aucune carte vivante ne frappe.");
            case "Vengeur":
                return holder.Hits ? new(0.2 + 0.6 * hitShare, true, $"{N(holder)} rejoue ses capacités quand une carte meurt.")
                    : new(0.1, true, $"{N(holder)} rejoue ses capacités quand une carte meurt.");
            case "Shield" or "Renvoie" or "Tenacite" or "Phoenix" or "CoeurVital" or "SoinPrimitif" or "ImunityStatus" or "SolCamouflage":
                return new(0.15 + 0.85 * worth, true, worth >= 0.99 ? $"Protège {N(holder)}, la carte la plus précieuse de l'équipe."
                    : $"Protège {N(holder)} ({worth:P0} de la valeur de la carte la plus précieuse).");
            case "Bomba":
                return new(0.6, true, "Explose à la mort du porteur.");
            case "SpamLand" or "Chance":
                return new(0.4, true, "Ressources pour la boutique (plus utile tôt dans la partie).");
            case "CoeurResistance":
                return new(0.4, true, "Toute l'équipe résiste mieux.");
            case "Mystere" or "Metamorph" or "MetamorphSimple" or "Decouverte" or "StealTox":
                return new(0.3, null, info.What);
            default:
                return new(0.2, null, info.What);
        }
    }

    /// <summary>Valeur d'une carte pour l'équipe (🟡) : frappe, moteur, protection ; 1 = la plus précieuse.</summary>
    public static double Worth(IReadOnlyList<CardSheet> team, CardSheet card)
    {
        static double Raw(CardSheet s) => s.DamagePerTurn + 30 * s.RoleRaw[CardRole.Engine] + 0.5 * s.HealPerTurn
            + 15 * s.RoleRaw[CardRole.Support] + 10 * s.RoleRaw[CardRole.Control];
        var best = team.Max(Raw);
        return best <= 0 ? 0 : Raw(card) / best;
    }

    private static double HpShare(IReadOnlyList<CardSheet> team, CardSheet card) => card.Hp / (double)Math.Max(1, team.Max(s => s.Hp));
}
