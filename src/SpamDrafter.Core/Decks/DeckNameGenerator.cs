namespace SpamDrafter.Core.Decks;

/// <summary>Un trait d'une carte : élément, rareté, effet ou passif, motif de l'illustration, statistique.</summary>
public sealed record NameTrait(string Kind, string Key);

/// <summary>
/// Invente un nom de deck à partir de ce que ses cartes ont en commun (clins d'œil manga, jeux vidéo, informatique, épopée, humour).
/// Les titres sont rangés par notion générale (un élément, un effet, un motif d'illustration…), jamais par carte.
/// </summary>
public static class DeckNameGenerator
{
    private static readonly Dictionary<string, string[]> Themes = new()
    {
        ["element:fire"] = new[] { "Barbecue général", "Les Pyromanes anonymes", "Le Souffle du dragon", "Nation du Feu", "Ça va chauffer", "Katon, boule de feu !", "Surchauffe du processeur", "Fire Force" },
        ["element:water"] = new[] { "Nation de l'Eau", "La Marée montante", "Suiton, vague géante !", "Sortez les bouées", "L'Appel des abysses", "Splash attaque", "Dégât des eaux", "Le Chant du kraken" },
        ["element:earth"] = new[] { "Royaume de la Terre", "Doton, mur de roche !", "Les Casseurs de cailloux", "La Colère de la montagne", "Solide comme un roc", "Un caillou dans la botte", "Minecraft IRL", "Séisme en approche" },
        ["element:nature"] = new[] { "La Revanche des plantes", "Mokuton, forêt profonde !", "Salade composée", "L'Éveil de la forêt", "Les Jardiniers de l'enfer", "Touche de l'herbe", "La Sève des anciens", "100 % bio" },
        ["element:shadow"] = new[] { "Clan des ombres", "Extinction des feux", "L'Armée de la nuit", "Mode sombre activé", "Le Côté obscur", "Arise !", "Les Veilleurs de minuit", "Qui a éteint la lumière ?" },
        ["element:light"] = new[] { "Que la lumière soit", "Les Paladins de l'aube", "Flash royal", "Mode clair activé", "L'Éclat des héros", "Lunettes de soleil obligatoires", "Rayon divin", "La Dernière lueur" },
        ["element:divine"] = new[] { "Le Panthéon", "Conseil des dieux", "Niveau divin", "Ultra Instinct" },
        ["effect:Heal"] = new[] { "L'Hôpital de campagne", "Mutuelle premium", "Les Médecins sans pitié", "Potion de soin +99", "Même pas mal", "La Source de jouvence" },
        ["effect:Critical"] = new[] { "Coup critique !", "Jet de 20 naturel", "En plein dans le mille", "Dégâts qui piquent", "Un seul coup suffit" },
        ["effect:CriticalDamage"] = new[] { "One Punch", "Overkill assuré", "La Frappe ultime" },
        ["effect:Precision"] = new[] { "Les Tireurs d'élite", "Aimbot activé", "Jamais à côté", "L'Œil du faucon" },
        ["effect:BaseDamage"] = new[] { "La Salle de muscu", "Plus ultra !", "Force brute", "Power level over 9000" },
        ["effect:Frozen"] = new[] { "L'Ère glaciaire", "Libérée, délivrée", "Ctrl+Alt+Gel", "Le Congélateur" },
        ["effect:Poison"] = new[] { "Relation toxique", "L'Apothicaire fou", "Cocktail maison", "Venin et châtiments" },
        ["effect:Taunt"] = new[] { "Viens te battre", "Les Gardes du corps", "Aggro maximale", "Vous ne passerez pas" },
        ["effect:Shield"] = new[] { "Le Mur", "Défense absolue", "La Carapace" },
        ["effect:Phoenix"] = new[] { "Jamais morts", "Respawn illimité", "Des cendres à la gloire" },
        ["effect:Life Steal"] = new[] { "Les Buveurs de PV", "Nuit des vampires", "Don du sang forcé" },
        ["effect:Spamland"] = new[] { "Parc d'attractions", "Bienvenue à Spamland" },
        ["effect:Smoked"] = new[] { "Écran de fumée", "Les Ninjas du brouillard" },
        ["effect:Aoe"] = new[] { "Dégâts pour tout le monde", "Tournée générale", "La Pluie de météores" },
        ["effect:Eternity"] = new[] { "Pour l'éternité", "Les Immortels" },
        ["effect:Temporality"] = new[] { "Les Maîtres du temps", "Za Warudo !", "Retour vers le futur" },
        ["motif:dragon"] = new[] { "Dracarys !", "Dresseurs de dragons", "Fairy Tail", "Les Écailles ardentes", "Shenron, exauce-moi" },
        ["motif:felin"] = new[] { "Internet adore les chats", "Neuf vies chacun", "Les Griffes de la nuit", "Miaou-vaise nouvelle" },
        ["motif:canide"] = new[] { "La Meute", "L'Hiver vient", "Kyubi, sors de là", "Bons toutous" },
        ["motif:oiseau"] = new[] { "Ça plane pour eux", "Angry Birds", "Le Nid de guêpes à plumes", "Piou piou power" },
        ["motif:aquatique"] = new[] { "Aquarium en folie", "Sous l'océan", "One Piece de poisson", "Pêche miraculeuse" },
        ["motif:insecte"] = new[] { "Bug en production", "Sortez l'insecticide", "La Colonie", "Mille et une pattes" },
        ["motif:mignon"] = new[] { "Trop mignons pour mourir", "L'Attaque des peluches", "Kawaii no Jutsu", "La Crèche de l'apocalypse" },
        ["motif:monture"] = new[] { "Les Sabots de l'apocalypse", "Ranch légendaire", "Au galop !", "Équitation extrême" },
        ["motif:monstre"] = new[] { "Chasseurs de monstres inversés", "Sous le lit", "Le Bestiaire interdit", "Boss final" },
        ["motif:guerrier"] = new[] { "La Compagnie des lames", "Les Sept Mercenaires", "Tournoi des arts martiaux", "Pour l'honneur !" },
        ["motif:mage"] = new[] { "Vous êtes un sorcier", "Académie de magie", "Les Grimoires fous", "Explosion !" },
        ["motif:personnage"] = new[] { "L'Équipage", "Les Héros du quotidien", "La Guilde des aventuriers", "Casting de rêve" },
        ["motif:golem"] = new[] { "Les Colosses", "Transformers du pauvre", "Pierre, métal et câlins", "Mecha en vrac" },
        ["motif:flammes"] = new[] { "Tout brûle, tout va bien", "Les Têtes brûlées" },
        ["motif:glace"] = new[] { "Sports d'hiver", "Winter is coming" },
        ["motif:eau"] = new[] { "Les Pieds dans l'eau", "Pool party" },
        ["motif:nuit"] = new[] { "Nuit blanche", "Sous les étoiles", "Les Insomniaques" },
        ["motif:foret"] = new[] { "Balade en forêt", "Les Randonneurs perdus", "Au fond des bois" },
        ["motif:tombes"] = new[] { "Le Cimetière des héros", "Minuit au cimetière" },
        ["motif:ailes"] = new[] { "Air Force", "Les Voltigeurs" },
        ["rarity:rarity-common"] = new[] { "Les Gens ordinaires", "Budget serré", "La Piétaille héroïque" },
        ["rarity:rarity-rare"] = new[] { "La Perle rare", "Édition limitée" },
        ["rarity:rarity-epic"] = new[] { "Épopée collective", "Loot violet" },
        ["rarity:rarity-legendary"] = new[] { "La Ligue des légendes", "Que du doré", "Carte bleue chauffée" },
        ["stat:tank"] = new[] { "Les Increvables", "Sacs à PV", "Le Mur des lamentations" },
        ["stat:frail"] = new[] { "Canons de verre", "Tout dans l'attaque", "Fragiles mais motivés" },
        ["stat:rich"] = new[] { "Les Millionnaires du Spamton", "Capitalisme sauvage", "Picsou et compagnie" },
    };

    private static IReadOnlyDictionary<string, string[]>? _motifs;
    /// <summary>
    /// Ce qu'on voit sur l'illustration de chaque carte (🟡 noté à l'œil dans <c>card_motifs.json</c>, corrigeable : le jeu ne le dit
    /// pas). Sert seulement à choisir un nom de deck.
    /// </summary>
    public static IReadOnlyList<string> Motifs(string sanitizedName)
    {
        if (_motifs is null)
        {
            using var s = typeof(DeckNameGenerator).Assembly.GetManifestResourceStream("card_motifs.json");
            _motifs = s is null ? new Dictionary<string, string[]>() : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(s)!;
        }
        return _motifs.TryGetValue(sanitizedName, out var m) ? m : Array.Empty<string>();
    }

    private static readonly string[] Nothing =
    {
        "L'Improbable alliance", "Les Intérimaires", "Auberge espagnole", "Équipe de bras cassés", "Crossover inattendu",
        "Les Avengers du dimanche", "Aucun rapport, aucun problème", "Le Pouvoir de l'amitié",
    };

    /// <summary>
    /// Un nom absent de <paramref name="taken"/>, tiré en priorité des traits partagés par le plus de cartes ; null quand tous les
    /// noms possibles sont pris.
    /// </summary>
    public static string? Next(IReadOnlyList<IReadOnlyList<NameTrait>> cards, Func<string, bool> taken, Random random)
    {
        var shared = cards.SelectMany(c => c.Distinct()).GroupBy(t => t).Where(g => g.Count() >= 2)
            .Select(g => (Trait: g.Key, Count: g.Count())).ToList();
        var candidates = new List<(string Name, double Weight)>();
        foreach (var (trait, count) in shared)
        {
            if (!Themes.TryGetValue(trait.Kind + ":" + trait.Key, out var names)) continue;
            // Un trait commun à 4 cartes pèse bien plus qu'un trait commun à 2 ; à plusieurs titres, chacun pèse moins.
            foreach (var name in names) candidates.Add((name, Math.Pow(count - 1, 4) / names.Length));
        }
        if (candidates.Count == 0) candidates.AddRange(Nothing.Select(n => (n, 1.0)));
        return candidates.OrderByDescending(c => Math.Pow(random.NextDouble(), 1 / c.Weight)).Select(c => c.Name)
            .FirstOrDefault(n => !taken(n))
            ?? Nothing.OrderBy(_ => random.Next()).FirstOrDefault(n => !taken(n));
    }
}
