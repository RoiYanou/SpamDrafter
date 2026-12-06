using SpamDrafter.Core.Decks;
using SpamDrafter.Engines.Analysis;
using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Learning;
using SpamDrafter.Simulator.Players;

// Petite commande de la phase 5 : fait jouer deux decks sauvegardés l'un contre l'autre
// (deux joueurs « au hasard ») et affiche le journal du duel, ou un bilan sur plusieurs parties.

Console.OutputEncoding = System.Text.Encoding.UTF8;

string? knowledgeDir = null, decksDir = null;
ulong seed = (ulong)Environment.TickCount64;
var games = 1;
var bench = 0;
var tournament = 0;
var evaluate = false;
var correlation = 0;
var opponents = 50;
var pairs = 2;
ulong fieldSeed = 2026;
string? cook = null;
var cookTest = 0;
var eqWide = false;
string? cookBench = null;var cookBenchCards = 0; var cookBenchDuels = 2016;
string? bondDir = null; string? needsDir = null; string? diagOracle = null; string? diagDep = null; string? diagPlayers = null; string? diagCards = null; string? cookBenchList = null; double? needsTolerance = null; double needsWeight = 0;
var cookGames = 100;
var cookPreset = "normal";
var analyse = false;
var useMeta = true;
double? guided = null;
var cheapReps = 0;   // Étape 1d (P-034) : duels moins chers (nombre de répétitions à 1 paire)
string? metaRanking = null, simVsReal = null, ideas = null, ideasPick = null, ideaCook = null, training = null, rejudge = null, trapTrial = null, trapPlayer = null, sessionDuels = null, tipGames = null, tipSample = null, coherenceDecks = null, judgeDecks = null, checkDecks = null; var trainingBestPairs = 4; var ideasPairs = 0;   // Étape 1b (P-034) : decks de vrais joueurs, classement simulé contre réel
var metaTest = 0;
var metaCards = 1;
var sheet = false;
string? buildMeta = null;
string? synthMeta = null;
string? checkMeta = null;
var metaSize = 20;
var metaRounds = 3;
var metaSample = 0;
var resume = false;
var analyseTest = 0;
string? reportFile = null;
string p1Name = "hasard", p2Name = "hasard";
var list = false;
string? learnOutput = null;
string? sheetLearn = null;   // 04/12/2026 : oracle « fiches » (données=duels.csv;données=duels.csv…)
string? oracleDuels = null, oracleLearn = null;   // D-098 : duels pour l'oracle de deck, apprentissage de l'oracle
var oracleHidden = "128x64";
string? ranking = null, duoDeck = null;
string? policyCollect = null, policyLearn = null;   // Phase 18, lot C : journal des choix de la recherche, apprentissage de la politique   // Phase 18, lot A (D-102) : classement Elo des joueurs, test d'un deck contre la méta
string? loopStart = null;   // --depart : politique de départ (apprentissage, juge de référence)
var learnRate = 1e-3f;
var learnStrength = 100.0;
string? calibrate = null;   // Phase 18, lot D : échelle de la note à la main d'après un journal
var rankingPlayers = "hasard,rapide,heuristique,planificateur,recherche";
var duelsPerPair = 400;
var allVsAll = false;            // Phase 19, lot A (D-104) : banc « tout contre tout »
string? rankingPairs = null;     // paires à jouer, « 1-2,1-3 » (numéros dans --joueurs)
string? cardReference = null;    // Phase 19, lots B et D : joueur de référence (cartes mal jouées, fidélité du classement des decks)
string? fidelity = null;         // Phase 19, lot D : dossier du test de fidélité du classement des decks
string? oracleOverride = null, oracleStart = null, goodDecksFile = null;   // Phase 20 : autre oracle, oracle de départ, bons decks en plus
var proposalsOnly = false;
string? intuitionFile = null;
string? equilibrium = null, metaControl = null;
string? commonSense = null, humanGames = null, sheets = null;   // R2 : fiches des cartes et des Tox (« tout » ou des noms séparés par « ; »)   // Phase R1 (D-111) : audit du bon sens (joueurs=parties), parties de l'utilisateur
string? benchCreate = null, benchMeasure = null, benchCheck = null, benchJournals = null, benchRollout = null; var benchGap = 0.10; var benchFirst = 16;   // Étape 1a (P-034) : banc des décisions qui comptent
string? judgeRef = null; int judgeDecisions = 2000, judgeRollouts = 200;   // Lot G1 : référence par parties jouées jusqu'au bout
int eqPairs = 2, eqIterations = 8, eqCards = 0, eqControlPairs = 2, eqVerifyPairs = 40, eqVerifyMax = 40, eqRefinePairs = 20;
SpamDrafter.Engines.Cooking.CookFocus? cookFocus = null; double cookExploit = 0;   // levier « exploiter les ingrédients imposés » (0 à 1)   // levier du Générateur (02/12/2026)
double eqMinCoherence = 0, cookCoherence = 0; var eqStartPlayers = false;   // D-118 partie 2 : méta de decks cohérents, départ = decks des vrais joueurs
var eqMargin = 0.02;    // Phase 20 : intuition de la confirmation du Cuisinier (« aucune » = joueur heuristique)       // Phase 20 : --fidelite ne fait que les propositions du Cuisinier
var fidelityJudges = "oracle,rapide,heuristique";
int fidelityVariants = 40, fidelityRandom = 40, fidelityProposals = 20, fidelityField = 10, fidelityPairs = 1;
var oracleDecay = 0.05f;
var collectDuels = 20_000;
var collectThreads = Math.Max(1, Environment.ProcessorCount - 4);
var collectPlayer = "heuristique";
var passes = 10;
string? learnNotions = null;   // Phase R4 (D-114) : notions du plan en entrée d'une nouvelle politique (« --notions plan-r4 »)
var learnTarget = "resultat";   // D-097 : « recherche » = valeur de la recherche
var search = SearchSettings.Default;
var names = new List<string>();

for (var i = 0; i < args.Length; i++)
{
    // Argument facultatif (chemin de fichier) : vide si l'argument suivant est une option ou absent.
    string NextOrDefault() => i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "";
    switch (args[i])
    {
        case "--calculer-meta" or "--build-meta": buildMeta = NextOrDefault(); break;
        case "--meta-synthetique" or "--synthetic-meta": synthMeta = NextOrDefault(); break;
        case "--controle-meta" or "--check-meta": checkMeta = NextOrDefault(); break;
        case "--meta-taille": metaSize = int.Parse(args[++i]); break;
        case "--meta-tours": metaRounds = int.Parse(args[++i]); break;
        case "--meta-cartes": metaSample = int.Parse(args[++i]); break;
        case "--reprendre" or "--resume": resume = true; break;
        case "--duels": collectDuels = int.Parse(args[++i]); break;
        case "--threads": collectThreads = int.Parse(args[++i]); break;
        case "--joueur": collectPlayer = args[++i]; break;
        case "--passages": passes = int.Parse(args[++i]); break;
        case "--cible" or "--target": learnTarget = args[++i].ToLowerInvariant(); break;
        case "--notions": learnNotions = args[++i]; break;
        case "--sortie": learnOutput = args[++i]; break;
        case "--duels-oracle": oracleDuels = args[++i]; break;
        case "--classement" or "--ranking": ranking = args[++i]; break;
        case "--collecter-politique": policyCollect = args[++i]; break;
        case "--apprendre-politique": policyLearn = args[++i]; break;
        case "--caler-note": calibrate = args[++i]; break;
        case "--depart": loopStart = args[++i]; break;
        case "--force": learnStrength = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--pas": learnRate = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--joueurs" or "--players": rankingPlayers = args[++i]; break;
        case "--duels-par-paire": duelsPerPair = int.Parse(args[++i]); break;
        case "--banc": allVsAll = true; break;
        case "--paires-classement": rankingPairs = args[++i]; break;
        case "--reference": cardReference = args[++i]; break;
        case "--fidelite": fidelity = args[++i]; break;
        case "--juges": fidelityJudges = args[++i]; break;
        case "--variantes": fidelityVariants = int.Parse(args[++i]); break;
        case "--decks-hasard": fidelityRandom = int.Parse(args[++i]); break;
        case "--propositions": fidelityProposals = int.Parse(args[++i]); break;
        case "--adversaires-hasard": fidelityField = int.Parse(args[++i]); break;
        case "--paires": fidelityPairs = int.Parse(args[++i]); break;
        case "--test-duo" or "--deck-vs-meta": duoDeck = args[++i]; break;
        case "--apprendre-oracle": oracleLearn = args[++i]; break;
        case "--apprendre-fiches": sheetLearn = args[++i]; break;
        case "--oracle": oracleOverride = args[++i]; break;
        case "--oracle-depart": oracleStart = args[++i]; break;
        case "--decks-bons": goodDecksFile = args[++i]; break;
        case "--propositions-seules": proposalsOnly = true; break;
        case "--intuition": intuitionFile = args[++i]; break;
        case "--meta-equilibre": equilibrium = args[++i]; break;
        case "--recherche-large": eqWide = true; break;   // D-120 : meilleures réponses par la recherche systématique (decks bien reliés)
        case "--juge-reference": judgeRef = args[++i]; break;
        case "--banc-decisions-creer": benchCreate = args[++i]; break;
        case "--banc-decisions": benchMeasure = args[++i]; break;
        case "--banc-verifier": benchCheck = args[++i]; break;
        case "--journaux": benchJournals = args[++i]; break;
        case "--suites-joueur": benchRollout = args[++i]; break;
        case "--ecart": benchGap = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--premier-tri": benchFirst = int.Parse(args[++i]); break;
        case "--bon-sens": commonSense = args[++i]; break;
        case "--humain": humanGames = args[++i]; break;
        case "--fiches": sheets = args[++i]; break;
        case "--decisions": judgeDecisions = int.Parse(args[++i]); break;
        case "--suites": judgeRollouts = int.Parse(args[++i]); break;
        case "--paires-meta": eqPairs = int.Parse(args[++i]); break;
        case "--paires-verification": eqVerifyPairs = int.Parse(args[++i]); break;
        case "--verification-max": eqVerifyMax = int.Parse(args[++i]); break;
        case "--paires-affinage": eqRefinePairs = int.Parse(args[++i]); break;
        case "--orientation": cookFocus = args[++i].ToLowerInvariant() switch   // tout | precision | critique | autre
            {
                "tout" => SpamDrafter.Engines.Cooking.CookFocus.All,
                "precision" or "précision" => SpamDrafter.Engines.Cooking.CookFocus.Precision,
                "critique" => SpamDrafter.Engines.Cooking.CookFocus.Crit,
                "autre" => SpamDrafter.Engines.Cooking.CookFocus.Other,
                var x => throw new ArgumentException("Orientation inconnue : " + x),
            }; break;
        case "--exploiter": cookExploit = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--coherence-poids": cookCoherence = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // D-118 : poids de la cohérence dans la note du Cuisinier
        case "--coherence-min": eqMinCoherence = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--depart-joueurs": eqStartPlayers = true; break;
        case "--tours-equilibre": eqIterations = int.Parse(args[++i]); break;
        case "--cartes-par-tour": eqCards = int.Parse(args[++i]); break;
        case "--marge": eqMargin = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--controle": metaControl = args[++i]; break;
        case "--paires-controle": eqControlPairs = int.Parse(args[++i]); break;
        case "--couches": oracleHidden = args[++i]; break;
        case "--frein": oracleDecay = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--knowledge": knowledgeDir = args[++i]; break;
        case "--decks": decksDir = args[++i]; break;
        case "--seed": seed = ulong.Parse(args[++i]); break;
        case "--games": games = int.Parse(args[++i]); break;
        case "--list": list = true; break;
        case "--bench": bench = int.Parse(args[++i]); break;
        case "--tournament" or "--tournoi": tournament = int.Parse(args[++i]); break;
        case "--p1": p1Name = args[++i]; break;
        case "--evaluer" or "--evaluate": evaluate = true; break;
        case "--correlation": correlation = int.Parse(args[++i]); break;
        case "--cuisiner" or "--cook": cook = args[++i]; break;
        case "--test-cuisinier" or "--cook-test": cookTest = int.Parse(args[++i]); break;
        case "--banc-cuisinier": cookBench = args[++i]; break;   // D-120 étape 2 : point de comparaison du Cuisinier (dossier de sortie)
        case "--liens-avis": bondDir = args[++i]; break;   // 05/12/2026 : tenue des decks jugés (dossier juger/<version>) → liens-avis.csv
        case "--besoins": needsDir = args[++i]; break;   // D-120 étape 3 : besoins des cartes (brouillon des corrections) dans ce dossier
        case "--banc-liste": cookBenchList = args[++i]; break;
        case "--diag-oracle": diagOracle = args[++i]; break;
        case "--diag-joueurs": diagPlayers = args[++i]; break;   // avec --diag-oracle : rejouer les decks avec ces joueurs (« a|b »)
        case "--diag-cartes": diagCards = args[++i]; break;
        case "--diag-dependance": diagDep = args[++i]; break;   // banc.jsonl : 1re proposition rejouée sans la carte imposée      // noms des cartes à rejouer (« a;b »)   // D-120 : l'oracle range-t-il les decks des bancs comme le contrôle ?   // cartes du banc lues dans une liste JSON (« Carte » = identifiant)
        case "--besoins-poids": needsWeight = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--besoins-tolerance": needsTolerance = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;   // D-120 : victoires d'abord, puis besoins (0.05 = 5 points)
        case "--banc-cartes": cookBenchCards = int.Parse(args[++i]); break;   // 0 = toutes les cartes
        case "--banc-duels": cookBenchDuels = int.Parse(args[++i]); break;   // duels par proposition (4 ordres)
        case "--duels-test": cookGames = int.Parse(args[++i]); break;
        case "--reglage" or "--preset": cookPreset = args[++i]; break;
        case "--analyser" or "--analyse": analyse = true; break;
        case "--sans-meta" or "--no-meta": useMeta = false; break;
        case "--guide" or "--guided": guided = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--test-meta": metaTest = int.Parse(args[++i]); break;
        case "--cartes-imposees": metaCards = int.Parse(args[++i]); break;
        case "--classement-meta": metaRanking = args[++i]; break;
        case "--simule-contre-reel": simVsReal = args[++i]; break;
        case "--idees-victoire": ideas = args[++i]; break;
        case "--idees-parties": ideasPairs = int.Parse(args[++i]); break;   // D-116 : ajouter ce que montrent les duels
        case "--idees-numeros": ideasPick = args[++i]; break;
        case "--cuisiner-idee": ideaCook = args[++i]; break;
        case "--entrainement": training = args[++i]; break;
        case "--paires-meilleur": trainingBestPairs = int.Parse(args[++i]); break;
        case "--pieges-essai": trapTrial = args[++i]; break;   // D-117 partie B : essai sur les pièges validés ; --joueur-teste, --suites, --sortie
        case "--joueur-teste": trapPlayer = args[++i]; break;
        case "--decks-a-juger": judgeDecks = args[++i]; break;
        case "--decks-verification": checkDecks = args[++i]; break;   // D-118 : 40 decks du Cuisinier (30 avec --coherence-poids, 10 sans) à juger à l'aveugle ; --decks-bons decks déjà jugés   // D-118 : ~100 decks variés (Cuisinier, hasard, vrais joueurs) pour juger la cohérence ; --exclure fichier.json
        case "--coherence-decks": coherenceDecks = args[++i]; break;   // D-118 partie 2 : note de cohérence et idée de victoire de decks (JSON : [{Id, Rating, Deck:[{CardId, TalentId}]}])
        case "--astuces-parties": tipGames = args[++i]; break;   // D-118 : schémas du carnet détectés dans des parties (fichier de parties)
        case "--astuces-echantillon": tipSample = args[++i]; break;   // D-118 : situations où le carnet propose un autre coup que le Grand Joueur, decks jamais joués par l'utilisateur ; --seances, --parties n   // D-118 : schémas du carnet détectés dans des parties (fichier de parties)
        case "--duels-seances": sessionDuels = args[++i]; break;   // D-117 partie B : deux joueurs (--joueurs a,b) sur les match-ups des séances ; --paires n
        case "--rejuger-parties": rejudge = args[++i]; break;   // D-117 : parties de l'utilisateur rejugées ; --sortie banc.json   // D-117 : match-ups d'entraînement (joueurs.json) ; --sortie fichier   // étape 4 : méta.json des vrais joueurs ; avec --idees-numeros              // numéros de decks (1 = premier), séparés par des virgules
        case "--duels-moins-chers": cheapReps = int.Parse(args[++i]); break;
        case "--fiche" or "--sheet": analyse = true; sheet = true; break;
        case "--test-analyseur" or "--analyse-test": analyseTest = int.Parse(args[++i]); break;
        case "--rapport" or "--report": reportFile = args[++i]; break;
        case "--adversaires" or "--opponents": opponents = int.Parse(args[++i]); break;
        case "--paires" or "--pairs": pairs = int.Parse(args[++i]); break;
        case "--groupe" or "--field-seed": fieldSeed = ulong.Parse(args[++i]); break;
        case "--p2": p2Name = args[++i]; break;
        case "--topk": search = search with { TopK = int.Parse(args[++i]) }; break;
        case "--rollouts": search = search with { Rollouts = int.Parse(args[++i]) }; break;
        case "--horizon": search = search with { Horizon = int.Parse(args[++i]) }; break;
        case "--greedy-rest": search = search with { GreedyRest = true }; break;
        case "-h" or "--help": PrintHelp(); return 0;
        case "--elements": i++; break;   // orientation élémentaire du banc du Cuisinier (lu plus bas)
        default: names.Add(args[i]); break;
    }
}

knowledgeDir ??= FindKnowledgeDirectory();
string MetaPath(string p) => p == "" ? SyntheticMeta.DefaultPath(knowledgeDir!) : p;
if (knowledgeDir is null)
{
    Console.Error.WriteLine("Base de connaissances introuvable. Utilise --knowledge <dossier knowledge/version>.");
    return 2;
}
decksDir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpamDrafter", "decks");

var kb = SimKnowledge.Load(knowledgeDir);

// Decks de référence (D-050) : les decks sauvegardés cochés « référence », de la même version de SPAM.
var meta = !useMeta ? new List<NamedDeck>() : new DeckStore(decksDir).LoadAll()
    .Where(d => d.IsReference && d.Slots.Count == kb.Settings.CardsPerDeck && d.GameVersion == kb.GameVersion)
    .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
    .Select(d => new NamedDeck(d.Name, d.Slots.Select(x => new DuelSlot(x.CardId, x.TalentId)).ToList()))
    .ToList();
IReadOnlyList<NamedDeck>? MetaOrNull() => meta.Count >= 2 ? meta : null;

if (bondDir is not null)
{
    var set = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(bondDir, "situations.json"))).RootElement;
    var ratings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(bondDir, "avis.json"))).RootElement.GetProperty("Decks").EnumerateArray()
        .ToDictionary(x => x.GetProperty("Id").GetInt32(), x => x.GetProperty("Rating").GetString()!);
    var corrB = SpamDrafter.Engines.Cooking.CookNeeds.LoadCorrections(knowledgeDir);
    var rowsB = new List<string>();
    var detail = new List<string>();
    foreach (var d in set.GetProperty("Decks").EnumerateArray())
    {
        var id = d.GetProperty("Id").GetInt32();
        if (!ratings.TryGetValue(id, out var rating)) continue;
        var origin = d.GetProperty("Origin").GetString() ?? "";
        var imposedB = origin.StartsWith("carte:", StringComparison.Ordinal) ? new[] { origin[6..] } : [];
        var deck = d.GetProperty("Deck").EnumerateArray().Select(x => new DuelSlot(x.GetProperty("CardId").GetString()!,
            x.GetProperty("TalentId").ValueKind == System.Text.Json.JsonValueKind.Null ? null : x.GetProperty("TalentId").GetString())).ToList();
        var r = SpamDrafter.Engines.Cooking.DeckBond.Of(kb, deck, imposedB, corrB);
        var allIds = deck.Select(x => x.CardId).ToList();
        string Nm(int k) => kb.CardName(kb.Card(deck[k].CardId));
        detail.Add($"#{id} {rating} : " + string.Join(" · ", deck.Select((x, k) => Nm(k) + " (" + (x.TalentId ?? "-") + ")")));
        detail.Add("   éléments exploités : " + string.Join(" | ", deck.Select((x, k) => Nm(k) + " " + string.Join(",", SpamDrafter.Engines.Cooking.WideCook.Exploited(kb, x.CardId).Order()))));
        detail.AddRange(SpamDrafter.Engines.Cooking.CookNeeds.LinkParts(kb, deck, allIds, corrB).Where(x => x.From >= 0 && x.Value >= 0.005)
            .Select(x => $"   {Nm(x.From)} -> {Nm(x.To)} : {x.Kind} {x.Value:0.00}"));
        for (var k = 0; k < deck.Count; k++)
            if (SpamDrafter.Engines.Profiles.CardSheet.Of(kb, deck[k].CardId, deck[k].TalentId).LevelCost.Count > 0)
                detail.Add($"   rythme {Nm(k)} : {SpamDrafter.Engines.Cooking.CookNeeds.Satisfied(kb, deck, k, SpamDrafter.Engines.Cooking.NeedKind.Rythme, corrB):0.00} ← " + SpamDrafter.Engines.Cooking.CookNeeds.RhythmDetail(kb, deck, k));
        detail.Add("   tenue : " + string.Join(", ", r.Parts.Select(kv => $"{kv.Key} {kv.Value:0.##}")));
        // Signature de la carte imposée, don par don (−1 : elle n'a pas ce don).
        var profB = deck.Select(x => SpamDrafter.Engines.Cooking.CardGifts.Of(kb, x.CardId, x.TalentId, corrB)).ToList();
        var impB = deck.FindIndex(x => imposedB.Contains(x.CardId));
        var gifts = Enum.GetValues<SpamDrafter.Engines.Cooking.Gift>();
        var giftShare = gifts.Select(g => impB < 0 || !profB[impB].Gifts.Contains(g) ? -1
            : Enumerable.Range(0, deck.Count).Where(k => k != impB).Sum(k => SpamDrafter.Engines.Cooking.CardGifts.Benefit(g, profB[impB], profB[k], SpamDrafter.Engines.Cooking.CardGifts.Levels(profB, k))) / (deck.Count - 1)).ToList();
        if (impB >= 0) detail.Add("   dons de la carte imposée : " + string.Join(", ", gifts.Select((g, k) => (g, v: giftShare[k])).Where(x => x.v > -1).Select(x => $"{x.g} {x.v:0.00}")));
        // Par carte : ce que chaque carte tire des dons de la carte imposée, ses niveaux fournis par le deck, sa force critique.
        if (impB >= 0) detail.Add("   par carte : " + string.Join(" | ", Enumerable.Range(0, deck.Count).Where(k => k != impB).Select(k =>
            $"{Nm(k)} niveaux {SpamDrafter.Engines.Cooking.CardGifts.Levels(profB, k):0.00} critique {profB[k].CritPower:0.#} " +
            string.Join(" ", profB[impB].Gifts.Select(g => $"{g} {SpamDrafter.Engines.Cooking.CardGifts.Benefit(g, profB[impB], profB[k], SpamDrafter.Engines.Cooking.CardGifts.Levels(profB, k)):0.00}")))));
        if (rowsB.Count == 0) rowsB.Add("id;avis;tenue;liens;lien_faible;coherence;" + string.Join(";", r.Parts.Keys) + ";" + string.Join(";", gifts.Select(g => "don_" + g)));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        rowsB.Add($"{id};{rating};{r.Score.ToString("0.000", inv)};{SpamDrafter.Engines.Cooking.CookNeeds.Links(kb, deck, imposedB, corrB).ToString("0.000", inv)};" +
                  $"{SpamDrafter.Engines.Cooking.CookNeeds.LinksEach(kb, deck, imposedB, corrB).Min().ToString("0.000", inv)};" +
                  $"{SpamDrafter.Engines.Cooking.IdeaCook.JudgedCoherence(kb, deck).ToString("0.000", inv)};" + string.Join(";", r.Parts.Values.Select(v => v.ToString("0.###", inv))) + ";" + string.Join(";", giftShare.Select(v => v.ToString("0.###", inv))));
    }
    File.WriteAllLines(Path.Combine(bondDir, "liens-avis.csv"), rowsB);
    Console.WriteLine("Poids des dons (rareté) : " + string.Join(", ", Enum.GetValues<SpamDrafter.Engines.Cooking.Gift>().Select(g => $"{g} {SpamDrafter.Engines.Cooking.CardGifts.RarityWeight(kb, g):0.00}")));
    File.WriteAllLines(Path.Combine(bondDir, "liens-detail.txt"), detail);
    Console.WriteLine($"{rowsB.Count - 1} decks : {Path.Combine(bondDir, "liens-avis.csv")}");
    return 0;
}

if (needsDir is not null)
{
    // Refonte du Cuisinier, étape 3 (D-120) : besoins calculés de chaque carte (brouillon du fichier de corrections, tout « à vérifier »),
    // en clair pour l'utilisateur ; avec --banc-cuisinier <banc.jsonl> : note des besoins des propositions du point de comparaison.
    Directory.CreateDirectory(needsDir);
    var corr = SpamDrafter.Engines.Cooking.CookNeeds.LoadCorrections(knowledgeDir);
    var md = new List<string> { "| Carte | Besoins (poids 0 à 1, raison ; corrections comprises) |", "|---|---|" };
    foreach (var c in kb.Cards.OrderBy(c => kb.CardName(c), StringComparer.CurrentCulture))
    {
        var needs = SpamDrafter.Engines.Cooking.CookNeeds.Of(kb, c.Id, null, corr);
        md.Add($"| {kb.CardName(c)} | {(needs.Count == 0 ? "aucun" : string.Join(" ; ", needs.Select(n => $"{n.Kind} {n.Weight:0.##} ({n.Why})")))} |");
    }
    File.WriteAllLines(Path.Combine(needsDir, "besoins.md"), md);
    Console.WriteLine($"{kb.Cards.Count} cartes ({corr.Count} corrigées) : {Path.Combine(needsDir, "besoins.md")}");
    if (cookBench is not null && File.Exists(cookBench))
    {
        var lines = new List<string> { "carte;proposition;victoires;besoins;rythme_carte;detail_rythme;besoins_carte" };
        foreach (var l in File.ReadAllLines(cookBench).Where(l => l.Length > 0))
        {
            var r = System.Text.Json.JsonDocument.Parse(l).RootElement;
            var id = r.GetProperty("Carte").GetString()!;
            var n = 0;
            foreach (var p in r.GetProperty("Propositions").EnumerateArray())
            {
                n++;
                var deck = p.GetProperty("Deck").EnumerateArray().Select(x => new DuelSlot(x.GetProperty("CardId").GetString()!,
                    x.GetProperty("TalentId").ValueKind == System.Text.Json.JsonValueKind.Null ? null : x.GetProperty("TalentId").GetString())).ToList();
                var score = SpamDrafter.Engines.Cooking.CookNeeds.Score(kb, deck, [id], corr);
                var idx = deck.FindIndex(d => d.CardId == id);
                var rhythm = SpamDrafter.Engines.Cooking.CookNeeds.Satisfied(kb, deck, idx, SpamDrafter.Engines.Cooking.NeedKind.Rythme, corr);
                lines.Add(string.Join(";", r.GetProperty("NomCarte").GetString(), n,
                    p.GetProperty("Independant").GetDouble().ToString("0.000", System.Globalization.CultureInfo.InvariantCulture),
                    score.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), rhythm.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                    SpamDrafter.Engines.Cooking.CookNeeds.RhythmDetail(kb, deck, idx),
                    string.Join(" ", SpamDrafter.Engines.Cooking.CookNeeds.Of(kb, id, deck[idx].TalentId, corr).Select(nd =>
                        $"{nd.Kind}:{nd.Weight:0.00}x{SpamDrafter.Engines.Cooking.CookNeeds.Satisfied(kb, deck, idx, nd.Kind, corr):0.00}"))));
            }
        }
        File.WriteAllLines(Path.Combine(needsDir, "besoins-banc.csv"), lines, new System.Text.UTF8Encoding(true));
        Console.WriteLine($"Note des besoins du point de comparaison : {Path.Combine(needsDir, "besoins-banc.csv")}");
    }
    Console.WriteLine("FIN");
    return 0;
}

if (diagDep is not null)
{
    // Refonte (D-120) : la carte imposée sert-elle ? 1re proposition de chaque carte contre la méta, puis la même avec la carte
    // imposée remplacée par 4 cartes témoins (sans talent) ; dépendance = victoires avec − moyenne sans.
    var sd = SpamDrafter.Engines.SyntheticData.Load(knowledgeDir, kb);
    var metaDecks = sd.Meta.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    var player = sd.Intuition!.Player;
    var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    double Wins(IReadOnlyList<DuelSlot> d) => Enumerable.Range(0, 4).Average(r => SpamDrafter.Engines.Ranking.PlayerRanking.DeckVersusMeta(kb,
        d.Skip(r).Concat(d.Take(r)).ToList(), metaDecks, player, Math.Max(1, cookBenchDuels / 4 / (2 * metaDecks.Count)), 11000UL + (ulong)r).Score);
    Console.WriteLine("carte;avec;sans;dependance;deck");
    foreach (var l in File.ReadAllLines(diagDep).Where(l => l.Length > 0))
    {
        var r = System.Text.Json.JsonDocument.Parse(l).RootElement;
        var id = r.GetProperty("Carte").GetString()!;
        var p = r.GetProperty("Propositions")[0];
        var deck = p.GetProperty("Deck").EnumerateArray().Select(x => new DuelSlot(x.GetProperty("CardId").GetString()!,
            x.GetProperty("TalentId").ValueKind == System.Text.Json.JsonValueKind.Null ? null : x.GetProperty("TalentId").GetString())).ToList();
        var with = Wins(deck);
        var probes = ids.Where(c => deck.All(x => x.CardId != c)).Where((_, k) => k % 37 == 5).Take(4).ToList();
        var without = probes.Average(c => Wins(deck.Select(x => x.CardId == id ? new DuelSlot(c, null) : x).ToList()));
        Console.WriteLine($"{r.GetProperty("NomCarte").GetString()};{with.ToString("0.000", inv)};{without.ToString("0.000", inv)};{(with - without).ToString("0.000", inv)};{p.GetProperty("Nom").GetString()}");
    }
    return 0;
}

if (diagOracle is not null)
{
    // Refonte (D-120) : pour chaque carte, les decks proposés dans plusieurs bancs (« a.jsonl;b.jsonl ») avec leur contrôle ; on
    // compare l'estimation de l'oracle (contre la méta du Cuisinier) au contrôle par les duels.
    var sd = SpamDrafter.Engines.SyntheticData.Load(knowledgeDir, kb);
    var oracle = sd.Oracle ?? throw new InvalidOperationException("pas d'oracle");
    var dmeta = (sd.CookMeta ?? sd.Meta.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList()).ToList();
    var byCard = new Dictionary<string, Dictionary<string, (List<DuelSlot> Deck, double Control, string Name)>>();
    foreach (var file in diagOracle.Split(';'))
        foreach (var l in File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            var r = System.Text.Json.JsonDocument.Parse(l).RootElement;
            var name = r.GetProperty("NomCarte").GetString()!;
            var map = byCard.TryGetValue(name, out var m0) ? m0 : byCard[name] = new();
            foreach (var p in r.GetProperty("Propositions").EnumerateArray())
            {
                var deck = p.GetProperty("Deck").EnumerateArray().Select(x => new DuelSlot(x.GetProperty("CardId").GetString()!,
                    x.GetProperty("TalentId").ValueKind == System.Text.Json.JsonValueKind.Null ? null : x.GetProperty("TalentId").GetString())).ToList();
                map[string.Join("|", deck.Select(d => d.CardId + "/" + d.TalentId))] = (deck, p.GetProperty("Independant").GetDouble(), p.GetProperty("Nom").GetString()!);
            }
        }
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    if (diagPlayers is not null)
    {
        var players = diagPlayers.Split('|');   // « | » : un joueur peut contenir des « ; » (idee:astuces:…;sims=48)
        var wanted = diagCards?.Split(';').ToHashSet();
        var metaDecks = sd.Meta.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
        Console.WriteLine("carte;controle;" + string.Join(";", players) + ";deck");
        foreach (var (card, cdecks) in byCard)
        {
            if (wanted is not null && !wanted.Contains(card)) continue;
            foreach (var d in cdecks.Values.OrderByDescending(v => v.Control))
            {
                var rots = Enumerable.Range(0, 4).Select(r => (IReadOnlyList<DuelSlot>)d.Deck.Skip(r).Concat(d.Deck.Take(r)).ToList()).ToList();
                var vals = players.Select(pl => SpamDrafter.Engines.Evaluation.DeckEvaluator.EvaluateMany(kb, rots, SpamDrafter.Engines.Evaluation.ReferenceField.Of(metaDecks),
                    new SpamDrafter.Engines.Evaluation.EvaluationSettings { Player = pl, PairsPerOpponent = Math.Max(1, cookBenchDuels / 4 / (2 * metaDecks.Count)), Seed = 9000UL })
                    .Average(e => e.Score)).ToList();
                Console.WriteLine($"{card};{d.Control.ToString("0.000", inv)};{string.Join(";", vals.Select(v => v.ToString("0.000", inv)))};{d.Name}");
            }
        }
        return 0;
    }
    Console.WriteLine("carte;controle;oracle;deck");
    foreach (var (card, cdecks) in byCard)
        foreach (var d in cdecks.Values.OrderByDescending(v => v.Control))
        {
            // l'oracle voit l'ordre : moyenne sur les 4 ordres tournants, comme le contrôle
            var o = Enumerable.Range(0, 4).Average(r => oracle.Score(d.Deck.Skip(r).Concat(d.Deck.Take(r)).ToList(), dmeta));
            Console.WriteLine($"{card};{d.Control.ToString("0.000", inv)};{o.ToString("0.000", inv)};{d.Name}");
        }
    return 0;
}

if (cookBench is not null)
{
    // Refonte du Cuisinier, étape 2 (D-120) : point de comparaison. Pour chaque carte imposée seule, le Cuisinier tel que
    // l'application le lance par défaut (Meilleur plat, Équilibré, effort Normal, graine de l'application), durée comprise
    // (note comprise), puis une mesure indépendante de chaque proposition : 4 ordres tournants contre la méta (l'ordre pèse
    // à cause des IA, voir REFONTE1_ORDRE.md), joués par l'intuition. Une ligne JSON par carte ; reprise possible.
    var sd = SpamDrafter.Engines.SyntheticData.Load(knowledgeDir, kb);
    if (sd.Intuition is null || sd.Meta.Count < 2) { Console.Error.WriteLine("Il faut l'intuition et la méta synthétique des données."); return 2; }
    var needCorr = SpamDrafter.Engines.Cooking.CookNeeds.LoadCorrections(knowledgeDir);
    var coord = new SpamDrafter.Engines.Coordinator(kb, sd) { UseWideCook = !args.Contains("--ancienne-recherche"), CookWithOracle = args.Contains("--avec-oracle"), NeedsTolerance = needsTolerance, NeedsWeight = needsWeight, NeedCorrections = needCorr };
    // Orientation élémentaire (06/12/2026) : --elements water,nature
    if (Array.IndexOf(args, "--elements") is var ei and >= 0 && ei + 1 < args.Length) coord.CookElements = args[ei + 1].Split(',', StringSplitOptions.RemoveEmptyEntries);
    var metaDecks = sd.Meta.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    Directory.CreateDirectory(cookBench);
    var outFile = Path.Combine(cookBench, "banc.jsonl");
    var done = File.Exists(outFile)
        ? File.ReadAllLines(outFile).Where(l => l.Length > 0).Select(l => System.Text.Json.JsonDocument.Parse(l).RootElement.GetProperty("Carte").GetString()!).ToHashSet()
        : new HashSet<string>();
    var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
    if (cookBenchList is not null)   // liste JSON [{ "Carte": id, … }] (ex. les 30 cartes de réglage)
        ids = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cookBenchList)).RootElement.EnumerateArray().Select(e => e.GetProperty("Carte").GetString()!).ToList();
    else if (cookBenchCards > 0) ids =ids.OrderBy(id => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id))), StringComparer.Ordinal).Take(cookBenchCards).ToList();
    var perOpp = Math.Max(1, cookBenchDuels / 4 / (2 * metaDecks.Count));
    Console.WriteLine($"Banc du Cuisinier : {ids.Count} cartes ({done.Count} déjà faites), {perOpp * 2 * metaDecks.Count * 4} duels par proposition (4 ordres), joueur {sd.Intuition.Player}.");
    var k = 0;
    foreach (var id in ids)
    {
        k++;
        if (done.Contains(id)) continue;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var props = coord.GenerateAsync([new FixedCard(id)], SpamDrafter.Engines.Effort.Normal, SpamDrafter.Engines.Coordinator.AppSeed,
            focus: SpamDrafter.Engines.Cooking.CookFocus.All, exploit: 0.5).GetAwaiter().GetResult();
        var cookTime = sw.Elapsed.TotalSeconds;
        var rows = new List<object>();
        foreach (var p in props)
        {
            var rot = Enumerable.Range(0, 4).Select(r => p.Deck.Skip(r).Concat(p.Deck.Take(r)).ToList()).ToList();
            var res = rot.Select((d, r) => SpamDrafter.Engines.Ranking.PlayerRanking.DeckVersusMeta(kb, d, metaDecks, sd.Intuition.Player, perOpp, 7000UL + (ulong)r)).ToList();
            rows.Add(new
            {
                Deck = p.Deck.Select(x => new { x.CardId, x.TalentId }).ToList(),
                Nom = string.Join(" · ", p.Deck.Select(CardLabel)),
                Appli = p.Score, AppliMarge = p.Margin95,
                Ordres = res.Select(r => r.Score).ToList(),
                Independant = res.Average(r => r.Score), Erreurs = res.Sum(r => r.Errors),
                Coherence = SpamDrafter.Engines.Cooking.IdeaCook.JudgedCoherence(kb, p.Deck),
                DonsImposes = SpamDrafter.Engines.Cooking.CookPriorities.ImposedGiftsUsed(kb, p.Deck, [id]),
                Besoins = SpamDrafter.Engines.Cooking.CookNeeds.Score(kb, p.Deck, [id], needCorr),
                Liens = SpamDrafter.Engines.Cooking.CookNeeds.Links(kb, p.Deck, [id], needCorr),
                LienFaible = SpamDrafter.Engines.Cooking.CookNeeds.LinksEach(kb, p.Deck, [id], needCorr).Min(),
            });
        }
        var line = System.Text.Json.JsonSerializer.Serialize(new { Carte = id, NomCarte = kb.CardName(kb.Card(id)), Duree = cookTime, Propositions = rows });
        File.AppendAllText(outFile, line + "\n");
        Console.WriteLine($"{k}/{ids.Count} · {kb.CardName(kb.Card(id))} : cuisine {cookTime:0.0} s, {props.Count} propositions, total {sw.Elapsed.TotalSeconds:0} s");
    }
    Console.WriteLine("FIN");
    return 0;
}

if (policyCollect is not null)
{
    // Phase 18, lot C (D-102) : le joueur (la recherche) joue contre lui-même ; chaque décision est notée.
    var synthFile = SyntheticMeta.DefaultPath(knowledgeDir);
    var synthDecks = File.Exists(synthFile) ? SyntheticMeta.Load(synthFile, kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList() : [];
    var player = collectPlayer == "heuristique" && !args.Contains("--joueur") ? "recherche" : collectPlayer;
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    Console.WriteLine($"Journal de la politique : {collectDuels} parties dans {policyCollect}, joueur {player}, graine {seed}, " +
                      $"{synthDecks.Count} decks de méta, SPAM {kb.GameVersion}. Ctrl+C pour arrêter proprement.");
    var pres = SpamDrafter.Engines.Policy.PolicyCollection.Collect(kb, policyCollect, collectDuels, seed, synthDecks, player, collectThreads,
        r => Console.WriteLine($"  {r.Done}/{r.Total} parties · {r.GamesPerSecond:0.00} parties/s · reste {r.Remaining:hh\\:mm\\:ss} · erreurs {r.Errors}"), stop.Token,
        covering: allVsAll);
    Console.WriteLine($"{pres.Played} parties jouées ({pres.AlreadyDone} déjà présentes), {pres.Errors} erreur(s), {pres.Elapsed:hh\\:mm\\:ss}" +
                      (pres.Cancelled ? " : arrêté, relancer la même commande pour continuer." : "."));
    return pres.Errors == 0 ? 0 : 1;
}

if (calibrate is not null)
{
    // Phase 18, lot D : chance de gagner d'après la note à la main (--duels N : nombre de parties du journal utilisées).
    var journal = PolicyJournal.Read(calibrate).OrderBy(g => g.Index).Take(collectDuels).ToList();
    var fit = LeafCalibration.Fit(kb, journal, collectThreads);
    Console.WriteLine($"Note à la main : {journal.Count} parties, {fit.Positions} débuts de tour · échelle {fit.Scale:0} · biais {fit.Bias:0.000} · " +
                      $"erreur {fit.LogLoss:0.0000} · vainqueurs devinés {100 * fit.Accuracy:0.0} % · SPAM {kb.GameVersion}");
    return 0;
}

if (policyLearn is not null)
{
    // Phase 18, lot C (D-102) : apprend la politique (imitation des choix du journal) ; parties rejouées à chaque passage.
    var files = policyLearn.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var gamesRead = SpamDrafter.Simulator.Learning.PolicyJournal.Read(files);
    var hidden = oracleHidden.Split('x', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
    var settings = new SpamDrafter.Simulator.Learning.PolicyTrainerSettings
    {
        // --depart : apprendre à partir d'une politique existante (parties de contrôle fixes, comme dans la boucle).
        Start = loopStart is null ? null : PolicyNetwork.Load(loopStart), IsValidation = loopStart is null ? null : g => g.Index % 10 == 0,
        UseStudied = learnTarget != "choix",         // --cible choix : imiter le coup choisi même si le journal dit ce que pense la recherche
        Strength = learnStrength,
        Notions = learnNotions,
        OrderFree = args.Contains("--ordre-libre"),   // refonte, étape 6 : cartes rangées par carte, voisines décrites
        LearningRate = learnRate, Hidden = hidden, Epochs = passes, Seed = seed, WeightDecay = args.Contains("--frein") ? oracleDecay : 1e-4f,
        MaxThreads = collectThreads, Origin = $"politique {DateTime.Now:yyyy-MM-dd HH:mm} · {gamesRead.Count} parties · {string.Join(';', files.Select(Path.GetFileName))}",
    };
    Console.WriteLine($"Politique : {gamesRead.Count} parties lues · couches {string.Join('x', hidden)} · {passes} passages · graine {seed} · SPAM {kb.GameVersion}");
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var result = SpamDrafter.Simulator.Learning.PolicyTrainer.Train(kb, gamesRead, settings,
        new Progress<SpamDrafter.Simulator.Learning.PolicyEpoch>(e => Console.WriteLine(
            $"  passage {e.Epoch} : erreur d'apprentissage {e.TrainLoss:0.0000} · erreur de contrôle {e.ValidationLoss:0.0000} · " +
            $"même coup que le journal {100 * e.ValidationTop1:0.0} % (dans les 3 premiers : {100 * e.ValidationTop3:0.0} %) · {watch.Elapsed:hh\\:mm\\:ss}")));
    var output = learnOutput ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(files[0]))!, "politique.bin");
    result.Policy.Save(output);
    Console.WriteLine($"Meilleur passage : {result.BestEpoch} · {result.TrainGames} parties apprises ({result.TrainDecisions} décisions), " +
                      $"{result.ValidationGames} de contrôle ({result.ValidationDecisions} décisions) · politique enregistrée : {output}");
    // Repère : l'heuristique choisit-elle souvent le même coup que le journal ? (200 parties au plus)
    var (agree, agreeN) = SpamDrafter.Simulator.Learning.PolicyTrainer.Agreement(kb,
        gamesRead.OrderBy(g => g.Index).TakeLast(Math.Min(200, gamesRead.Count / 10 + 1)).ToList(),
        PlayerCatalog.Factory("heuristique")!);
    Console.WriteLine($"Repère : l'heuristique choisit le même coup que le journal dans {100 * agree:0.0} % des décisions ({agreeN} décisions).");
    return 0;
}

if (sheets is not null)
{
    // Phase R2 (D-112) : fiches des cartes (avec chaque talent possible si « --talents ») et tableau des Tox.
    var metaGroups = sheets == "meta" ? SyntheticMeta.Groups(SyntheticMeta.Load(SyntheticMeta.DefaultPath(knowledgeDir), kb)) : null;
    var wanted = sheets == "tout" ? kb.Cards.ToList()
        : metaGroups is not null ? metaGroups.SelectMany(g => g.Main.Deck).Select(d => kb.Card(d.CardId)).Distinct().ToList()
        : sheets.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => kb.Cards.FirstOrDefault(c => string.Equals(kb.CardName(c), n, StringComparison.OrdinalIgnoreCase) || c.Id == n)
                ?? throw new ArgumentException("Carte inconnue : " + n)).ToList();
    var sbF = new System.Text.StringBuilder();
    sbF.AppendLine($"# Fiches des cartes — SPAM {kb.GameVersion}");
    sbF.AppendLine();
    foreach (var c in wanted.OrderBy(c => kb.CardName(c)))
    {
        sbF.AppendLine("```");
        sbF.AppendLine(SpamDrafter.Engines.Profiles.SheetText.Card(kb, c.Id, null));
        sbF.AppendLine("```");
        sbF.AppendLine();
    }
    if (metaGroups is not null)
    {
        sbF.AppendLine("## Les Tox des trois premiers decks de la méta");
        sbF.AppendLine();
        foreach (var g in metaGroups.Take(3))
        {
            sbF.AppendLine("```");
            sbF.AppendLine(SpamDrafter.Engines.Profiles.SheetText.Deck(kb, g.Main.Deck));
            sbF.AppendLine("```");
            sbF.AppendLine();
        }
    }
    sbF.AppendLine("## Les Tox");
    sbF.AppendLine();
    sbF.AppendLine(SpamDrafter.Engines.Profiles.SheetText.ToxTable(kb));
    if (reportFile is not null) File.WriteAllText(reportFile, sbF.ToString()); else Console.WriteLine(sbF.ToString());
    return 0;
}

if (commonSense is not null || humanGames is not null)
{
    // Phase R1 (D-111) : fautes de bon sens. « --bon-sens heuristique=150,intuition=150,guide=10 » : chaque joueur contre
    // lui-même sur les decks de la méta ; « --humain <fichier> » : parties de l'utilisateur (page « Affronter » du Studio).
    var pol = Path.Combine(knowledgeDir, "meta", "politique.bin");
    var metaDecks = SyntheticMeta.Load(SyntheticMeta.DefaultPath(knowledgeDir), kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    var startSeed = args.Contains("--seed") ? seed : 1000;
    var tallies = new List<SpamDrafter.Engines.Evaluation.CommonSenseTally>();
    var sb = new System.Text.StringBuilder();
    sb.AppendLine($"# Audit du bon sens (phase R1) — SPAM {kb.GameVersion}, {DateTime.Now:dd/MM/yyyy HH:mm}");
    sb.AppendLine();
    foreach (var entry in (commonSense ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var cut = entry.LastIndexOf('=');
        var name = cut < 0 ? entry : entry[..cut];
        var count = cut < 0 ? 100 : int.Parse(entry[(cut + 1)..]);
        var (label, spec) = name switch
        {
            "intuition" => ("Intuition", "politique:" + pol),
            "guide" => ("Recherche guidée (48 suites)", $"guide:{pol};sims=48"),
            "heuristique" => ("Heuristique", "heuristique"),
            "raisonne" => ("Planificateur raisonné", "raisonne"),
            "guide-plan" => ("Recherche guidée avec plan (48 suites)", $"guide-plan:{pol};sims=48"),
            _ => (name, name),
        };
        var factory = Factory(spec);
        if (factory is null) { Console.Error.WriteLine("Joueur inconnu : " + name); return 2; }
        var watchC = System.Diagnostics.Stopwatch.StartNew();
        var played = SpamDrafter.Engines.Evaluation.CommonSenseAudit.SelfPlay(kb, metaDecks, factory, name, count, startSeed, collectThreads);
        var t = SpamDrafter.Engines.Evaluation.CommonSenseAudit.Audit(kb, played, (_, _) => label, collectThreads)[label];
        tallies.Add(t);
        Console.WriteLine($"{label} : {count} parties en {watchC.Elapsed.TotalSeconds:0} s, {t.SureTotal} fautes sûres, {t.Total} en tout.");
    }
    if (tallies.Count > 0)
    {
        sb.AppendLine("## Chaque joueur contre lui-même (decks de la méta)");
        sb.AppendLine();
        sb.AppendLine(SpamDrafter.Engines.Evaluation.CommonSenseAudit.Table(tallies));
    }
    if (humanGames is not null)
    {
        var hg = File.Exists(humanGames) ? SpamDrafter.Simulator.Learning.PolicyJournal.Read(humanGames) : [];
        var ht = SpamDrafter.Engines.Evaluation.CommonSenseAudit.Audit(kb, hg,
            (g, s) => s == 0 ? "Utilisateur" : "Grand Joueur contre l'utilisateur (" + g.Origin.Replace("humain:", "") + ")", collectThreads);
        sb.AppendLine($"## Parties de l'utilisateur ({hg.Count}) : gagnées {hg.Count(g => g.Winner == 0)}, perdues {hg.Count(g => g.Winner == 1)}");
        sb.AppendLine();
        if (ht.Count > 0) sb.AppendLine(SpamDrafter.Engines.Evaluation.CommonSenseAudit.Table(ht.Values.OrderBy(x => x.Player)));
        tallies.AddRange(ht.Values);
    }
    sb.AppendLine("## Exemples");
    sb.AppendLine();
    foreach (var t in tallies)
        foreach (var f in t.Examples)
            sb.AppendLine($"- {t.Player}, tour {f.Round} : {SpamDrafter.Engines.Evaluation.CommonSense.Label(f.Kind)} — {f.Detail}");
    Console.WriteLine(sb.ToString());
    if (reportFile is not null) File.WriteAllText(reportFile, sb.ToString());
    return 0;
}

if (benchCreate is not null)
{
    // Étape 1a (P-034) : banc des décisions qui comptent. Décisions tirées des journaux (--journaux a;b), chaque choix noté par des
    // parties jouées jusqu'au bout par --suites-joueur (défaut : l'intuition des données). Reprise : non (calcul d'une traite).
    if (benchJournals is null) { Console.Error.WriteLine("Il faut --journaux <journal[;autre]>."); return 2; }
    var spec = benchRollout ?? "politique:" + Path.Combine(knowledgeDir, "meta", "politique.bin");
    if (Factory(spec) is not { } rollFactory) { Console.Error.WriteLine("Joueur des suites inconnu : " + spec); return 2; }
    var bgames = PolicyJournal.Read(benchJournals.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .DistinctBy(g => (g.Index, g.Seed)).OrderBy(g => g.Index).ToList();
    var watchB = System.Diagnostics.Stopwatch.StartNew();
    var benchB = DecisionBench.Build(kb, bgames, rollFactory, $"suites {spec.Split(':')[0]} · {DateTime.Now:yyyy-MM-dd}", judgeDecisions,
        args.Contains("--seed") ? seed : 3101, benchFirst, judgeRollouts, threads: collectThreads, report: Console.WriteLine);
    DecisionBench.Save(benchCreate, benchB);
    Console.WriteLine(DecisionBench.Describe(benchB));
    Console.WriteLine($"Durée : {watchB.Elapsed.TotalMinutes:0.0} min ; fichier {benchCreate}.");
    return 0;
}

if (benchCheck is not null)
{
    // Étape 1a (P-034) : contre-vérification. Les choix gardés des décisions qui comptent (écart ≥ --ecart) sont rejoués par un
    // autre joueur pour les suites (--suites-joueur) ; accord = même meilleur choix que le banc.
    var benchV = DecisionBench.Load(benchCheck);
    if (benchV.GameVersion != kb.GameVersion) { Console.Error.WriteLine($"Banc fait pour SPAM {benchV.GameVersion}, base {kb.GameVersion}."); return 2; }
    var specV = benchRollout ?? "heuristique";
    if (Factory(specV) is not { } fV) { Console.Error.WriteLine("Joueur des suites inconnu : " + specV); return 2; }
    Console.WriteLine(DecisionBench.Describe(benchV));
    var wV = System.Diagnostics.Stopwatch.StartNew();
    var rV = DecisionBench.Recheck(kb, benchV, fV, benchGap, judgeRollouts, threads: collectThreads, report: Console.WriteLine);
    foreach (var g in new[] { 0.05, 0.10, 0.20 }.Where(g => g >= benchGap - 1e-9))
    {
        var sub = rV.Where(x => x.Gap >= g - 1e-9).ToList();
        if (sub.Count == 0) continue;
        Console.WriteLine($"  écart ≥ {100 * g:0} points : {sub.Count} décisions · même meilleur choix avec « {specV} » : {100.0 * sub.Count(x => x.Agree) / sub.Count:0} % · " +
                          $"avance moyenne du meilleur du banc : {100 * sub.Average(x => x.OtherGap):0.0} points");
    }
    Console.WriteLine($"Durée : {wV.Elapsed.TotalMinutes:0.0} min.");
    return 0;
}

if (benchMeasure is not null)
{
    // Étape 1a (P-034) : perte par décision de chaque joueur (--joueurs a,b,c) sur les décisions dont l'écart dépasse --ecart.
    var benchM = DecisionBench.Load(benchMeasure);
    if (benchM.GameVersion != kb.GameVersion) { Console.Error.WriteLine($"Banc fait pour SPAM {benchM.GameVersion}, base {kb.GameVersion}."); return 2; }
    Console.WriteLine(DecisionBench.Describe(benchM));
    var frB = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
    foreach (var name in rankingPlayers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (Factory(name) is not { } f) { Console.Error.WriteLine("Joueur inconnu : " + name); return 2; }
        var w = System.Diagnostics.Stopwatch.StartNew();
        var sc = DecisionBench.Measure(kb, benchM, name, f, benchGap, seed: 7, threads: collectThreads);
        Console.WriteLine($"  {name} : perte {(100 * sc.MeanRegret).ToString("0.0", frB)} ± {(100 * sc.Margin95).ToString("0.0", frB)} points par décision · " +
                          $"meilleur choix {(100 * sc.BestShare).ToString("0", frB)} % · {sc.Decisions} décisions · erreurs {sc.Errors} · {w.Elapsed.TotalSeconds:0} s");
    }
    return 0;
}

if (judgeRef is not null)
{
    // Lot G1 (piste « juge appris », KI-077) : journaux de la boucle (fichiers séparés par « ; ») et politique des suites (--depart).
    if (loopStart is null) { Console.Error.WriteLine("Il faut --depart <politique.bin> (la politique qui joue les parties jusqu'au bout)."); return 2; }
    var files = judgeRef.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var jgames = PolicyJournal.Read(files).DistinctBy(g => (g.Index, g.Seed)).OrderBy(g => g.Index).ToList();
    var jpolicy = PolicyNetwork.Load(loopStart);
    var watchG = System.Diagnostics.Stopwatch.StartNew();
    var measured = JudgeReference.Measure(kb, jgames, jpolicy, judgeDecisions, judgeRollouts, seed, threads: collectThreads, report: Console.WriteLine);
    var summary = JudgeReference.Summary(measured);
    Console.WriteLine(summary);
    Console.WriteLine($"Durée : {watchG.Elapsed.TotalMinutes:0} min.");
    if (learnOutput is not null)
    {
        File.WriteAllText(learnOutput, summary + Environment.NewLine + "partie;decision;choix;reference;recherche;choix recherche;choix politique" + Environment.NewLine +
            string.Join(Environment.NewLine, measured.Select(d => $"{d.Game};{d.Number};{string.Join(",", d.Options)};{string.Join(",", d.Reference.Select(v => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)))};" +
                $"{string.Join(",", d.SearchMean.Select(v => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)))};{d.Search};{d.Policy}")));
    }
    return 0;
}

if (equilibrium is not null)
{
    // Phase 21 (plan §0 bis.4) : méta par équilibre (decks + parts de jeu). Départ : méta des données + decks donnés par
    // --decks-bons (fichiers propositions.json séparés par « ; »). Reprise : relancer la même commande.
    var oldMetaPath = SyntheticMeta.DefaultPath(knowledgeDir);
    var oldMeta = File.Exists(oldMetaPath) ? SyntheticMeta.Load(oldMetaPath, kb) : [];
    var start = eqStartPlayers
        ? SyntheticMeta.Load(Path.Combine(knowledgeDir, "meta", "joueurs.json"), kb).Select((m, k) => new SpamDrafter.Engines.Meta.PoolDeck(m.Deck, $"joueurs {k + 1}")).ToList()
        : oldMeta.Select(m => new SpamDrafter.Engines.Meta.PoolDeck(m.Deck, "méta d'avant")).ToList();
    foreach (var f in (goodDecksFile ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var extra = System.Text.Json.JsonSerializer.Deserialize<SavedProposals>(File.ReadAllText(f)) ?? throw new InvalidDataException($"Fichier illisible : {f}");
        start.AddRange(extra.Decks.Select(d => new SpamDrafter.Engines.Meta.PoolDeck(d.Cards.Select(c => new DuelSlot(c.Card, c.Talent)).ToList(), "proposition " + Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(f))))));
    }
    var eqOracle = oracleOverride is null ? SpamDrafter.Engines.Oracle.DeckOracle.TryLoad(kb, knowledgeDir).Oracle : SpamDrafter.Engines.Oracle.DeckOracle.Load(kb, oracleOverride);
    var eqIntuition = intuitionFile is "aucune" ? null : SpamDrafter.Engines.Oracle.Intuition.TryLoad(kb, knowledgeDir).Intuition;
    var eqSettings = new SpamDrafter.Engines.Meta.EquilibriumSettings
    {
        Player = collectPlayer, Pairs = eqPairs, VerifyPairs = eqVerifyPairs, VerifyMax = eqVerifyMax, RefinePairs = eqRefinePairs, MinCoherence = eqMinCoherence, MaxIterations = eqIterations, CardsPerIteration = eqCards > 0 ? eqCards : null, Margin = eqMargin,
        Threads = collectThreads, Seed = seed,
        Cook = SpamDrafter.Engines.Coordinator.CookSettingsFor(SpamDrafter.Engines.Effort.Normal, eqOracle, eqIntuition) with { Proposals = 1, CoherenceWeight = cookCoherence, Focus = cookFocus, Exploit = cookExploit },
        // D-120 (04/12/2026) : meilleures réponses par la recherche systématique de l'application (decks toujours bien reliés).
        Oracle = eqWide ? eqOracle ?? throw new InvalidOperationException("--recherche-large demande l'oracle des données.") : null,
        Wide = eqWide ? new SpamDrafter.Engines.Cooking.WideCookSettings
        {
            Player = eqIntuition?.Player ?? "heuristique",
            NeedCorrections = SpamDrafter.Engines.Cooking.CookNeeds.LoadCorrections(knowledgeDir),
        } : null,
    };
    Console.WriteLine($"Méta par équilibre · SPAM {kb.GameVersion} · dossier {equilibrium} · joueur du tableau {collectPlayer} ({eqPairs} paire(s) par face-à-face) · " +
                      $"Cuisinier : {(eqOracle is null ? "sans oracle" : "oracle " + (eqOracle.Sha256 ?? "")[..Math.Min(12, (eqOracle.Sha256 ?? "").Length)])}, confirmation {(eqIntuition is null ? "heuristique" : "intuition")}{(eqWide ? ", recherche systématique (decks bien reliés)" : "")} · " +
                      $"{(eqCards > 0 ? eqCards : kb.Cards.Count)} cartes par tour · marge {100 * eqMargin:0.0} points · {eqIterations} tours au plus · graine {seed}");
    using var eqStop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; eqStop.Cancel(); Console.WriteLine("Arrêt demandé : l'état est enregistré, relancer la même commande pour continuer."); };
    var eqWatch = System.Diagnostics.Stopwatch.StartNew();
    SpamDrafter.Engines.Meta.EquilibriumMeta.SavedState eqState;
    try
    {
        eqState = SpamDrafter.Engines.Meta.EquilibriumMeta.Run(kb, equilibrium, eqSettings, start, m => Console.WriteLine($"[{DateTime.Now:HH:mm}] {m}"), eqStop.Token);
    }
    catch (OperationCanceledException) { Console.WriteLine("Arrêté."); return 1; }
    var finalMeta = SpamDrafter.Engines.Meta.EquilibriumMeta.FinalMeta(eqState, eqSettings);
    // Écart à l'équilibre : connu seulement si le dernier tour a cherché des meilleures réponses sans en garder aucune.
    var lastTried = eqState.Rounds.LastOrDefault(r => r.Tried > 0);
    var gapAll = eqState.Converged && eqState.Rounds.Count > 0
        ? Math.Max(eqState.Rounds[^1].Gap, lastTried is null ? double.NegativeInfinity : lastTried.BestResponse - 0.5)
        : double.NaN;
    var outMeta = learnOutput ?? Path.Combine(equilibrium, "synthetique.json");
    SyntheticMeta.Save(outMeta, kb, finalMeta, seed, eqState.Iteration, eqState.Converged, TimeSpan.FromMinutes(eqState.Rounds.Sum(r => r.Minutes)),
        "equilibre", double.IsNaN(gapAll) ? null : gapAll);
    var text = new List<string>
    {
        $"MÉTA PAR ÉQUILIBRE — SPAM {kb.GameVersion} · {DateTime.Now:dd/MM/yyyy HH:mm}",
        $"{eqState.Iteration} tour(s), {eqState.Pool.Count} decks essayés au total, {eqState.Rounds.Sum(r => r.Duels)} duels, {eqState.Rounds.Sum(r => r.Errors)} erreur(s), {eqState.Rounds.Sum(r => r.Minutes):0} min de calcul" +
        (eqState.Converged ? " · équilibre atteint (aucune meilleure réponse au-dessus de la marge)" : " · arrêt au nombre maximal de tours, équilibre NON atteint"),
        eqState.Converged
            ? $"Écart à l'équilibre : {100 * gapAll:0.0} points (marge visée : {100 * eqMargin:0.0})"
            : $"Écart à l'équilibre : inconnu (dernière meilleure réponse trouvée : {(lastTried is null ? "—" : $"{100 * lastTried.BestResponse:0.0} %")} contre la méta pondérée de son tour)",
        "",
        "Tours : decks · joués · écart dans le groupe · meilleures réponses essayées / rejouées / gardées · meilleure au premier tri → meilleure rejouée",
    };
    foreach (var r in eqState.Rounds)
        text.Add($"  tour {r.Iteration} : {r.Pool} decks · {r.Support} joués · {100 * r.Gap:0.0} pts · {r.Tried} / {r.Verified} / {r.Added} · " +
                 $"{(double.IsNaN(r.ScreenBest) ? "—" : $"{100 * r.ScreenBest:0.0} %")} → {(double.IsNaN(r.BestResponse) ? "—" : $"{100 * r.BestResponse:0.0} %")} · {r.Minutes:0} min");
    text.Add("");
    var (poolGap, poolBest) = SpamDrafter.Engines.Meta.EquilibriumMeta.GapAgainstPool(eqState, finalMeta);
    text.Add($"Méta livrée contre tous les decks essayés : le meilleur fait {100 * (0.5 + poolGap):0.0} % contre elle (tableau des face-à-face) · " +
             string.Join(" · ", poolBest.Select(x => kb.CardName(kb.Card(x.CardId)) + (x.TalentId is null ? "" : $" ({x.TalentId})"))));
    text.Add("");
    text.Add($"Méta livrée ({SyntheticMeta.Groups(finalMeta).Count} combinaisons de 4 cartes, {finalMeta.Count} versions, part ≥ {100 * eqSettings.MinShare:0} %" +
             (eqSettings.OneVariantPerCards ? ", une seule version par combinaison" : ", versions regroupées") + ") :");
    foreach (var g in SyntheticMeta.Groups(finalMeta))
        text.Add($"  {100 * g.Share!.Value:0.0} % · {100 * g.Main.Score:0.0} % contre la méta · {string.Join(" · ", g.Main.Deck.Select(x => kb.CardName(kb.Card(x.CardId)) + (x.TalentId is null ? "" : $" ({x.TalentId})")))}" +
                 (g.Versions > 1 ? $" (+ {g.Versions - 1} autre(s) version(s))" : "") + $" ({g.Main.FromCard})");
    if (metaControl is not null && oldMeta.Count > 0)
    {
        Console.WriteLine($"Contrôle : la nouvelle méta contre l'ancienne, joueur {metaControl}…");
        var (vs, vd, ve) = SpamDrafter.Engines.Meta.EquilibriumMeta.Versus(kb, finalMeta, oldMeta, metaControl, eqControlPairs, seed ^ 0xC0E7UL, collectThreads);
        text.Add("");
        text.Add($"Contrôle par {metaControl} : la nouvelle méta (pondérée) fait {100 * vs:0.0} % contre l'ancienne (parts égales) · {vd} duels, {ve} erreur(s).");
    }
    File.WriteAllLines(Path.Combine(equilibrium, "meta.txt"), text);
    foreach (var l in text) Console.WriteLine(l);
    Console.WriteLine($"Méta enregistrée : {outMeta} (à copier dans {oldMetaPath} après contrôle).");
    return eqState.Rounds.Sum(r => r.Errors) == 0 ? 0 : 1;
}

if (fidelity is not null)
{
    // Phase 19, lot D (D-104) : test de fidélité du classement des decks. Chaque juge note chaque deck contre les mêmes
    // adversaires (méta + decks au hasard), comme le Cuisinier ; on compare son classement à celui de la référence.
    if (cardReference is null && !proposalsOnly) { Console.Error.WriteLine("Il faut --reference <joueur> (le joueur le plus fort)."); return 2; }
    var metaFile = SyntheticMeta.DefaultPath(knowledgeDir);
    if (!File.Exists(metaFile)) { Console.Error.WriteLine($"Il faut la méta synthétique des données ({metaFile})."); return 2; }
    var fLoaded = SyntheticMeta.Load(metaFile, kb);
    var fMeta = fLoaded.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    var fCookMeta = SyntheticMeta.CookOpponents(fLoaded);   // méta pondérée par les parts, comme dans l'application
    var (oracle, oracleWarning) = oracleOverride is null
        ? SpamDrafter.Engines.Oracle.DeckOracle.TryLoad(kb, knowledgeDir)
        : (SpamDrafter.Engines.Oracle.DeckOracle.Load(kb, oracleOverride), null);
    if (oracleOverride is not null) Console.WriteLine($"Oracle de deck utilisé par le Cuisinier et le juge « oracle » : {oracleOverride}");
    // Confirmation du Cuisinier : intuition des données (meta/politique.bin) par défaut, un autre fichier, ou « aucune » (heuristique).
    SpamDrafter.Engines.Oracle.Intuition? fIntuition;
    if (intuitionFile is "aucune" or "heuristique") fIntuition = null;
    else if (intuitionFile is not null)
    {
        var copyDir = Path.Combine(Path.GetTempPath(), "spamdrafter-intuition-" + Environment.ProcessId);
        Directory.CreateDirectory(Path.Combine(copyDir, "meta"));
        File.Copy(intuitionFile, SpamDrafter.Engines.Oracle.Intuition.DefaultPath(copyDir), true);
        var (loaded, warn) = SpamDrafter.Engines.Oracle.Intuition.TryLoad(kb, copyDir);
        if (loaded is null) { Console.Error.WriteLine(warn); return 2; }
        fIntuition = loaded;
    }
    else fIntuition = SpamDrafter.Engines.Oracle.Intuition.TryLoad(kb, knowledgeDir).Intuition;
    Console.WriteLine("Confirmation du Cuisinier : " + (fIntuition is null ? "joueur heuristique" : fIntuition.Player));
    var judges = fidelityJudges.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    if (judges.Contains(DeckFidelity.OracleJudge) && oracle is null) { Console.Error.WriteLine("Juge « oracle » : pas d'oracle de deck dans les données. " + oracleWarning); return 2; }
    Directory.CreateDirectory(fidelity);
    string Name(string id) => kb.CardName(kb.Card(id));
    string Cards(IReadOnlyList<DuelSlot> d) => string.Join(" · ", d.Select(x => Name(x.CardId) + (x.TalentId is null ? "" : $" ({x.TalentId})")));

    // Propositions du Cuisinier (réglage Normal, avec l'oracle, contre la méta) pour des cartes imposées tirées au hasard :
    // gardées dans propositions.json (longues à refaire).
    var proposals = new List<FidelityDeck>();
    var propFile = Path.Combine(fidelity, "propositions.json");
    var propKey = $"{kb.GameVersion}|{fidelityProposals}|{seed}|{oracle?.Sha256}" + (fIntuition is null ? "" : "|" + fIntuition.Sha256)
        + "|" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("/", fCookMeta.Select(DeckFidelity.Key)))))[..16];   // autre méta : propositions refaites
    if (fidelityProposals > 0)
    {
        if (File.Exists(propFile) && System.Text.Json.JsonSerializer.Deserialize<SavedProposals>(File.ReadAllText(propFile)) is { } saved && saved.Key == propKey)
            proposals = saved.Decks.Select(d => new FidelityDeck(d.Name, d.Origin, d.Cards.Select(c => new DuelSlot(c.Card, c.Talent)).ToList())).ToList();
        else
        {
            var fRng = new Rng(seed * 31UL + 5);
            var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
            for (var i = 0; i < fidelityProposals; i++)
            {
                var card = ids[fRng.Next(0, ids.Count)];
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var fCook = GrandCuisinier.Cook(kb, [new FixedCard(card)],
                    SpamDrafter.Engines.Coordinator.CookSettingsFor(SpamDrafter.Engines.Effort.Normal, oracle, fIntuition) with { Seed = seed + (ulong)i, Meta = fCookMeta });
                if (fCook.Proposals.Count == 0) continue;
                proposals.Add(new FidelityDeck($"Cuisinier {i + 1:00} ({Name(card)})", "cuisinier", fCook.Proposals[0].Deck));
                Console.WriteLine($"Proposition {i + 1}/{fidelityProposals} ({Name(card)}) : {Cards(fCook.Proposals[0].Deck)} · {watch.Elapsed.TotalSeconds:0} s");
            }
            File.WriteAllText(propFile, System.Text.Json.JsonSerializer.Serialize(new SavedProposals(propKey,
                proposals.Select(p => new SavedDeck(p.Name, p.Origin, p.Deck.Select(x => new SavedSlot(x.CardId, x.TalentId)).ToList())).ToList())));
        }
    }
    if (proposalsOnly)
    {
        Console.WriteLine($"{proposals.Count} propositions du Cuisinier gardées dans {propFile}.");
        return 0;
    }
    if (cardReference is null) return 2;

    var fDecks = DeckFidelity.BuildDecks(kb, fMeta, fidelityVariants, fidelityRandom, seed, proposals);
    var field = DeckFidelity.BuildField(kb, fMeta, fidelityField, seed);
    Console.WriteLine($"Fidélité du classement des decks · SPAM {kb.GameVersion} · {fDecks.Count} decks ({string.Join(", ", fDecks.GroupBy(d => d.Origin).Select(g => $"{g.Count()} {g.Key}"))})" +
                      $" · {field.Count} adversaires ({fMeta.Count} méta + {fidelityField} au hasard) · {fidelityPairs} paire(s) par adversaire · graine {seed}");
    Console.WriteLine($"Référence : {cardReference} · juges : {string.Join(", ", judges)}");
    var results = new Dictionary<string, FidelityJudge>();
    foreach (var j in judges.Where(j => j != cardReference).Append(cardReference))   // la référence (la plus longue) en dernier
        results[j] = DeckFidelity.Judge(kb, fidelity, j, fDecks, field, fidelityPairs, seed, oracle, Console.WriteLine);

    var reference = results[cardReference];
    var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
    string F(double x, string f = "0.00") => double.IsNaN(x) ? "—" : x.ToString(f, fr);
    var text = new List<string>
    {
        $"FIDÉLITÉ DU CLASSEMENT DES DECKS — SPAM {kb.GameVersion} · {DateTime.Now:dd/MM/yyyy HH:mm}",
        $"Référence : {cardReference} (fidélité à elle-même : {F(DeckFidelity.Reliability(reference))}) · {fDecks.Count} decks · {field.Count} adversaires · {2 * fidelityPairs} duels par adversaire",
        "Spearman : accord des classements (1 = mêmes rangs, 0 = aucun lien). « Corrigé » : le même, une fois retiré le hasard des duels (estimation).",
        "Parmi les bons decks : le même accord, sur la moitié des decks que la référence juge la meilleure (là où le Cuisinier choisit).",
        "Têtes communes : part des 10 % meilleurs decks de la référence que le juge met aussi dans ses 10 % meilleurs.",
        "",
    };
    foreach (var j in judges.Where(j => j != cardReference))
    {
        var row = DeckFidelity.Compare(results[j], reference);
        text.Add($"{j} : Spearman {F(row.Spearman)} · parmi les bons decks {F(row.SpearmanGood)} ({row.GoodCount}) · corrigé {F(row.Corrected)} · fidélité à lui-même {F(row.Reliability)} · têtes communes {F(100 * row.TopShare, "0")} % ({row.TopCount} decks)" +
                 $" · {results[j].Duels} duels, {results[j].Errors} erreur(s), {F(results[j].Seconds / 60, "0")} min");
    }
    text.Add("");
    foreach (var j in judges.Where(j => j != cardReference))
    {
        var gaps = DeckFidelity.Gaps(results[j], reference);
        text.Add($"Plus grands désaccords de {j} avec la référence (rang en centiles : 0 = le plus faible, 100 = le plus fort) :");
        foreach (var g in gaps.Take(12))
            text.Add($"  {(g.RankGap > 0 ? "surestime" : "sous-estime")} {fDecks[g.Deck].Name} : rang {F(g.JudgeRank, "0")} contre {F(g.ReferenceRank, "0")}" +
                     $" (score {F(100 * g.JudgeScore, "0.0")} % contre {F(100 * g.ReferenceScore, "0.0")} %) — {Cards(fDecks[g.Deck].Deck)}");
        text.Add("");
    }
    text.Add("Score moyen par origine des decks (selon chaque juge) :");
    foreach (var g in Enumerable.Range(0, fDecks.Count).GroupBy(i => fDecks[i].Origin))
        text.Add($"  {g.Key} ({g.Count()}) : " + string.Join(" · ", results.Select(r => $"{(r.Key == cardReference ? "référence" : r.Key)} {F(100 * g.Average(i => r.Value.Scores[i]), "0.0")} %")));
    text.Add("");
    text.Add("Les 10 meilleurs decks selon la référence :");
    foreach (var i in Enumerable.Range(0, fDecks.Count).OrderByDescending(i => reference.Scores[i]).Take(10))
        text.Add($"  {F(100 * reference.Scores[i], "0.0")} % · {fDecks[i].Name} — {Cards(fDecks[i].Deck)}");
    File.WriteAllLines(Path.Combine(fidelity, "fidelite.txt"), text);
    var csv = new List<string> { "deck;origine;cartes;" + string.Join(";", results.Keys.Select(k => $"score {k};rang {k}")) };
    var ranks = results.ToDictionary(r => r.Key, r => Statistics.Ranks(r.Value.Scores));
    for (var i = 0; i < fDecks.Count; i++)
        csv.Add($"{fDecks[i].Name};{fDecks[i].Origin};{Cards(fDecks[i].Deck)};" + string.Join(";", results.Keys.Select(k => $"{F(100 * results[k].Scores[i], "0.0")};{F(ranks[k][i], "0")}")));
    File.WriteAllLines(Path.Combine(fidelity, "decks.csv"), csv, new System.Text.UTF8Encoding(true));
    foreach (var l in text) Console.WriteLine(l);
    return results.Values.Any(r => r.Errors > 0) ? 1 : 0;
}

if (ranking is not null || duoDeck is not null)
{
    // Phase 18, lot A (D-102) : contre la méta synthétique des données (decks en miroir pour le classement).
    var synthFile = SyntheticMeta.DefaultPath(knowledgeDir);
    var synth = File.Exists(synthFile) ? SyntheticMeta.Load(synthFile, kb) : [];
    var synthDecks = synth.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    if (ranking is not null)
    {
        var who = rankingPlayers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Console.WriteLine($"Classement : {string.Join(", ", who)} · {duelsPerPair} duels par paire · " +
            (allVsAll ? "banc tout contre tout" : "decks en miroir") + $" ({synthDecks.Count} decks de méta) · graine {seed} · SPAM {kb.GameVersion}");
        Func<string, string, bool>? wantedPairs = null;
        if (rankingPairs is not null)
        {
            var set = rankingPairs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.Split('-').Select(n => who[int.Parse(n) - 1]).ToArray()).ToList();
            wantedPairs = (a, b) => set.Any(s => (s[0] == a && s[1] == b) || (s[0] == b && s[1] == a));
        }
        var res = SpamDrafter.Engines.Ranking.PlayerRanking.Run(kb, ranking, who, duelsPerPair, seed, synthDecks, Console.WriteLine,
            factory: Factory, wanted: wantedPairs, allVsAll: allVsAll);
        if (allVsAll)
        {
            // Bilan par carte : où A joue nettement mieux ou moins bien que d'habitude contre B.
            string Name(string id) => kb.CardName(kb.Card(id));
            var lines = new List<string>();
            foreach (var p in res.Pairs.Where(p => p.Cards is not null))
            {
                var gaps = SpamDrafter.Engines.Ranking.PlayerRanking.CardGaps(p);
                lines.Add($"{p.A} contre {p.B} : {100 * p.ScoreA:0.0} % en moyenne ; {gaps.Count} cartes avec ≥ 40 duels (marge par carte ≈ ± {(gaps.Count == 0 ? 0 : 100 * gaps.Average(g => g.Margin)):0.0} points)");
                lines.Add("  Cartes où " + p.A + " joue moins bien (écart à sa moyenne) : " + string.Join(" · ", gaps.Take(8).Select(g => $"{Name(g.Card)} {100 * g.Gap:+0;-0} pts ({g.Games})")));
                lines.Add("  Cartes où " + p.A + " joue mieux : " + string.Join(" · ", gaps.AsEnumerable().Reverse().Take(8).Select(g => $"{Name(g.Card)} {100 * g.Gap:+0;-0} pts ({g.Games})")));
                lines.Add("");
            }
            File.WriteAllLines(Path.Combine(ranking, "cartes.txt"), lines);
            foreach (var l in lines) Console.WriteLine(l);

            if (cardReference is not null)
            {
                // Détecteur de cartes mal jouées (phase 19, lot B) : chaque joueur testé contre la référence, carte par carte.
                var review = SpamDrafter.Engines.Ranking.PlayerRanking.CardReview(res.Pairs, cardReference);
                var tested = review.SelectMany(r => r.ByPlayer.Keys).Distinct().Order(StringComparer.Ordinal).ToList();
                var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                string Pts(double x) => (100 * x).ToString("+0.0;-0.0", fr);
                var text = new List<string>
                {
                    $"CARTES MAL JOUÉES — référence : {cardReference} · SPAM {kb.GameVersion}",
                    "Écart : score du joueur testé contre la référence quand la carte est en jeu (dans l'un des deux decks), moins son score moyen.",
                    "Négatif = il fait moins bien que d'habitude avec cette carte en jeu. « à travailler » : z ≤ −3 ; « à surveiller » : z ≤ −2.",
                    "",
                };
                foreach (var verdict in new[] { "à travailler", "à surveiller" })
                {
                    var rows = review.Where(r => r.Verdict == verdict).ToList();
                    text.Add($"{char.ToUpper(verdict[0])}{verdict[1..]} ({rows.Count}) :");
                    foreach (var r in rows)
                        text.Add($"  {Name(r.Card)} : " + string.Join(" · ", r.ByPlayer.OrderBy(x => x.Key, StringComparer.Ordinal)
                            .Select(x => $"{x.Key} {Pts(x.Value.Gap)} pts ± {(100 * x.Value.Margin).ToString("0.0", fr)} (z {x.Value.Z.ToString("0.0", fr)}, {x.Value.Games / 4} face-à-face)")));
                    text.Add("");
                }
                File.WriteAllLines(Path.Combine(ranking, "cartes-a-travailler.txt"), text);
                var csv = new List<string> { "carte;nom;verdict;" + string.Join(";", tested.Select(t => $"{t} écart;{t} marge;{t} z;{t} face-à-face")) };
                foreach (var r in review)
                    csv.Add($"{r.Card};{Name(r.Card)};{r.Verdict};" + string.Join(";", tested.Select(t => r.ByPlayer.TryGetValue(t, out var g)
                        ? string.Join(";", (100 * g.Gap).ToString("0.0", fr), (100 * g.Margin).ToString("0.0", fr), g.Z.ToString("0.00", fr), (g.Games / 4).ToString(fr)) : ";;;")));
                File.WriteAllLines(Path.Combine(ranking, "cartes.csv"), csv, new System.Text.UTF8Encoding(true));
                foreach (var l in text) Console.WriteLine(l);
            }
        }
        Console.WriteLine();
        Console.WriteLine($"Elo (repère : {SpamDrafter.Engines.Ranking.PlayerRanking.Anchor} = {SpamDrafter.Engines.Ranking.PlayerRanking.AnchorElo:0}, marge à 95 %) :");
        foreach (var r in res.Rows) Console.WriteLine($"  {r.Player,-16} {r.Elo,7:0}   [{r.Low:0} ; {r.High:0}]");
        foreach (var w in res.Warnings) Console.WriteLine("  ⚠ " + w);
        Console.WriteLine($"Paires jouées : {res.PairsPlayed}, reprises : {res.PairsReused}. Fichier : {Path.Combine(ranking, "classement.json")}");
        if (res.Pairs.Any(p => p.Errors > 0)) return 1;
    }
    if (duoDeck is not null)
    {
        if (synthDecks.Count == 0) { Console.Error.WriteLine($"Il faut la méta synthétique des données ({synthFile})."); return 2; }
        // Decks séparés par « / », cartes par « ; », talent après « : » (« Tisseuse de Mots:Sursaut Vital;Ephial:Sac de crit;… / méta1 »).
        foreach (var spec in duoDeck.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            List<DuelSlot>? deck;
            if (spec.StartsWith("meta", StringComparison.OrdinalIgnoreCase) && int.TryParse(spec[4..], out var m) && m >= 1 && m <= synth.Count)
                deck = synth[m - 1].Deck.ToList();
            else
            {
                deck = new List<DuelSlot>();
                foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var bits = part.Split(':', 2, StringSplitOptions.TrimEntries);
                    var card = kb.Cards.FirstOrDefault(c => string.Equals(kb.CardName(c), bits[0], StringComparison.CurrentCultureIgnoreCase) || c.Id == bits[0]);
                    if (card is null) { Console.Error.WriteLine($"Carte introuvable : « {bits[0]} »."); return 2; }
                    string? talent = null;
                    if (bits.Length == 2 && bits[1] != "")
                    {
                        talent = card.Talents.FirstOrDefault(t => string.Equals(kb.AbilityName(t), bits[1], StringComparison.CurrentCultureIgnoreCase) || t == bits[1]);
                        if (talent is null) { Console.Error.WriteLine($"Talent introuvable pour {kb.CardName(card)} : « {bits[1]} »."); return 2; }
                    }
                    deck.Add(new DuelSlot(card.Id, talent));
                }
                if (deck.Count != kb.Settings.CardsPerDeck) { Console.Error.WriteLine($"Un deck doit avoir {kb.Settings.CardsPerDeck} cartes : « {spec} »."); return 2; }
            }
            var perOpponent = Math.Max(1, duelsPerPair / (2 * synthDecks.Count));
            var (score, margin, counted, duoErrors, elapsed) = SpamDrafter.Engines.Ranking.PlayerRanking.DeckVersusMeta(kb, deck, synthDecks, collectPlayer, perOpponent, seed);
            var label = string.Join(" · ", deck.Select(x => kb.CardName(kb.Card(x.CardId)) + (x.TalentId is { } t ? $" ({kb.AbilityName(t)})" : "")));
            Console.WriteLine($"{label} : {100 * score:0.0} % (± {100 * margin:0.0}) contre les {synthDecks.Count} decks de la méta · {counted} duels, joueur {collectPlayer} des deux côtés · {duoErrors} erreur(s) · {elapsed.TotalSeconds:0} s");
        }
    }
    return 0;
}

if (oracleDuels is not null)
{
    // D-098 : duels entre bons decks et leurs variantes (résultats seulement), pour apprendre l'oracle de deck.
    var synthFile = SyntheticMeta.DefaultPath(knowledgeDir);
    var genFile = OneCardGenerations.DefaultPath(knowledgeDir);
    if (!File.Exists(synthFile))
    {
        Console.Error.WriteLine($"Il faut la méta synthétique des données ({synthFile}).");
        return 2;
    }
    var goodMeta = SyntheticMeta.Load(synthFile, kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    // Générations à une carte : facultatives (sans elles, les bons decks sont la méta et ses variantes).
    var goodGens = File.Exists(genFile)
        ? OneCardGenerations.Load(genFile, kb).Values.SelectMany(l => l.Select(g => (IReadOnlyList<DuelSlot>)g.Deck)).ToList()
        : new List<IReadOnlyList<DuelSlot>>();
    if (goodDecksFile is not null)
    {
        // Phase 20 : propositions du Cuisinier (fichier de --propositions-seules) traitées comme des générations : l'oracle
        // apprend là où le Cuisinier choisit, y compris sur les decks qu'il surestime.
        var extra = System.Text.Json.JsonSerializer.Deserialize<SavedProposals>(File.ReadAllText(goodDecksFile))
                    ?? throw new InvalidDataException($"Fichier de decks illisible : {goodDecksFile}");
        goodGens.AddRange(extra.Decks.Select(d => (IReadOnlyList<DuelSlot>)d.Cards.Select(c => new DuelSlot(c.Card, c.Talent)).ToList()));
        Console.WriteLine($"{extra.Decks.Count} decks en plus lus dans {goodDecksFile}.");
    }
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    Console.WriteLine($"Duels pour l'oracle : {collectDuels} au total dans {oracleDuels}, joueur {collectPlayer}, graine {seed} " +
                      $"(bons decks : {goodMeta.Count} de la méta, {goodGens.Count} des générations). Ctrl+C pour arrêter proprement.");
    var ores = SpamDrafter.Engines.Oracle.OracleDuels.Collect(kb, oracleDuels, collectDuels, seed, goodMeta, goodGens, collectPlayer, collectThreads,
        r => Console.WriteLine($"  {r.Done}/{r.Total} duels · {r.DuelsPerSecond:0} duels/s · reste {r.Remaining:hh\\:mm\\:ss} · erreurs {r.Errors}"), stop.Token);
    Console.WriteLine($"{ores.Played} duels joués ({ores.AlreadyDone} déjà présents), {ores.Errors} erreur(s), {ores.Elapsed:hh\\:mm\\:ss}" +
                      (ores.Cancelled ? " : arrêté, relancer la même commande pour continuer." : "."));
    return ores.Errors == 0 ? 0 : 1;
}

if (sheetLearn is not null)
{
    // 04/12/2026 : oracle « fiches » appris sur les duels d'une ou plusieurs versions (chaque fichier lu avec ses données).
    var sets = new List<SpamDrafter.Engines.Oracle.SheetOracle.VersionDuels>();
    var parts = sheetLearn.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    for (var f = 0; f < parts.Length; f++)
    {
        var cut = parts[f].IndexOf('=');
        var vkb = cut < 0 ? kb : SimKnowledge.Load(parts[f][..cut]);
        var file = cut < 0 ? parts[f] : parts[f][(cut + 1)..];
        var duels = SpamDrafter.Engines.Oracle.DeckOracle.ReadJournalDuels(file, f * 10_000_000);
        sets.Add(new(vkb, duels));
        Console.WriteLine($"  {duels.Count} duels de SPAM {vkb.GameVersion} ({file})");
    }
    var hiddenS = oracleHidden.Split('x').Select(int.Parse).ToArray();
    var sset = new TrainerSettings { Epochs = passes, Seed = seed, Hidden = hiddenS, WeightDecay = oracleDecay,
        Origin = $"oracle fiches, {sets.Sum(s => s.Duels.Count)} duels (SPAM {string.Join(", ", sets.Select(s => s.Kb.GameVersion))})" };
    Console.WriteLine($"Apprentissage de l'oracle « fiches » : {SpamDrafter.Engines.Oracle.SheetOracle.DeckSize} chiffres par deck, couches {oracleHidden}, frein {oracleDecay}, {passes} passage(s), graine {seed}.");
    var (sheetOracle, sres) = SpamDrafter.Engines.Oracle.SheetOracle.Train(kb, sets, sset, new SyncProgress<EpochReport>(r =>
        Console.WriteLine($"  passage {r.Epoch} : erreur d'apprentissage {r.TrainLoss:0.0000} · erreur de contrôle {r.ValidationLoss:0.0000} · vainqueurs devinés (contrôle) {100 * r.ValidationAccuracy:0.0} %")));
    var sOut = learnOutput ?? "fiches.bin";
    sheetOracle.Save(sOut);
    Console.WriteLine($"Meilleur passage : {sres.BestEpoch} · {sres.TrainCount} exemples appris, {sres.ValidationCount} de contrôle · oracle enregistré : {sOut}");
    return 0;
}

if (oracleLearn is not null)
{
    // D-098 : apprend l'oracle de deck sur un ou plusieurs fichiers de duels (séparés par « ; »).
    try
    {
        var files = oracleLearn.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var played = new List<SpamDrafter.Engines.Oracle.PlayedDuel>();
        for (var f = 0; f < files.Length; f++) played.AddRange(SpamDrafter.Engines.Oracle.DeckOracle.ReadJournalDuels(files[f], f * 10_000_000));
        var start = oracleStart is null ? null : SpamDrafter.Engines.Oracle.DeckOracle.Load(kb, oracleStart).Network;
        // Avec un oracle de départ, ses couches cachées sont gardées (--couches est ignoré).
        var hidden = start is null ? oracleHidden.Split('x').Select(int.Parse).ToArray() : start.Layers.Skip(1).SkipLast(1).ToArray();
        if (start is not null) oracleHidden = string.Join("x", hidden);
        var oset = new TrainerSettings { Epochs = passes, Seed = seed, Hidden = hidden, WeightDecay = oracleDecay, Start = start,
            Origin = $"oracle de deck, {played.Count} duels ({string.Join(", ", files.Select(Path.GetFileName))})" +
                     (oracleStart is null ? "" : $", repris de {Path.GetFileName(oracleStart)}") + $", SPAM {kb.GameVersion}" };
        Console.WriteLine($"Apprentissage de l'oracle{(oracleStart is null ? "" : $" (repris de {oracleStart})")} : {played.Count} duels, couches {oracleHidden}, frein {oracleDecay}, {passes} passage(s), graine {seed}.");
        var (oracle, ores) = SpamDrafter.Engines.Oracle.DeckOracle.Train(kb, played, oset, new SyncProgress<EpochReport>(r =>
            Console.WriteLine($"  passage {r.Epoch} : erreur d'apprentissage {r.TrainLoss:0.0000} · erreur de contrôle {r.ValidationLoss:0.0000} · vainqueurs devinés (contrôle) {100 * r.ValidationAccuracy:0.0} %")));
        var outFile = learnOutput ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(files[0]))!, "oracle.bin");
        oracle.Save(outFile);
        Console.WriteLine($"Meilleur passage : {ores.BestEpoch} · {ores.TrainCount} exemples appris, {ores.ValidationCount} de contrôle (duels jamais vus) · oracle enregistré : {outFile}");
        Console.WriteLine($"Pour le livrer : le copier dans {SpamDrafter.Engines.Oracle.DeckOracle.DefaultPath(knowledgeDir)}, puis, s'il y a un pré-calcul des générations à une carte, le refaire (Studio, étape 4).");
        return 0;
    }
    catch (Exception e) when (e is InvalidDataException or FileNotFoundException or ArgumentException or FormatException or InvalidOperationException)
    {
        Console.Error.WriteLine(e.Message);
        return 2;
    }
}

if (tournament > 0)
{
    // Tournoi : chaque paire de joueurs s'affronte sur N duels (decks au hasard, miroir, places échangées).
    var players = new[] { "recherche", "heuristique", "rapide", "hasard" };
    Console.WriteLine($"Tournoi : {tournament} duels par paire, decks au hasard en miroir, graine {seed}.");
    Console.WriteLine("| A | B | Victoires A | Victoires B | Égalités | Erreurs | Score de A | Durée |");
    Console.WriteLine("|---|---|---|---|---|---|---|---|");
    var failed = 0;
    for (var i = 0; i < players.Length; i++)
        for (var j = i + 1; j < players.Length; j++)
        {
            var res = Bench.Run(kb, Factory(players[i])!, Factory(players[j])!, tournament, seed);
            failed += res.Errors;
            Console.WriteLine($"| {players[i]} | {players[j]} | {res.WinsA} | {res.WinsB} | {res.Draws} | {res.Errors} | " +
                              $"{100 * res.ScoreA:0.0} % (± {100 * res.Margin95:0.0}) | {res.Elapsed.TotalSeconds:0} s |");
        }
    return failed == 0 ? 0 : 1;
}

CookSettings? Preset(ulong s) => (cookPreset.ToLowerInvariant() switch
{
    "rapide" or "fast" => CookSettings.Fast with { Seed = s },
    "normal" or "default" => CookSettings.Default with { Seed = s },
    "precis" or "précis" or "precise" => CookSettings.Precise with { Seed = s },
    _ => null,
}) is { } c ? c with { Meta = MetaOrNull()?.Select(m => m.Deck).ToList(), Guided = guided ?? c.Guided, CoherenceWeight = cookCoherence, Focus = cookFocus, Exploit = cookExploit } : null;
string CardLabel(DuelSlot x) => kb.CardName(kb.Card(x.CardId)) + (x.TalentId is { } t ? $" ({kb.AbilityName(t)})" : " (sans talent)");

if (checkDecks is not null)
{
    // D-118 : vérification de la note de cohérence : decks du Cuisinier avec le poids de cohérence (3 sur 4) et sans (1 sur 4),
    // autour de cartes différentes ; aucun deck n'a plus de 2 cartes en commun avec un autre ni avec un deck déjà jugé.
    if (Preset(seed) is not { } csV) { Console.Error.WriteLine("Réglage inconnu."); return 2; }
    var rngV = new Rng(20261202);
    var others = new List<List<string>>();
    if (goodDecksFile is not null && File.Exists(goodDecksFile))
        foreach (var e in System.Text.Json.JsonDocument.Parse(File.ReadAllText(goodDecksFile)).RootElement.EnumerateArray())
            others.Add(e.GetProperty("Deck").EnumerateArray().Select(x => x.GetProperty("CardId").GetString()!).ToList());
    var chosenV = new List<(string Origin, IReadOnlyList<DuelSlot> Deck)>();
    bool FarV(IReadOnlyList<DuelSlot> d) => others.All(o => o.Intersect(d.Select(x => x.CardId)).Count() <= 2)
        && chosenV.All(c => c.Deck.Select(x => x.CardId).Intersect(d.Select(x => x.CardId)).Count() <= 2);
    foreach (var id in kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).OrderBy(_ => rngV.NextULong()).ToList())
    {
        var withC = chosenV.Count(c => c.Origin.EndsWith("avec")); var without = chosenV.Count - withC;
        if (withC >= 30 && without >= 10) break;
        var useC = withC < 30 && (without >= 10 || chosenV.Count % 4 != 3);
        var res = GrandCuisinier.Cook(kb, [new FixedCard(id)], csV with { Proposals = 3, CoherenceWeight = useC ? csV.CoherenceWeight : 0 });
        var pick = res.Proposals.Select(p => p.Deck).FirstOrDefault(FarV);
        if (pick is not null) chosenV.Add((useC ? "verif cuisinier avec" : "verif cuisinier sans", pick));
        Console.WriteLine($"{chosenV.Count}/40 · {kb.CardName(kb.Card(id))} ({(useC ? "avec" : "sans")}) : {(pick is null ? "trop proche" : $"gardé, cohérence {100 * SpamDrafter.Engines.Cooking.IdeaCook.JudgedCoherence(kb, pick):0} %")}");
    }
    var outV = chosenV.OrderBy(_ => rngV.NextULong()).Select(c => new { Origin = c.Origin, Deck = c.Deck.Select(x => new { CardId = x.CardId, TalentId = x.TalentId }).ToList() }).ToList();
    File.WriteAllText(checkDecks, System.Text.Json.JsonSerializer.Serialize(outV, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"{outV.Count} decks écrits dans {checkDecks}");
    Console.WriteLine("FIN");
    return 0;
}

if (judgeDecks is not null)
{
    // D-118 : un test de cohérence pour l'utilisateur : decks très différents (deux decks n'ont jamais plus de 2 cartes en commun).
    if (Preset(seed) is not { } csJ) { Console.Error.WriteLine("Réglage inconnu."); return 2; }
    var rngJ = new Rng(20261201);
    var chosenJ = new List<(string Origin, IReadOnlyList<DuelSlot> Deck)>();
    bool Distinct(IReadOnlyList<DuelSlot> d) => chosenJ.All(c => c.Deck.Select(x => x.CardId).Intersect(d.Select(x => x.CardId)).Count() <= 2);
    var cardsJ = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).OrderBy(_ => rngJ.NextULong()).ToList();
    // 1. Vrais joueurs pas encore jugés (exclus : decks déjà dans le fichier donné par --decks-bons, liste d'identifiants de cartes).
    var judged = new HashSet<string>();
    if (goodDecksFile is not null && File.Exists(goodDecksFile))
        foreach (var e in System.Text.Json.JsonDocument.Parse(File.ReadAllText(goodDecksFile)).RootElement.EnumerateArray())
            judged.Add(string.Join("|", e.GetProperty("Deck").EnumerateArray().Select(x => x.GetProperty("CardId").GetString()).Order(StringComparer.Ordinal)));
    foreach (var m in SyntheticMeta.Load(Path.Combine(knowledgeDir, "meta", "joueurs.json"), kb).OrderBy(_ => rngJ.NextULong()))
    {
        if (chosenJ.Count >= 15) break;
        if (judged.Contains(string.Join("|", m.Deck.Select(x => x.CardId).Order(StringComparer.Ordinal))) || !Distinct(m.Deck)) continue;
        chosenJ.Add(("joueurs", m.Deck));
    }
    // 2. Hasard : 4 cartes et des talents tirés au hasard.
    for (var tries = 0; chosenJ.Count < 40 && tries < 5000; tries++)
    {
        var ids = cardsJ.OrderBy(_ => rngJ.NextULong()).Take(4).ToList();
        var deck = ids.Select(id => { var t = kb.Card(id).Talents; return new DuelSlot(id, t.Count == 0 ? null : t[rngJ.Next(0, t.Count)]); }).ToList();
        if (Distinct(deck)) chosenJ.Add(("hasard", deck));
    }
    // 3. Cuisinier : autour de cartes différentes, jusqu'à 100 decks.
    foreach (var id in cardsJ)
    {
        if (chosenJ.Count >= 100) break;
        if (chosenJ.Count(c => c.Origin == "cuisinier" && c.Deck.Any(x => x.CardId == id)) > 0) continue;
        var res = GrandCuisinier.Cook(kb, [new FixedCard(id)], csJ with { Proposals = 3 });
        var pick = res.Proposals.Select(p => p.Deck).FirstOrDefault(Distinct);
        if (pick is not null) chosenJ.Add(("cuisinier", pick));
        Console.WriteLine($"{chosenJ.Count}/100 · {kb.CardName(kb.Card(id))} : {(pick is null ? "trop proche d'un autre deck" : "gardé")}");
    }
    var outJ = chosenJ.OrderBy(_ => rngJ.NextULong()).Select(c => new { Origin = c.Origin, Deck = c.Deck.Select(x => new { CardId = x.CardId, TalentId = x.TalentId }).ToList() }).ToList();
    File.WriteAllText(judgeDecks, System.Text.Json.JsonSerializer.Serialize(outJ, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"{outJ.Count} decks écrits dans {judgeDecks} ({string.Join(", ", chosenJ.GroupBy(c => c.Origin).Select(g => $"{g.Count()} {g.Key}"))})");
    Console.WriteLine("FIN");
    return 0;
}

if (cook is not null)
{
    // Phase 8, lot B : compléter une sélection de cartes (noms séparés par des virgules ; « Nom:Talent » pour imposer un talent).
    if (Preset(seed) is not { } cs) { Console.Error.WriteLine("Réglage inconnu (rapide, normal, precis)."); return 2; }
    var selection = new List<FixedCard>();
    // Séparateur « ; » si présent (certains noms contiennent une virgule, ex. « Sarah, Mélodie Marine »), sinon « , ».
    foreach (var part in cook.Split(cook.Contains(';') ? ';' : ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var bits = part.Split(':', 2, StringSplitOptions.TrimEntries);
        var card = kb.Cards.FirstOrDefault(c => string.Equals(kb.CardName(c), bits[0], StringComparison.CurrentCultureIgnoreCase) || c.Id == bits[0]);
        if (card is null) { Console.Error.WriteLine($"Carte introuvable : « {bits[0]} »."); return 2; }
        string? talent = null;
        if (bits.Length == 2)
        {
            talent = card.Talents.FirstOrDefault(t => string.Equals(kb.AbilityName(t), bits[1], StringComparison.CurrentCultureIgnoreCase) || t == bits[1]);
            if (talent is null) { Console.Error.WriteLine($"Talent introuvable pour {kb.CardName(card)} : « {bits[1]} »."); return 2; }
        }
        selection.Add(new FixedCard(card.Id, talent));
    }
    var last = -10;
    var res = GrandCuisinier.Cook(kb, selection, cs, progress: new Progress<CookProgress>(pr =>
    {
        var pct = (int)(pr.Fraction * 100);
        if (pct / 10 != last / 10) { last = pct; Console.Error.Write($"{pct} % "); }
    }));
    Console.Error.WriteLine();
    Console.WriteLine($"Grand Cuisinier : {res.DecksScreened} decks triés, {res.Duels} duels, {res.Elapsed.TotalSeconds:0} s " +
                      $"(tri {res.ScreenTime.TotalSeconds:0} s, confirmation {res.ConfirmTime.TotalSeconds:0} s ; réglage {cookPreset}, graine {seed}).");
    var n = 0;
    foreach (var pr in res.Proposals)
    {
        n++;
        Console.WriteLine($"Proposition {n} : {100 * pr.Confirmation.Score:0.0} % (± {100 * pr.Confirmation.Margin95:0.0}) contre {res.RandomOpponents} {(res.UsesMeta ? "decks de référence" : "adversaires au hasard")} et les autres candidats " +
                          $"[tri : {100 * pr.ScreenScore:0} %] [cohérence {100 * SpamDrafter.Engines.Cooking.IdeaCook.JudgedCoherence(kb, pr.Deck):0} %]");
        foreach (var x in pr.Deck) Console.WriteLine($"  - {CardLabel(x)}");
        if (cookFocus is not null)
        {
            Console.WriteLine($"  Orientation : {pr.Focus}");
            foreach (var l in SpamDrafter.Engines.Cooking.CookPriorities.Explain(kb, pr.Deck)) Console.WriteLine($"    {l}");
            Console.WriteLine("  Description :");
            foreach (var l in SpamDrafter.Engines.Cooking.CookPriorities.Describe(kb, pr.Deck)) Console.WriteLine($"    {l}");
            Console.WriteLine("  Tox conseillés :");
            foreach (var l in SpamDrafter.Engines.Analysis.SheetWriter.ToxAdvice(kb, pr.Deck)) Console.WriteLine($"    • {l}");
        }
    }
    return res.Proposals.Sum(p => p.Confirmation.Errors) == 0 ? 0 : 1;
}

if (cookTest > 0)
{
    // Phase 8, lot B : banc de test du Cuisinier (seuils D-049). Pour chaque sélection au hasard (1, 2 ou 3 cartes) :
    // deck généré contre la même sélection complétée au hasard, puis contre ses propres cartes avec des talents au hasard.
    // Duels joués par le joueur heuristique avec des graines jamais vues par le Cuisinier.
    if (Preset(1) is null) { Console.Error.WriteLine("Réglage inconnu (rapide, normal, precis)."); return 2; }
    var heur = PlayerCatalog.Factory("heuristique")!;
    var testRng = new Rng(seed);
    var ids = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToArray();
    Console.WriteLine($"Test du Cuisinier : {cookTest} sélections, réglage {cookPreset}, {cookGames} duels par mesure, graine {seed}.");
    Console.WriteLine("| # | Sélection | Durée | Contre complétion au hasard | Contre talents au hasard |");
    Console.WriteLine("|---|---|---|---|---|");
    int wc = 0, nc = 0, wt = 0, nt = 0, errs = 0;
    double dc = 0, dt = 0, maxTime = 0, totalTime = 0;
    for (var k = 0; k < cookTest; k++)
    {
        var count = 1 + k % 3;
        var sel = ids.OrderBy(_ => testRng.NextULong()).Take(count).Select(id => new FixedCard(id)).ToList();
        var cookSeed = testRng.NextULong();
        var benchSeed = testRng.NextULong();
        var res = GrandCuisinier.Cook(kb, sel, Preset(cookSeed));
        var best = res.Proposals[0].Deck;
        var vsRandom = Bench.Run(kb, heur, heur, cookGames, benchSeed, r => (best, GrandCuisinier.RandomCompletion(kb, sel, r)));
        var vsTalents = Bench.Run(kb, heur, heur, cookGames, benchSeed ^ 0x7A1E57UL, r => (best, GrandCuisinier.WithRandomTalents(kb, best, sel, r)));
        wc += vsRandom.WinsA; dc += vsRandom.Draws; nc += vsRandom.Counted;
        wt += vsTalents.WinsA; dt += vsTalents.Draws; nt += vsTalents.Counted;
        errs += vsRandom.Errors + vsTalents.Errors + res.Proposals.Sum(p => p.Confirmation.Errors);
        maxTime = Math.Max(maxTime, res.Elapsed.TotalSeconds);
        totalTime += res.Elapsed.TotalSeconds;
        Console.WriteLine($"| {k + 1} | {string.Join(", ", sel.Select(f => kb.CardName(kb.Card(f.CardId))))} | {res.Elapsed.TotalSeconds:0} s | " +
                          $"{100 * vsRandom.ScoreA:0.0} % | {100 * vsTalents.ScoreA:0.0} % |");
    }
    double Score(int w, double d, int n2) => n2 == 0 ? 0 : (w + d / 2) / n2;
    double Margin(double p, int n2) => n2 == 0 ? 1 : 1.96 * Math.Sqrt(p * (1 - p) / n2);
    var sc = Score(wc, dc, nc);
    var st = Score(wt, dt, nt);
    Console.WriteLine($"Ensemble : contre complétion au hasard {100 * sc:0.0} % (± {100 * Margin(sc, nc):0.0}) sur {nc} duels (seuil 65 %) · " +
                      $"contre talents au hasard {100 * st:0.0} % (± {100 * Margin(st, nt):0.0}) sur {nt} duels (seuil 55 %).");
    Console.WriteLine($"Durée de génération : moyenne {totalTime / cookTest:0} s, maximum {maxTime:0} s (seuil 120 s) · erreurs : {errs}.");
    return errs == 0 ? 0 : 1;
}

AnalysisSettings? AnalysisPreset(ulong s) => (cookPreset.ToLowerInvariant() switch
{
    "rapide" or "fast" => AnalysisSettings.Fast with { Seed = s },
    "normal" or "default" => AnalysisSettings.Default with { Seed = s },
    "precis" or "précis" or "precise" => AnalysisSettings.Precise with { Seed = s },
    _ => null,
}) is { } a ? a with { Meta = MetaOrNull() } : null;

if (cheapReps > 0)
{
    // Étape 1d (P-034) : des duels moins chers. Les decks des vrais joueurs (--meta-joueurs, défaut joueurs.json) contre eux-mêmes,
    // joueur --p1 (défaut : l'intuition). (1) Mêmes tirages pour tous les decks (graines communes) ou tirages indépendants : variance
    // de l'écart entre deux decks. (2) Course éliminatoire contre duels uniformes pour trouver les 5 meilleurs decks, comparés à une
    // vérité indépendante à 16 paires.
    var cdecks = SyntheticMeta.Load(Path.Combine(knowledgeDir, "meta", "joueurs.json"), kb).Select(m => m.Deck).ToList();
    var cplayer = p1Name == "hasard" ? "politique:" + Path.Combine(knowledgeDir, "meta", "politique.bin") : p1Name;
    var cfield = ReferenceField.Of(cdecks);
    var n = cdecks.Count;
    var cw = System.Diagnostics.Stopwatch.StartNew();
    double[] Run(int pairsC, ulong seedC, bool common)
    {
        if (common)
            return DeckEvaluator.EvaluateMany(kb, cdecks, cfield, new EvaluationSettings { Player = cplayer, PairsPerOpponent = pairsC, Seed = seedC, CollectStats = false })
                .Select(e => e.Score).ToArray();
        return cdecks.Select((d, k) => DeckEvaluator.EvaluateMany(kb, [d], cfield, new EvaluationSettings { Player = cplayer, PairsPerOpponent = pairsC,
            Seed = seedC + 1_000_003UL * (ulong)(k + 1), CollectStats = false })[0].Score).ToArray();
    }
    var truth = Run(16, 900_001, true);
    Console.WriteLine($"Vérité : {n} decks, 16 paires, {cw.Elapsed.TotalMinutes:0.0} min.");
    var crn = Enumerable.Range(0, cheapReps).Select(r => Run(1, 5000UL + (ulong)r * 7919UL, true)).ToList();
    Console.WriteLine($"Graines communes : {cheapReps} répétitions à 1 paire, {cw.Elapsed.TotalMinutes:0.0} min.");
    var ind = Enumerable.Range(0, cheapReps).Select(r => Run(1, 5000UL + (ulong)r * 7919UL, false)).ToList();
    Console.WriteLine($"Tirages indépendants : {cheapReps} répétitions à 1 paire, {cw.Elapsed.TotalMinutes:0.0} min.");
    double PairVar(List<double[]> reps)
    {
        var acc = 0.0; var cnt = 0;
        for (var a = 0; a < n; a++)
            for (var b = a + 1; b < n; b++)
            {
                var d = reps.Select(x => x[a] - x[b]).ToList();
                var m = d.Average();
                acc += d.Sum(v => (v - m) * (v - m)) / (d.Count - 1); cnt++;
            }
        return acc / cnt;
    }
    var vC = PairVar(crn); var vI = PairVar(ind);
    Console.WriteLine($"(1) Écart entre deux decks, 1 paire : écart type {100 * Math.Sqrt(vI):0.0} points (tirages indépendants) contre {100 * Math.Sqrt(vC):0.0} (graines communes) ; " +
                      $"duels économisés : × {vI / vC:0.00}.");
    // (2) Les 5 meilleurs. Chaque répétition = 1 paire pour tous les decks ; on en combine plusieurs (ordre tiré au hasard).
    var top = Enumerable.Range(0, n).OrderByDescending(k => truth[k]).Take(5).ToHashSet();
    var rngC = new Rng(77);
    double Overlap(IEnumerable<int> pick) => pick.Count(top.Contains) / 5.0;
    var reps = crn.Concat(ind).ToList();
    var trials = 400;
    foreach (var pc in new[] { 1, 2, 4, 8 }.Where(p => p <= reps.Count))
    {
        var ov = 0.0;
        for (var t = 0; t < trials; t++)
        {
            var use = reps.OrderBy(_ => rngC.NextULong()).Take(pc).ToList();
            ov += Overlap(Enumerable.Range(0, n).OrderByDescending(k => use.Average(x => x[k])).Take(5));
        }
        Console.WriteLine($"(2) Duels uniformes, {pc} paire(s) par deck : coût {n * pc} · 5 meilleurs retrouvés {100 * ov / trials:0} %");
    }
    // Course : tous à 1 paire, on garde la moitié, on double les paires, jusqu'à 6 decks.
    foreach (var keepShare in new[] { 0.5, 0.33 })
    {
        var ov = 0.0; var cost = 0.0;
        for (var t = 0; t < trials; t++)
        {
            var order = reps.OrderBy(_ => rngC.NextULong()).ToList();
            var sum = new double[n]; var used = new int[n]; var next = 0;
            var alive = Enumerable.Range(0, n).ToList(); var add = 1; var c = 0;
            while (true)
            {
                if (next + add > order.Count) break;
                foreach (var k in alive) { for (var q = 0; q < add; q++) sum[k] += order[next + q][k]; used[k] += add; c += add; }
                next += add;
                if (alive.Count <= 6) break;
                alive = alive.OrderByDescending(k => sum[k] / used[k]).Take(Math.Max(6, (int)Math.Ceiling(alive.Count * keepShare))).ToList();
                add = used[alive[0]];
            }
            ov += Overlap(alive.OrderByDescending(k => sum[k] / used[k]).Take(5)); cost += c;
        }
        Console.WriteLine($"(2) Course éliminatoire (garde {100 * keepShare:0} % à chaque tour) : coût moyen {cost / trials:0} · 5 meilleurs retrouvés {100 * ov / trials:0} %");
    }
    Console.WriteLine($"Coût = nombre de « deck × paire » (une paire = {2 * n} duels pour un deck). Durée totale {cw.Elapsed.TotalMinutes:0.0} min.");
    return 0;
}

if (sessionDuels is not null)
{
    // D-117 partie B : les deux joueurs de --joueurs s'affrontent sur les match-ups des séances d'entraînement. Pour chaque match-up
    // et chaque graine, deux duels : A tient le deck du Grand Joueur puis celui de l'utilisateur (B l'autre), sièges échangés.
    var planS = TrainingPlanFile.TryLoad(sessionDuels) ?? throw new InvalidOperationException("Séances illisibles : " + sessionDuels);
    var whoS = rankingPlayers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (whoS.Length != 2 || Factory(whoS[0]) is not { } fa || Factory(whoS[1]) is not { } fb) { Console.Error.WriteLine("--joueurs a,b (deux joueurs connus)"); return 2; }
    var pairsS = pairs > 1 ? pairs : 8;
    var jobs = planS.Matches.SelectMany(m => Enumerable.Range(0, pairsS).SelectMany(r => new[] { (M: m, R: r, AHoldsAi: true), (M: m, R: r, AHoldsAi: false) })).ToList();
    var scores = new System.Collections.Concurrent.ConcurrentBag<(int Id, double A)>();
    var wS = System.Diagnostics.Stopwatch.StartNew();
    var doneS = 0;
    Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = collectThreads }, job =>
    {
        var duelSeed = 0x5EA5UL ^ (ulong)(job.M.Id * 100_003 + job.R) * 0x9E3779B97F4A7C15UL;
        var aDeck = job.AHoldsAi ? job.M.AiDeck : job.M.HumanDeck;
        var bDeck = job.AHoldsAi ? job.M.HumanDeck : job.M.AiDeck;
        var aSeat = job.AHoldsAi ? 1 : 0;   // le Grand Joueur avait le siège 1 dans les séances
        var duel = new Duel(kb, aSeat == 0 ? aDeck : bDeck, aSeat == 0 ? bDeck : aDeck, duelSeed) { Log = { Enabled = false } };
        var pa = fa(duelSeed ^ 0x1234UL);
        var pb = fb(duelSeed ^ 0x5678UL);
        var res = DuelRunner.Play(duel, aSeat == 0 ? pa : pb, aSeat == 0 ? pb : pa);
        scores.Add((job.M.Id, res.Winner is null ? 0.5 : res.Winner == aSeat ? 1 : 0));
        var k = Interlocked.Increment(ref doneS);
        if (k % 20 == 0) Console.WriteLine($"   {k}/{jobs.Count} duels · {wS.Elapsed.TotalMinutes:0.0} min");
    });
    var allS = scores.Select(x => x.A).ToList();
    var meanS = allS.Average();
    var seS = Math.Sqrt(meanS * (1 - meanS) / allS.Count);
    Console.WriteLine($"{whoS[0]} contre {whoS[1]} sur {planS.Matches.Count} match-ups des séances : {100 * meanS:0.0} % ± {196 * seS:0.0} ({allS.Count} duels, {wS.Elapsed.TotalMinutes:0.0} min)");
    foreach (var g in scores.GroupBy(x => x.Id).OrderBy(g => g.Key))
        Console.WriteLine($"   séance {g.Key} : {100 * g.Average(x => x.A):0} %");
    Console.WriteLine("FIN");
    return 0;
}

if (coherenceDecks is not null)
{
    // Mesures d'exploration (réglage de la note de cohérence sur les decks jugés par l'utilisateur).
    string CoherenceTraits(IReadOnlyList<DuelSlot> d, SpamDrafter.Engines.Planning.VictoryIdea idea)
    {
        var sh = idea.Cards.Select(c => c.Sheet).ToList();
        var car = idea.Carriers.Select(c => c.Index).ToHashSet();
        var others = Enumerable.Range(0, d.Count).Where(i => !car.Contains(i)).ToList();
        double Best(int i, bool care) => car.Where(c => c != i && sh[c].Hits).Select(c => SpamDrafter.Engines.Cooking.IdeaCook.Serve(kb, sh[i], sh[c], care)).DefaultIfEmpty(0).Max();
        var spec = others.Count(i => Best(i, false) >= 0.5);
        var careOnly = others.Count(i => Best(i, true) >= 0.5 && Best(i, false) < 0.5);
        var elem = sh.GroupBy(s => s.Element).Max(g => g.Count());
        var elem2 = sh.SelectMany(s => s.AbilityElements).Distinct().Select(x => sh.Count(s => s.AbilityElements.Contains(x))).DefaultIfEmpty(1).Max();
        var total = idea.Cards.Sum(c => c.Total);
        var share = total <= 0 ? 0 : idea.Carriers.Sum(c => c.Total) / total;
        var serveSum = others.Sum(i => Math.Min(3, Best(i, false)));
        var levelFeed = others.Count(i => car.Any(c => sh[c].LevelWeight.Keys.Any(el => el == "*" ? sh[i].Generates.Count > 0 : sh[i].Generates.ContainsKey(el) || sh[i].Generates.ContainsKey("*"))));
        var hitters = sh.Count(s => s.Hits);
        var protectors = sh.Count(s => s.Taunts || s.Shields || s.HealPerTurn > 0 || s.GivesResistance > 0);
        return $"spec={spec} n={others.Count} careOnly={careOnly} elem={elem} elem2={elem2} share={share:0.00} total={total / 1000:0.0} serve={serveSum:0.00} levels={levelFeed} hitters={hitters} prot={protectors}";
    }
    using var docC = System.Text.Json.JsonDocument.Parse(File.ReadAllText(coherenceDecks));
    foreach (var e in docC.RootElement.EnumerateArray())
    {
        var deckC = e.GetProperty("Deck").EnumerateArray().Select(x => new DuelSlot(x.GetProperty("CardId").GetString()!,
            x.TryGetProperty("TalentId", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String ? t.GetString() : null)).ToList();
        var idea = SpamDrafter.Engines.Planning.VictoryIdea.Of(kb, deckC);
        var label = e.TryGetProperty("Rating", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.String ? r.GetString() : "?";
        var origin = e.TryGetProperty("Origin", out var o) ? o.GetString() : "";
        Console.WriteLine($"{e.GetProperty("Id")}	{label}	{origin}	{SpamDrafter.Engines.Cooking.IdeaCook.Coherence(kb, deckC):0.00}	liens {SpamDrafter.Engines.Cooking.IdeaCook.LinkCoherence(kb, deckC):0.00}	plan {SpamDrafter.Engines.Cooking.IdeaCook.PlanCoherence(kb, deckC):0.00}	porteurs {idea.Carriers.Count}	{string.Join(", ", deckC.Select(s => kb.CardName(kb.Card(s.CardId))))}	{CoherenceTraits(deckC, idea)}");
    }
    return 0;
}

if (tipSample is not null)
{
    // D-118 : parties du meilleur Grand Joueur entre decks de vrais joueurs que l'utilisateur n'a jamais pilotés ; on garde les
    // décisions où un schéma du carnet propose autre chose que ce qu'il a joué (fichier au format des pièges, pour « Juger »).
    var polA = Path.Combine(knowledgeDir, "meta", "politique.bin");
    var bestA = Factory(trapPlayer ?? $"idee:guide-plan:{polA};sims=48")!;
    var allDecks = SyntheticMeta.Load(Path.Combine(knowledgeDir, "meta", "joueurs.json"), kb).Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList();
    var usedA = new HashSet<int>();
    if (TrainingPlanFile.TryLoad(sessionDuels ?? Path.Combine(knowledgeDir, "..", "..", "studio", "entrainement", kb.GameVersion, "seances.json")) is { } planA)
        foreach (var m in planA.Matches) { usedA.Add(m.HumanIndex); usedA.Add(m.AiIndex); }
    var freeA = Enumerable.Range(0, allDecks.Count).Where(k => !usedA.Contains(k)).ToList();
    var gamesA = pairs > 1 ? pairs : 40;
    var rngA = new Rng(20261130);
    var jobsA = Enumerable.Range(0, gamesA).Select(g =>
    {
        var a = freeA[rngA.Next(0, freeA.Count)];
        int b; do b = freeA[rngA.Next(0, freeA.Count)]; while (b == a && freeA.Count > 1);
        return (Index: 900_000 + g, A: a, B: b, Seed: rngA.NextULong());
    }).ToList();
    var playedA = new SpamDrafter.Simulator.Learning.PolicyGame[jobsA.Count];
    Console.WriteLine($"{jobsA.Count} parties entre {freeA.Count} decks jamais pilotés par l'utilisateur…");
    Parallel.For(0, jobsA.Count, new ParallelOptions { MaxDegreeOfParallelism = collectThreads }, j =>
    {
        var job = jobsA[j];
        playedA[j] = SpamDrafter.Simulator.Learning.PolicyJournal.Play(kb, job.Index, job.Seed, allDecks[job.A], allDecks[job.B],
            bestA(job.Seed), bestA(job.Seed ^ 0xABCDEFUL), $"astuces:{job.A + 1}-{job.B + 1}");
    });
    var foundA = new List<(string Id, string Line, int GameIndex, int Number, int Player, int Played, int Proposed, string Text)>();
    foreach (var game in playedA)
    {
        var line = SpamDrafter.Simulator.Learning.PolicyJournal.ToLine(game);
        SpamDrafter.Simulator.Learning.PolicyJournal.ReplayNumbered(kb, game, (duel, options, chosen, number) =>
        {
            var hit = SpamDrafter.Engines.Planning.TipSchemas.Detect(duel, options).FirstOrDefault(h => h.Action is not null);
            if (hit is null) return;
            var k = -1;
            for (var q = 0; q < options.Count; q++) if (Equals(options[q], hit.Action)) { k = q; break; }
            if (k < 0 || k == chosen) return;
            if (hit.Id == "J3" && chosen >= 0 && SpamDrafter.Engines.Planning.TipSchemas.BoostChoices(duel, options).Any(x => Equals(x.Action, options[chosen]))) return;
            foundA.Add((hit.Id, line, game.Index, number, duel.CurrentPlayer, chosen, k, hit.Text));
        });
    }
    // Échantillon : au plus 4 situations par schéma, une seule par partie et par schéma, au hasard.
    var pickA = foundA.GroupBy(f => f.Id).SelectMany(g => g.GroupBy(f => f.GameIndex).Select(x => x.ElementAt(rngA.Next(0, x.Count())))
        .OrderBy(_ => rngA.Next(0, 1 << 30)).Take(4)).ToList();
    var trapsA = pickA.Select((f, i) => new
    {
        Id = i + 1, Game = f.Line, f.GameIndex, f.Number, f.Player,
        Choices = new[] { new { Options = f.Played < 0 ? Array.Empty<int>() : new[] { f.Played }, Win = 0.0, Precise = false },
                          new { Options = new[] { f.Proposed }, Win = 0.0, Precise = false } },
        Played = 0, Best = 1, Loss = 0.0, Note = $"{f.Id} · {f.Text}",
    }).ToList();
    var outA = learnOutput ?? tipSample;
    File.WriteAllText(outA, System.Text.Json.JsonSerializer.Serialize(new { GameVersion = kb.GameVersion, Origin = "carnet d'astuces (D-118)", Built = DateTime.Now, Traps = trapsA },
        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    foreach (var g in foundA.GroupBy(f => f.Id).OrderBy(g => g.Key))
        Console.WriteLine($"{g.Key} : {g.Count()} décisions où le carnet propose autre chose ({g.Select(f => f.GameIndex).Distinct().Count()} parties)");
    foreach (var f in pickA) Console.WriteLine($"  {f.GameIndex}:{f.Number} {f.Id} {f.Text}");
    Console.WriteLine($"{trapsA.Count} situations écrites dans {outA}");
    Console.WriteLine("FIN");
    return 0;
}

if (tipGames is not null)
{
    // D-118 : où les schémas du carnet proposent une action dans des parties, et ce que chaque camp a joué à la place.
    var hitsByTip = new Dictionary<string, (int Fired, int Same0, int N0, int Same1, int N1)>();
    foreach (var line in File.ReadLines(tipGames))
    {
        if (SpamDrafter.Simulator.Learning.PolicyJournal.TryParse(line) is not { } game) continue;
        SpamDrafter.Simulator.Learning.PolicyJournal.ReplayNumbered(kb, game, (duel, options, chosen, number) =>
        {
            foreach (var hit in SpamDrafter.Engines.Planning.TipSchemas.Detect(duel, options))
            {
                if (hit.Action is null) continue;
                var who = duel.CurrentPlayer;
                var same = chosen >= 0 && chosen < options.Count && (Equals(options[chosen], hit.Action)
                    || (hit.Id == "J3" && SpamDrafter.Engines.Planning.TipSchemas.BoostChoices(duel, options).Any(x => Equals(x.Action, options[chosen]))));
                var playedText = chosen < 0 || chosen >= options.Count ? "Finir le tour" : Describe(options[chosen]);
                Console.WriteLine($"{game.Index}:{number}	camp {who}	{hit.Id}	{(same ? "SUIVI" : "autre")}	{hit.Text}	| proposé : {Describe(hit.Action)}	| joué : {playedText}");
                var t = hitsByTip.GetValueOrDefault(hit.Id);
                t.Fired++;
                if (who == 0) { t.N0++; if (same) t.Same0++; } else { t.N1++; if (same) t.Same1++; }
                hitsByTip[hit.Id] = t;
            }
        });
    }
    foreach (var (id, t) in hitsByTip.OrderBy(x => x.Key))
        Console.WriteLine($"{id} : {t.Fired} fois ; camp 0 a joué la proposition {t.Same0}/{t.N0}, camp 1 {t.Same1}/{t.N1}");
    Console.WriteLine("FIN");
    return 0;

    static string Describe(DuelAction a) => a.Kind switch
    {
        ActionKind.Cast => $"{a.Cast!.Card} {a.Cast.Ability.Def.Id}" + (a.Cast.Target is null ? "" : $" -> {a.Cast.Target}"),
        ActionKind.Buy => $"Achat {a.Item!.AssetName} sur {a.Card}" + (a.Origin is null ? "" : $" ({a.Origin})"),
        ActionKind.Ban => $"Bannir {a.Item!.AssetName}",
        _ => a.Kind.ToString(),
    };
}

if (trapTrial is not null)
{
    // D-117 partie B : remesure, « voir plus loin » sur deux coups, et décisions du joueur testé sur chaque piège.
    var polT = Path.Combine(knowledgeDir, "meta", "politique.bin");
    var rollT = Factory(benchRollout ?? "idee:politique:" + polT)!;
    var testedT = Factory(trapPlayer ?? $"idee:guide-plan:{polT};sims=48")!;
    return TrapTrial.Run(kb, trapTrial, rollT, testedT, judgeRollouts, Math.Max(8, judgeRollouts / 16), 6, collectThreads, learnOutput ?? Path.ChangeExtension(trapTrial, ".essai.csv"));
}

if (rejudge is not null)
{
    // D-117 : chaque décision des parties de l'utilisateur (les siennes ET celles du Grand Joueur) est rejugée : chaque choix
    // possible est joué jusqu'au bout par le joueur des suites (défaut : le joueur rapide qui achète les Tox clés). Une erreur
    // nette du Grand Joueur (≥ 10 points de chance de gagner perdus) est un « piège » ; les coups de l'utilisateur sont jugés de
    // la même façon (il peut se tromper aussi). Le banc obtenu est enregistré (--sortie) pour être validé dans « Juger ».
    var gamesR = PolicyJournal.Read(rejudge);
    var specR = benchRollout ?? "idee:politique:" + Path.Combine(knowledgeDir, "meta", "politique.bin");
    if (Factory(specR) is not { } rollR) { Console.Error.WriteLine("Joueur des suites inconnu : " + specR); return 2; }
    var wR = System.Diagnostics.Stopwatch.StartNew();
    var benchR = DecisionBench.Build(kb, gamesR, rollR, $"parties de l'utilisateur · suites {specR.Split(':')[0]} · {DateTime.Now:yyyy-MM-dd}",
        1_000_000, args.Contains("--seed") ? seed : 4101, benchFirst, judgeRollouts, threads: collectThreads, report: Console.WriteLine, keepPlayed: true);
    var outR = learnOutput ?? Path.ChangeExtension(rejudge, ".banc.json");
    DecisionBench.Save(outR, benchR);
    int Chosen(BenchDecision d)
    {
        var played = gamesR.First(g => PolicyJournal.ToLine(g) == benchR.Games[d.Game]).Decisions[d.Number];
        for (var c = 0; c < d.Choices.Count; c++)
            if (played == PolicyJournal.EndTurn ? d.Choices[c].Options.Length == 0 : d.Choices[c].Options.Contains(played)) return c;
        return -1;
    }
    var rows = benchR.Decisions.Select(d => (D: d, C: Chosen(d))).Where(x => x.C >= 0).Select(x => (x.D, x.C, Loss: x.D.Regret(x.C))).ToList();
    foreach (var side in new[] { (0, "Vous"), (1, "Grand Joueur") })
    {
        var mine = rows.Where(r => r.D.Player == side.Item1).ToList();
        if (mine.Count == 0) continue;
        Console.WriteLine($"{side.Item2} : {mine.Count} décisions · perte moyenne {100 * mine.Average(r => r.Loss):0.0} points · " +
                          $"erreurs nettes (≥ 10 points) : {mine.Count(r => r.Loss >= 0.10)} · meilleur coup {100.0 * mine.Count(r => r.C == r.D.Best) / mine.Count:0} %");
    }
    var traps = rows.Where(r => r.D.Player == 1 && r.Loss >= 0.10).OrderByDescending(r => r.Loss).ToList();
    Console.WriteLine($"Pièges (erreurs nettes du Grand Joueur) : {traps.Count}.");
    foreach (var t in traps.Take(30)) Console.WriteLine($"  partie {t.D.Game + 1}, décision {t.D.Number} : {100 * t.Loss:0} points perdus");
    Console.WriteLine($"Banc enregistré : {outR} ({wR.Elapsed.TotalMinutes:0.0} min).");
    return 0;
}

if (training is not null)
{
    // D-117 : match-ups où le Grand Joueur faiblit, pour les parties de l'utilisateur. Matrice des face-à-face avec le joueur
    // rapide (intuition + Tox clés), puis confirmation de chaque match-up choisi avec le meilleur Grand Joueur.
    var decksT = SyntheticMeta.Load(training, kb);
    var gapsT = PlayerDeckGapFile.TryLoad(PlayerDeckGapFile.DefaultPath(knowledgeDir)) ?? throw new InvalidOperationException("Écarts simulé / réel absents : lancer d'abord --simule-contre-reel … --sortie meta/joueurs-simule.json.");
    var pol = Path.Combine(knowledgeDir, "meta", "politique.bin");
    var fast = "idee:politique:" + pol;
    var best = $"idee:guide-plan:{pol};sims=48";
    var fastPairs = pairs > 1 ? pairs : 16;
    var bestPairs = trainingBestPairs;
    var wT = System.Diagnostics.Stopwatch.StartNew();
    var evT = DeckEvaluator.EvaluateMany(kb, decksT.Select(m => m.Deck).ToList(), ReferenceField.Of(decksT.Select(m => m.Deck)),
        new EvaluationSettings { Player = fast, PairsPerOpponent = fastPairs, Seed = seed, CollectStats = false });
    var matrix = evT.Select(e => { var by = e.ScoreByOpponent(); return Enumerable.Range(0, decksT.Count).Select(k => by.GetValueOrDefault(k, 0.5)).ToArray(); }).ToArray();
    Console.WriteLine($"Matrice des face-à-face : {decksT.Count} decks, {fastPairs} paires, {wT.Elapsed.TotalMinutes:0.0} min.");
    var matches = TrainingPlanner.Choose(decksT, gapsT.Decks, matrix);
    var confirmed = new List<TrainingMatch>();
    foreach (var m in matches)
    {
        var ev = DeckEvaluator.Evaluate(kb, m.HumanDeck, ReferenceField.Of([m.AiDeck]),
            new EvaluationSettings { Player = best, PairsPerOpponent = bestPairs, Seed = seed ^ (ulong)m.Id, CollectStats = false });
        confirmed.Add(m with { BestHumanWin = ev.Score });
        Console.WriteLine($"{m.Id,2}. {m.Kind,-8} vous n° {m.HumanIndex + 1} contre lui n° {m.AiIndex + 1} : rapide {100 * m.FastHumanWin:0} %, meilleur {100 * ev.Score:0} % · {m.Why}");
    }
    var outT = learnOutput ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(training))!, "seances.json");
    new TrainingPlanFile(kb.GameVersion, DateTime.Now, fast.Split(':')[0], fastPairs, "idee:guide-plan", bestPairs, confirmed).Save(outT);
    Console.WriteLine($"Programme enregistré : {outT} ({confirmed.Count} séances, {wT.Elapsed.TotalMinutes:0.0} min).");
    return 0;
}

if (ideaCook is not null)
{
    // Étape 4 (P-034) : pour chaque deck choisi d'un fichier de méta, on donne SON porteur au Cuisinier par idée et au Cuisinier
    // actuel ; on mesure : cartes retrouvées du vrai deck, force (même juge pour les deux), cohérence calculée, temps.
    var decksC = SyntheticMeta.Load(ideaCook, kb);
    var pickC = ideasPick?.Split(',').Select(x => int.Parse(x.Trim()) - 1).ToList() ?? Enumerable.Range(0, decksC.Count).ToList();
    var pol = "politique:" + Path.Combine(knowledgeDir, "meta", "politique.bin");
    var judge = "idee:" + pol;
    var fieldC = decksC.Select(m => m.Deck).ToList();
    var (oracleC, _) = SpamDrafter.Engines.Oracle.DeckOracle.TryLoad(kb, knowledgeDir);
    string Names(IReadOnlyList<DuelSlot> d) => string.Join(", ", d.Select(x => kb.CardName(kb.Card(x.CardId)) + (x.TalentId is { } t ? $" [{kb.Text("Talent.Name." + t) ?? t}]" : "")));
    var finalSet = new EvaluationSettings { Player = judge, PairsPerOpponent = 4, Seed = seed ^ 0xF17A1UL, CollectStats = false };
    var rowsC = new List<(int K, int FoundNew, int FoundOld, double New, double Old, double CohNew, double CohOld, double SecNew, double SecOld)>();
    foreach (var k in pickC)
    {
        var real = decksC[k].Deck;
        var carrier = SpamDrafter.Engines.Planning.VictoryIdea.Of(kb, real).Carriers.FirstOrDefault()?.Sheet.CardId ?? real[0].CardId;
        var sel = new List<FixedCard> { new(carrier) };
        var resNew = IdeaCook.Cook(kb, sel, fieldC, new IdeaCookSettings { Player = judge, Seed = seed });
        var w = System.Diagnostics.Stopwatch.StartNew();
        var resOld = GrandCuisinier.Cook(kb, sel, CookSettings.Default with { Seed = seed, Meta = fieldC, Oracle = oracleC });
        var secOld = w.Elapsed.TotalSeconds;
        var bestNew = resNew.Best[0].Deck;
        var bestOld = resOld.Proposals[0].Deck;
        var ev = DeckEvaluator.EvaluateMany(kb, [bestNew, bestOld], ReferenceField.Of(fieldC), finalSet);
        int Found(IReadOnlyList<DuelSlot> d) => d.Count(x => x.CardId != carrier && real.Any(r => r.CardId == x.CardId));
        var foundNew = resNew.Best.Max(b => Found(b.Deck));
        rowsC.Add((k, foundNew, Found(bestOld), ev[0].Score, ev[1].Score, IdeaCook.Coherence(kb, bestNew), IdeaCook.Coherence(kb, bestOld), resNew.Elapsed.TotalSeconds, secOld));
        Console.WriteLine($"=== {k + 1}. porteur {kb.CardName(kb.Card(carrier))} · vrai deck : {Names(real)}");
        foreach (var b in resNew.Best) Console.WriteLine($"  idée ({kb.CardName(kb.Card(b.CarrierId))}) : {Names(b.Deck)} · course {100 * b.Score:0} % · cohérence {100 * b.Coherence:0} % · retrouvées {Found(b.Deck)}");
        Console.WriteLine($"  Cuisinier actuel : {Names(bestOld)}");
        Console.WriteLine($"  Juge commun (4 paires × 49) : par idée {100 * ev[0].Score:0.0} % · actuel {100 * ev[1].Score:0.0} % (± {100 * ev[0].Margin95:0.0}) ; " +
                          $"cohérence {100 * IdeaCook.Coherence(kb, bestNew):0} % / {100 * IdeaCook.Coherence(kb, bestOld):0} % ; temps {resNew.Elapsed.TotalSeconds:0} s / {secOld:0} s ; {resNew.Candidates} candidats, {resNew.Duels} duels");
    }
    Console.WriteLine();
    Console.WriteLine($"Bilan ({rowsC.Count} decks) : au moins 2 cartes retrouvées : par idée {rowsC.Count(r => r.FoundNew >= 2)} · actuel {rowsC.Count(r => r.FoundOld >= 2)} ; " +
                      $"force moyenne {100 * rowsC.Average(r => r.New):0.0} % / {100 * rowsC.Average(r => r.Old):0.0} % ; cohérence {100 * rowsC.Average(r => r.CohNew):0} % / {100 * rowsC.Average(r => r.CohOld):0} % ; " +
                      $"temps moyen {rowsC.Average(r => r.SecNew):0} s / {rowsC.Average(r => r.SecOld):0} s.");
    return 0;
}

if (ideas is not null)
{
    // Étape 2 (P-034) : idée de victoire calculée de chaque deck d'un fichier de méta (fiches des cartes, rien d'écrit par carte).
    var decksI = SyntheticMeta.Load(ideas, kb);
    var pickI = ideasPick?.Split(',').Select(x => int.Parse(x.Trim()) - 1).ToList() ?? Enumerable.Range(0, decksI.Count).ToList();
    IReadOnlyList<DeckEvaluation>? evI = null;
    if (ideasPairs > 0)
    {
        // Duels contre tous les decks du fichier, joués par l'intuition (ou --p1), statistiques relevées.
        var playerI = p1Name == "hasard" ? "politique:" + Path.Combine(knowledgeDir, "meta", "politique.bin") : p1Name;
        var setI = new EvaluationSettings { Player = playerI, PairsPerOpponent = ideasPairs, Seed = seed, CollectStats = true };
        evI = DeckEvaluator.EvaluateMany(kb, pickI.Select(k => decksI[k].Deck).ToList(), ReferenceField.Of(decksI.Select(m => m.Deck)), setI);
    }
    foreach (var (k, n) in pickI.Select((k, n) => (k, n)))
    {
        var m = decksI[k];
        Console.WriteLine($"=== {k + 1}. {string.Join(", ", m.Deck.Select(d => kb.CardName(kb.Card(d.CardId)) + (d.TalentId is null ? "" : " [" + (kb.Text("Talent.Name." + d.TalentId) ?? d.TalentId) + "]")))} · {m.FromCard}");
        var ideaI = SpamDrafter.Engines.Planning.VictoryIdea.Of(kb, m.Deck);
        Console.WriteLine(ideaI.Text());
        if (evI is not null) foreach (var l in ideaI.Observe(kb, evI[n])) Console.WriteLine("  ▸ " + l);
        Console.WriteLine();
    }
    return 0;
}

if (simVsReal is not null)
{
    // Étape 1b (P-034) : les decks des vrais joueurs (méta au format du projet, « score » = vrai taux de victoire) s'affrontent
    // tous (joueur --p1) ; on compare le classement simulé au classement réel. Un deck bien classé en vrai mais faible ici
    // signale un deck que le Grand Joueur joue mal, ou une règle mal simulée (à vérifier).
    var players = SyntheticMeta.Load(simVsReal == "" ? Path.Combine(knowledgeDir, "meta", "joueurs.json") : simVsReal, kb);
    var simPlayer = p1Name == "hasard" ? "politique:" + Path.Combine(knowledgeDir, "meta", "politique.bin") : p1Name;
    var fieldR = ReferenceField.Of(players.Select(m => m.Deck));
    var setR = new EvaluationSettings { Player = simPlayer, PairsPerOpponent = pairs, Seed = seed, CollectStats = false };
    var watchR = System.Diagnostics.Stopwatch.StartNew();
    var evalsR = DeckEvaluator.EvaluateMany(kb, players.Select(m => m.Deck).ToList(), fieldR, setR);
    // Tous les adversaires comptent pareil (choix de l'utilisateur : les decks de la méta des joueurs sont de force similaire).
    var rowsR = players.Select((m, k) => (Name: m.FromCard, Sim: evalsR[k].Score, Real: m.Score)).ToList();
    Console.WriteLine($"Simulé contre réel : {players.Count} decks de vrais joueurs entre eux, joueur « {simPlayer.Split(':')[0]} », {pairs} paire(s) par adversaire, " +
                      $"graine {seed}, {watchR.Elapsed.TotalMinutes:0.0} min, erreurs : {evalsR.Sum(e => e.Errors)}.");
    Console.WriteLine("| Deck | Simulé | Réel | Écart |");
    Console.WriteLine("|---|---|---|---|");
    foreach (var r in rowsR.OrderByDescending(r => r.Real))
        Console.WriteLine($"| {string.Join(", ", players[rowsR.IndexOf(r)].Deck.Select(d => kb.CardName(kb.Card(d.CardId))))} ({r.Name.Split(" · ")[1]}) | {100 * r.Sim:0} % | {100 * r.Real:0} % | {100 * (r.Sim - r.Real):+0;-0;0} |");
    Console.WriteLine($"Corrélation de Spearman simulé / réel : {Statistics.Spearman(rowsR.Select(r => r.Sim).ToList(), rowsR.Select(r => r.Real).ToList()):0.00} ({rowsR.Count} decks).");
    // Un deck de la méta peut être bon en moyenne (beaucoup de bons face-à-face, quelques très mauvais) ou constant (un peu
    // au-dessus de 50 % partout) : la moyenne seule ne suffit pas. Profil de chaque deck : part des face-à-face gagnés (≥ 50 %)
    // et pire face-à-face. Suspect : un deck de la méta qui perd en simulation contre la plupart des autres.
    var profiles = evalsR.Select((e, k) => (K: k, Avg: e.Score, Won: e.ScoreByOpponent().Where(o => o.Key != k).Average(o => o.Value >= 0.5 ? 1.0 : 0.0),
        Worst: e.ScoreByOpponent().Where(o => o.Key != k).Min(o => o.Value))).ToList();
    Console.WriteLine($"Écart type des moyennes simulées : {100 * Statistics.StdDev(rowsR.Select(r => r.Sim).ToList()):0} points.");
    var odd = profiles.Where(p => p.Won < 0.3).OrderBy(p => p.Won).ToList();
    if (learnOutput is not null)
    {
        // Pour la page « Affronter » : chaque deck des joueurs avec son écart simulé / réel (decks mal joués signalés).
        var gaps = profiles.OrderBy(p => p.K).Select(p => new PlayerDeckGap(p.K, players[p.K].Score, p.Avg, p.Won, p.Won < PlayerDeckGapFile.SuspectShare)).ToList();
        new PlayerDeckGapFile(kb.GameVersion, simPlayer.Split(':')[0], pairs, DateTime.Now,
            Statistics.Spearman(rowsR.Select(r => r.Sim).ToList(), rowsR.Select(r => r.Real).ToList()), gaps).Save(learnOutput);
        Console.WriteLine($"Écarts enregistrés : {learnOutput}");
    }
    Console.WriteLine($"Decks suspects (gagnent moins de 30 % de leurs face-à-face en simulation) : {odd.Count}.");
    foreach (var p in odd)
        Console.WriteLine($"  face-à-face gagnés {100 * p.Won:0} % · moyenne {100 * p.Avg:0} % · réel {100 * players[p.K].Score:0} % · {string.Join(", ", players[p.K].Deck.Select(d => kb.CardName(kb.Card(d.CardId))))}");
    return 0;
}

if (metaRanking is not null)
{
    // Phase 8, lot H : l'IA classe-t-elle les decks de référence comme les vrais joueurs ? Chaque deck affronte tous
    // les autres (joueur --p1), puis on compare ce classement aux taux de victoire réels (fichier « deck;pourcent »).
    if (meta.Count < 2) { Console.Error.WriteLine("Il faut au moins 2 decks de référence."); return 2; }
    var real = File.ReadAllLines(metaRanking).Skip(1).Select(l => l.Split(';')).Where(x => x.Length >= 2)
        .ToDictionary(x => x[0].Trim(), x => double.Parse(x[1], System.Globalization.CultureInfo.InvariantCulture));
    var player = p1Name == "hasard" ? "heuristique" : p1Name;
    var field = ReferenceField.Of(meta.Select(m => m.Deck));
    var settings = new EvaluationSettings { Player = player, PairsPerOpponent = pairs, Seed = seed, CollectStats = false };
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var evals = DeckEvaluator.EvaluateMany(kb, meta.Select(m => m.Deck).ToList(), field, settings);
    var rows = meta.Select((m, k) => (Name: m.Name, Sim: evals[k].Score, Real: real.FirstOrDefault(r => m.Name.StartsWith(r.Key + " ")).Value)).ToList();
    Console.WriteLine($"Classement des {meta.Count} decks de référence entre eux : joueur « {player} », {pairs} paire(s) par adversaire, graine {seed}, " +
                      $"{watch.Elapsed.TotalSeconds:0} s, erreurs : {evals.Sum(e => e.Errors)}.");
    Console.WriteLine("| Deck | Simulation | Réel |");
    Console.WriteLine("|---|---|---|");
    foreach (var r in rows.OrderByDescending(r => r.Sim)) Console.WriteLine($"| {r.Name.Split(" — ")[0]} | {100 * r.Sim:0} % | {r.Real:0} % |");
    var known = rows.Where(r => r.Real > 0).ToList();
    Console.WriteLine($"Corrélation de Spearman simulation / réel : {Statistics.Spearman(known.Select(r => r.Sim).ToList(), known.Select(r => r.Real).ToList()):0.00} " +
                      $"({known.Count} decks) · écart type des scores simulés : {100 * Statistics.StdDev(rows.Select(r => r.Sim).ToList()):0} %.");
    return 0;
}

if (buildMeta is not null)
{
    // Phase 8, lot I (D-052) : calcul de la méta synthétique, sans voir les decks de référence.
    var path = MetaPath(buildMeta);
    if (Preset(1) is not { } cs0) { Console.Error.WriteLine("Réglage inconnu (rapide, normal, precis)."); return 2; }
    var cards = kb.Cards.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
    if (metaSample > 0 && metaSample < cards.Count)
    {
        var r0 = new Rng(seed);
        cards = cards.OrderBy(_ => r0.NextULong()).Take(metaSample).Order(StringComparer.Ordinal).ToList();
    }
    var ms = new MetaSettings { Size = metaSize, MaxRounds = metaRounds, Seed = seed, Cards = cards, Cook = cs0 with { Proposals = 1, Meta = null } };
    IReadOnlyList<MetaDeck>? start = resume && File.Exists(path) ? SyntheticMeta.Load(path, kb) : null;
    Console.WriteLine($"Méta synthétique : {cards.Count} cartes de départ, méta de {metaSize} decks, {metaRounds} tour(s) au plus, " +
                      $"réglage {cookPreset}, graine {seed}{(start is null ? "" : $", reprise de {path}")}. Decks de référence : non utilisés.");
    var lastStep = "";
    var mres = SyntheticMeta.Build(kb, ms, start, progress: new SyncProgress<MetaProgress>(pr =>
    {
        var step = $"tour {pr.Round} : {pr.Step.Split(" (")[0]}";
        if (step != lastStep) { lastStep = step; Console.Error.WriteLine($"[{DateTime.Now:HH:mm}] {step}"); }
    }), roundDone: r =>
    {
        SyntheticMeta.Save(path, kb, r.Meta, seed, r.Round, false, r.Elapsed);
        Console.WriteLine($"Tour {r.Round} : {r.Candidates} candidats, {r.Kept}/{r.Meta.Count} decks gardés du tour précédent, " +
                          $"{r.Duels} duels, {r.Elapsed.TotalMinutes:0.0} min, erreurs : {r.Errors} (enregistré : {path}).");
    });
    SyntheticMeta.Save(path, kb, mres.Meta, seed, mres.Rounds[^1].Round, mres.Stable, mres.Elapsed);
    Console.WriteLine($"Méta {(mres.Stable ? "stable" : "non stable (tours épuisés)")} en {mres.Elapsed.TotalMinutes:0} min · erreurs : {mres.Errors}.");
    Console.WriteLine("| # | Score | Deck | Carte de départ |");
    Console.WriteLine("|---|---|---|---|");
    var idx = 0;
    foreach (var m in mres.Meta)
        Console.WriteLine($"| {++idx} | {100 * m.Score:0} % | {string.Join(", ", m.Deck.Select(CardLabel))} | {kb.CardName(kb.Card(m.FromCard))} |");
    return mres.Errors == 0 ? 0 : 1;
}

if (checkMeta is not null)
{
    // Phase 8, lot I : contrôle. Les decks de la méta synthétique contre les decks de référence (joueur heuristique).
    if (meta.Count < 2) { Console.Error.WriteLine("Il faut au moins 2 decks de référence (case « deck de référence »)."); return 2; }
    var synth = SyntheticMeta.Load(MetaPath(checkMeta), kb);
    var field = ReferenceField.Of(meta.Select(m => m.Deck));
    var check = new EvaluationSettings { Player = "heuristique", PairsPerOpponent = cookGames, Seed = seed ^ 0xC4EC7UL, CollectStats = false };
    var evals = DeckEvaluator.EvaluateMany(kb, synth.Select(m => m.Deck).Concat(meta.Select(m => m.Deck)).ToList(), field, check);
    var sEv = evals.Take(synth.Count).ToList();
    var rEv = evals.Skip(synth.Count).ToList();
    Console.WriteLine($"Contrôle : {synth.Count} decks de la méta synthétique contre les {meta.Count} decks de référence, {cookGames} paire(s) par adversaire, graine {seed}.");
    Console.WriteLine("| # | Contre la référence | Deck |");
    Console.WriteLine("|---|---|---|");
    for (var k = 0; k < synth.Count; k++)
        Console.WriteLine($"| {k + 1} | {100 * sEv[k].Score:0.0} % (± {100 * sEv[k].Margin95:0}) | {string.Join(", ", synth[k].Deck.Select(CardLabel))} |");
    Console.WriteLine($"Ensemble : méta synthétique {100 * sEv.Average(e => e.Score):0.0} % en moyenne contre la référence " +
                      $"(≥ 50 % : {sEv.Count(e => e.Score >= 0.5)}/{sEv.Count}) · decks de référence entre eux : {100 * rEv.Average(e => e.Score):0.0} % · " +
                      $"erreurs : {evals.Sum(e => e.Errors)}.");
    return evals.Sum(e => e.Errors) == 0 ? 0 : 1;
}

if (metaTest > 0)
{
    // Phase 8, lot F (critère de compétitivité, D-050) : pour N decks de référence, une de leurs cartes est imposée au
    // Cuisinier ; sa meilleure proposition et le vrai deck sont ensuite mesurés contre tous les decks de référence
    // (joueur heuristique, graines jamais vues par le Cuisinier). Critère : proposition ≥ 50 % et ≥ le vrai deck.
    if (meta.Count < 2) { Console.Error.WriteLine("Il faut au moins 2 decks de référence (case « deck de référence »)."); return 2; }
    if (Preset(1) is null) { Console.Error.WriteLine("Réglage inconnu (rapide, normal, precis)."); return 2; }
    var field = ReferenceField.Of(meta.Select(m => m.Deck));
    var check = new EvaluationSettings { Player = "heuristique", PairsPerOpponent = cookGames, Seed = seed ^ 0x7E57UL, CollectStats = false };
    // Lot I : avec --meta-synthetique, le Cuisinier ne voit PAS les decks de référence (il affronte la méta synthétique).
    // « hasard » : le Cuisinier affronte des decks au hasard (point de comparaison, sans méta du tout).
    var cookMeta = synthMeta is null ? Preset(1)!.Meta
        : synthMeta == "hasard" ? null
        : SyntheticMeta.Load(MetaPath(synthMeta), kb).Select(m => m.Deck).ToList();
    if (synthMeta is not null)
        Console.WriteLine(cookMeta is null ? "Le Cuisinier affronte des decks au hasard : il ne voit pas les decks de référence."
            : $"Le Cuisinier affronte la méta synthétique ({cookMeta.Count} decks) : il ne voit pas les decks de référence.");
    string Name(string id) => kb.CardName(kb.Card(id));
    Console.WriteLine($"Test contre la méta : {Math.Min(metaTest, meta.Count)} decks de référence, réglage {cookPreset}, " +
                      $"{meta.Count} adversaires × {cookGames} paire(s), graine {seed}.");
    Console.WriteLine("| Deck de référence | Carte imposée | Durée | Vrai deck | Proposition | Écart | Proposition |");
    Console.WriteLine("|---|---|---|---|---|---|---|");
    int ok50 = 0, okRef = 0, n = 0, errs = 0;
    double sumP = 0, sumR = 0, maxTime = 0;
    for (var k = 0; k < Math.Min(metaTest, meta.Count); k++)
    {
        var refDeck = meta[k];
        var imposed = Enumerable.Range(0, Math.Clamp(metaCards, 1, 3)).Select(j => refDeck.Deck[(k + j) % refDeck.Deck.Count].CardId).ToList();
        var card = imposed[0];
        var res = GrandCuisinier.Cook(kb, imposed.Select(c => new FixedCard(c)).ToList(), Preset(seed + (ulong)k)! with { Meta = cookMeta });
        var best = res.Proposals[0].Deck;
        var evals = DeckEvaluator.EvaluateMany(kb, [refDeck.Deck, best], field, check);
        errs += evals.Sum(e => e.Errors);
        var (r, p) = (evals[0].Score, evals[1].Score);
        n++; sumP += p; sumR += r; maxTime = Math.Max(maxTime, res.Elapsed.TotalSeconds);
        if (p >= 0.5) ok50++;
        if (p >= r) okRef++;
        Console.WriteLine($"| {refDeck.Name} | {string.Join(" + ", imposed.Select(Name))} | {res.Elapsed.TotalSeconds:0} s | {100 * r:0.0} % | {100 * p:0.0} % (± {100 * evals[1].Margin95:0}) | " +
                          $"{100 * (p - r):+0.0;-0.0} | {string.Join(", ", best.Select(x => Name(x.CardId)))} |");
    }
    Console.WriteLine($"Ensemble : proposition {100 * sumP / n:0.0} % en moyenne contre la méta (vrais decks : {100 * sumR / n:0.0} %) · " +
                      $"≥ 50 % : {ok50}/{n} · ≥ vrai deck : {okRef}/{n} · durée maximale {maxTime:0} s · erreurs : {errs}.");
    return errs == 0 ? 0 : 1;
}

if (analyseTest > 0)
{
    // Phase 8, lot C : banc de test de l'Analyseur. Pour N decks au hasard : rapport reproductible (deux analyses
    // identiques), puis le deck avec les talents conseillés contre le même deck avec des talents au hasard
    // (joueur heuristique, graines jamais vues par l'Analyseur).
    if (AnalysisPreset(1) is null) { Console.Error.WriteLine("Réglage inconnu (rapide, normal, precis)."); return 2; }
    var heur = PlayerCatalog.Factory("heuristique")!;
    var testRng = new Rng(seed);
    Console.WriteLine($"Test de l'Analyseur : {analyseTest} decks au hasard, réglage {cookPreset}, {cookGames} duels par mesure, graine {seed}.");
    Console.WriteLine("| # | Deck | Durée | Reproductible | Talents changés | Conseillés contre talents au hasard |");
    Console.WriteLine("|---|---|---|---|---|---|");
    int w = 0, cnt = 0, errs = 0, notSame = 0;
    double dr = 0, maxTime = 0, totalTime = 0;
    for (var k = 0; k < analyseTest; k++)
    {
        var deck = Bench.RandomDeck(kb, testRng);
        var aSeed = testRng.NextULong();
        var benchSeed = testRng.NextULong();
        var rep1 = GrandAnalyseur.Analyse(kb, deck, AnalysisPreset(aSeed));
        var same = true;
        if (k < 3)   // la double analyse coûte cher : vérifiée sur les 3 premiers decks
        {
            var rep2 = GrandAnalyseur.Analyse(kb, deck, AnalysisPreset(aSeed));
            same = Strip(ReportWriter.ToMarkdown(kb, rep1)) == Strip(ReportWriter.ToMarkdown(kb, rep2));
            if (!same) notSame++;
        }
        var advised = deck.Select((x, i) => x with { TalentId = rep1.Talents[i].Best }).ToList();
        var changed = advised.Where((x, i) => x.TalentId != deck[i].TalentId).Count();
        var none = new List<FixedCard>();
        var res = Bench.Run(kb, heur, heur, cookGames, benchSeed, r => (advised, GrandCuisinier.WithRandomTalents(kb, advised, none, r)));
        w += res.WinsA; dr += res.Draws; cnt += res.Counted;
        errs += res.Errors + rep1.Errors;
        maxTime = Math.Max(maxTime, rep1.Elapsed.TotalSeconds);
        totalTime += rep1.Elapsed.TotalSeconds;
        Console.WriteLine($"| {k + 1} | {string.Join(", ", deck.Select(x => kb.CardName(kb.Card(x.CardId))))} | {rep1.Elapsed.TotalSeconds:0} s | " +
                          $"{(k < 3 ? (same ? "oui" : "NON") : "—")} | {changed} | {100 * res.ScoreA:0.0} % |");
    }
    var sc = cnt == 0 ? 0 : (w + dr / 2) / cnt;
    Console.WriteLine($"Ensemble : talents conseillés contre talents au hasard {100 * sc:0.0} % (± {100 * 1.96 * Math.Sqrt(sc * (1 - sc) / Math.Max(cnt, 1)):0.0}) " +
                      $"sur {cnt} duels (seuil 55 %).");
    Console.WriteLine($"Durée d'une analyse : moyenne {totalTime / analyseTest:0} s, maximum {maxTime:0} s · rapports différents : {notSame} · erreurs : {errs}.");
    return errs == 0 && notSame == 0 ? 0 : 1;

    // La ligne « Méthode » contient la durée, qui change d'une fois à l'autre.
    static string Strip(string md) => string.Join("\n", md.Split('\n').Where(l => !l.Contains(" duels simulés (SPAM")));
}

if (correlation > 0)
{
    // Phase 8, lot A : le classement des decks par le joueur « rapide » ressemble-t-il à celui du joueur « heuristique » ?
    var field = ReferenceField.Random(kb, opponents, fieldSeed);
    var deckRng = new Rng(seed);
    var decksToRank = Enumerable.Range(0, correlation).Select(_ => (IReadOnlyList<DuelSlot>)Bench.RandomDeck(kb, deckRng)).ToList();
    Console.WriteLine($"Corrélation des classements : {correlation} decks au hasard (graine {seed}), groupe de {opponents} adversaires " +
                      $"(graine {fieldSeed}), {pairs} paire(s) par adversaire.");
    double[] Scores(string player, ulong evalSeed, out double seconds, out int errs)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var settings = new EvaluationSettings { Player = player, PairsPerOpponent = pairs, Seed = evalSeed, CollectStats = false };
        var evals = decksToRank.Select(d => DeckEvaluator.Evaluate(kb, d, field, settings)).ToList();
        seconds = watch.Elapsed.TotalSeconds;
        errs = evals.Sum(e => e.Errors);
        return evals.Select(e => e.Score).ToArray();
    }
    var fastA = Scores("rapide", 1, out var tFastA, out var eFastA);
    var fastB = Scores("rapide", 2, out var tFastB, out var eFastB);
    var heurA = Scores("heuristique", 1, out var tHeurA, out var eHeurA);
    var heurB = Scores("heuristique", 2, out var tHeurB, out var eHeurB);
    Console.WriteLine($"Durées : rapide {tFastA:0} s + {tFastB:0} s · heuristique {tHeurA:0} s + {tHeurB:0} s · erreurs : {eFastA + eFastB + eHeurA + eHeurB}");
    Console.WriteLine($"Écart type des scores : rapide {100 * Statistics.StdDev(fastA):0.0} % · heuristique {100 * Statistics.StdDev(heurA):0.0} %");
    Console.WriteLine("| Comparaison | Spearman |");
    Console.WriteLine("|---|---|");
    Console.WriteLine($"| rapide (hasard 1) / rapide (hasard 2) — répétabilité | {Statistics.Spearman(fastA, fastB):0.00} |");
    Console.WriteLine($"| heuristique (hasard 1) / heuristique (hasard 2) — répétabilité | {Statistics.Spearman(heurA, heurB):0.00} |");
    var fastMean = fastA.Zip(fastB, (x, y) => (x + y) / 2).ToArray();
    var heurMean = heurA.Zip(heurB, (x, y) => (x + y) / 2).ToArray();
    Console.WriteLine($"| rapide / heuristique (même hasard 1) | {Statistics.Spearman(fastA, heurA):0.00} |");
    Console.WriteLine($"| rapide (moyenne des 2) / heuristique (moyenne des 2) | {Statistics.Spearman(fastMean, heurMean):0.00} |");
    return eFastA + eFastB + eHeurA + eHeurB == 0 ? 0 : 1;
}

if (bench > 0 && names.Count == 0)
{
    // Banc d'essai sur des decks au hasard (le même pour les deux joueurs), places échangées à chaque paire.
    if (Factory(p1Name) is not { } fa || Factory(p2Name) is not { } fb)
    {
        Console.Error.WriteLine($"Joueur inconnu. Joueurs disponibles : {string.Join(", ", PlayerCatalog.Names)}.");
        return 2;
    }
    var res = Bench.Run(kb, fa, fb, bench, seed);
    Console.WriteLine($"Banc d'essai (decks au hasard, miroir, graine {seed}) :");
    Console.WriteLine(res.Summary($"A ({p1Name})", $"B ({p2Name})"));
    foreach (var e in res.ErrorSamples) Console.WriteLine($"  erreur : {e}");
    return res.Errors == 0 ? 0 : 1;
}
var errors = new List<string>();
var decks = new DeckStore(decksDir).LoadAll(errors);
foreach (var e in errors) Console.Error.WriteLine($"Deck illisible ignoré : {e}");

if (list || names.Count == 0)
{
    Console.WriteLine($"Decks sauvegardés ({decksDir}) :");
    foreach (var d in decks)
        Console.WriteLine($"  {d.Name}  ({d.Slots.Count} carte(s), SPAM {d.GameVersion})");
    if (names.Count == 0 && !list) PrintHelp();
    return 0;
}
if ((evaluate || analyse) && names.Count == 1) names.Add(names[0]);
if (names.Count != 2)
{
    Console.Error.WriteLine("Donne exactement deux noms de decks.");
    return 2;
}

List<DuelSlot>? Find(string name)
{
    var d = decks.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase))
            ?? decks.FirstOrDefault(x => x.Id.ToString().StartsWith(name, StringComparison.OrdinalIgnoreCase));
    if (d is null) { Console.Error.WriteLine($"Deck introuvable : « {name} »."); return null; }
    if (d.Slots.Count == 0) { Console.Error.WriteLine($"Le deck « {d.Name} » est vide."); return null; }
    // Règle n° 7 : ne jamais mélanger deux versions de SPAM.
    if (!string.IsNullOrEmpty(d.GameVersion) && d.GameVersion != kb.GameVersion)
    {
        Console.Error.WriteLine($"Le deck « {d.Name} » est pour SPAM {d.GameVersion}, la base est en {kb.GameVersion}.");
        return null;
    }
    return d.Slots.Select(s => new DuelSlot(s.CardId, s.TalentId)).ToList();
}

var deckA = Find(names[0]);
var deckB = Find(names[1]);
if (deckA is null || deckB is null) return 1;

if (analyse)
{
    // Phase 8, lot C : rapport du Grand Analyseur.
    if (AnalysisPreset(seed) is not { } aset) { Console.Error.WriteLine("Réglage inconnu (rapide, normal, precis)."); return 2; }
    if (sheet) aset = AnalysisSettings.Sheet with { Seed = seed };
    if (deckA.Count != kb.Settings.CardsPerDeck) { Console.Error.WriteLine($"L'analyse demande un deck de {kb.Settings.CardsPerDeck} cartes."); return 2; }
    var last = -10;
    if (sheet) aset = aset with { Meta = MetaOrNull() };
    var report = GrandAnalyseur.Analyse(kb, deckA, aset, progress: new Progress<AnalysisProgress>(pr =>
    {
        var pct = (int)(pr.Fraction * 100);
        if (pct / 10 != last / 10) { last = pct; Console.Error.Write($"{pct} % "); }
    }));
    Console.Error.WriteLine();
    var md = sheet ? SheetWriter.ToText(kb, report) + Environment.NewLine + $"(fiche calculée en {report.Elapsed.TotalSeconds:0} s)"
                   : ReportWriter.ToMarkdown(kb, report);
    if (reportFile is not null) { File.WriteAllText(reportFile, md); Console.WriteLine($"Rapport écrit : {reportFile}"); }
    else Console.WriteLine(md);
    return report.Errors == 0 ? 0 : 1;
}

if (evaluate)
{
    // Phase 8, lot A : force d'un deck contre le groupe de référence.
    var field = ReferenceField.Random(kb, opponents, fieldSeed);
    var player = p1Name == "hasard" ? "heuristique" : p1Name;
    var settings = new EvaluationSettings { Player = player, PairsPerOpponent = pairs, Seed = seed };
    var ev = DeckEvaluator.Evaluate(kb, deckA, field, settings);
    Console.WriteLine($"Évaluation de « {names[0]} » : {opponents} adversaires au hasard (groupe {fieldSeed}), {pairs} paire(s) chacun, " +
                      $"joueur « {player} », graine {seed}.");
    Console.WriteLine(ev.Summary);
    Console.WriteLine($"Durée moyenne d'un duel : {ev.AverageRounds:0.0} rounds.");
    Console.WriteLine("| Carte | Talent | Dégâts | Soins | Dégâts subis | Éliminations | Lancers | Talent activé | Tox achetés | Mort |");
    Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|");
    foreach (var c in ev.CardAverages())
        Console.WriteLine($"| {kb.CardName(kb.Card(c.Slot.CardId))} | {(c.Slot.TalentId is { } tal ? kb.AbilityName(tal) : "—")} | {c.DamageDone:0} | {c.HealingDone:0} | {c.DamageTaken:0} | {c.Kills:0.00} | " +
                          $"{c.Casts:0.0} | {c.TalentActivations:0.0} | {c.ToxBought:0.0} | {100 * c.DeathRate:0} % |");
    Console.WriteLine("(moyennes par duel)");
    foreach (var g in ev.Games.Where(g => g.Error is not null).Take(5)) Console.WriteLine($"  erreur : {g.Error}");
    return ev.Errors == 0 ? 0 : 1;
}

if (bench > 0)
{
    if (Factory(p1Name) is not { } fa || Factory(p2Name) is not { } fb)
    {
        Console.Error.WriteLine($"Joueur inconnu. Joueurs disponibles : {string.Join(", ", PlayerCatalog.Names)}.");
        return 2;
    }
    var res = Bench.Run(kb, fa, fb, bench, seed, _ => (deckA, deckB));
    Console.WriteLine($"Banc d'essai : {p1Name} avec « {names[0]} » contre {p2Name} avec « {names[1]} » (graine {seed}) :");
    Console.WriteLine(res.Summary($"A ({p1Name})", $"B ({p2Name})"));
    foreach (var e in res.ErrorSamples) Console.WriteLine($"  erreur : {e}");
    return res.Errors == 0 ? 0 : 1;
}

if (Factory(p1Name) is not { } f1 || Factory(p2Name) is not { } f2)
{
    Console.Error.WriteLine($"Joueur inconnu. Joueurs disponibles : {string.Join(", ", PlayerCatalog.Names)}.");
    return 2;
}

if (games == 1)
{
    var duel = new Duel(kb, deckA, deckB, seed);
    var result = DuelRunner.Play(duel, f1(seed + 1), f2(seed + 2));
    Console.WriteLine(duel.Log);
    Console.WriteLine();
    Console.WriteLine($"Joueurs : J1 = {p1Name}, J2 = {p2Name} · graine : {seed} · rounds : {result.Rounds} · lancers : {result.Casts}");
    return 0;
}

var wins = new int[3];
var rng = new Rng(seed);
for (var g = 0; g < games; g++)
{
    var duel = new Duel(kb, deckA, deckB, rng.NextULong()) { Log = { Enabled = false } };
    var r = DuelRunner.Play(duel, f1(rng.NextULong()), f2(rng.NextULong()));
    wins[(r.Winner ?? -1) + 1]++;
}
Console.WriteLine($"{games} duels (J1 = {p1Name}, J2 = {p2Name}, graine {seed}) :");
Console.WriteLine($"  « {names[0]} » gagne : {wins[1]} ({100.0 * wins[1] / games:0.#} %)");
Console.WriteLine($"  « {names[1]} » gagne : {wins[2]} ({100.0 * wins[2] / games:0.#} %)");
Console.WriteLine($"  égalités : {wins[0]}");
return 0;

Func<ulong, IDuelPlayer>? Factory(string name) =>
    name.ToLowerInvariant() is "recherche" or "search" ? seed => new SearchPlayer(seed, search) : SpamDrafter.Engines.Planning.EnginePlayers.Factory(name);

static void PrintHelp()
{
    Console.WriteLine("""
        Utilisation :
          spamdrafter-duel --list
          spamdrafter-duel --bon-sens heuristique=150,intuition=150,guide=10 [--humain <parties.txt>] [--rapport <fichier.md>]
          spamdrafter-duel "<deck 1>" "<deck 2>" [--seed N] [--games N]
          spamdrafter-duel --bench N [--p1 joueur] [--p2 joueur] [--seed N]
          spamdrafter-duel --tournoi N [--seed N]
          spamdrafter-duel "<deck>" --evaluer [--adversaires N] [--paires N] [--groupe N] [--p1 joueur] [--seed N]
          spamdrafter-duel --cuisiner "Carte 1, Carte 2:Talent" [--reglage rapide|normal|precis] [--orientation tout|precision|critique|autre] [--exploiter 0..1] [--seed N]
          spamdrafter-duel --test-cuisinier N [--duels-test N] [--reglage ...] [--seed N]
          spamdrafter-duel "<deck>" --analyser [--reglage rapide|normal|precis] [--rapport fichier.md] [--seed N]
          spamdrafter-duel "<deck>" --fiche [--seed N]
          spamdrafter-duel --test-analyseur N [--duels-test N] [--reglage ...] [--seed N]
          spamdrafter-duel --duels-oracle <fichier.csv> [--duels N] [--seed N] [--threads N] [--joueur nom] [--reprendre] [--decks-bons propositions.json]
          spamdrafter-duel --apprendre-oracle <fichier.csv[;autre.csv…]> [--passages N] [--couches 128x64] [--frein 0.05] [--oracle-depart oracle.bin] [--sortie oracle.bin] [--seed N]
          spamdrafter-duel --collecter-politique <fichier> [--duels N] [--joueur recherche] [--seed N] [--threads N]
          spamdrafter-duel --apprendre-politique <fichier[;autre…]> [--passages N] [--couches 128x64] [--frein x] [--pas 0.001] [--cible choix] [--force 100] [--depart <politique.bin>] [--sortie politique.bin] [--ordre-libre]
          spamdrafter-duel --caler-note <journal> [--duels N]   (échelle de la note à la main, recherche guidée)
                         joueur guidé : « guide:<politique.bin>;sims=48;topk=6;prof=0;tours=1;conf=0.01;suite=politique »
          spamdrafter-duel --classement <dossier> [--joueurs a,b,c] [--duels-par-paire 400] [--seed N] [--banc [--paires-classement 1-3,2-3] [--reference <joueur>]]
                         (--reference : liste des cartes mal jouées par chaque joueur contre celui-là, cartes-a-travailler.txt et cartes.csv)
          spamdrafter-duel --fidelite <dossier> --reference <joueur> [--juges oracle,rapide,heuristique] [--variantes 40] [--decks-hasard 40]
                         [--propositions 20] [--adversaires-hasard 10] [--paires 1] [--seed N]   (fidélité du classement des decks : fidelite.txt, decks.csv)
                         [--oracle <oracle.bin>] (autre oracle que celui des données) · juge « oracle:<fichier> » · [--propositions-seules] (ne fait que propositions.json)
                         [--intuition <politique.bin>|aucune] (confirmation du Cuisinier ; par défaut celle des données)
          spamdrafter-duel --banc-decisions-creer <banc.json> --journaux <journal[;autre]> [--decisions 2000] [--premier-tri 16] [--suites 200] [--suites-joueur politique:<fichier>] [--seed N]
          spamdrafter-duel --banc-verifier <banc.json> [--ecart 0.05] [--suites 200] [--suites-joueur heuristique]
          spamdrafter-duel --banc-decisions <banc.json> --joueurs a,b,c [--ecart 0.10]   (perte par décision sur les décisions qui comptent)
          spamdrafter-duel --juge-reference <journal[;autre]> --depart <politique.bin> [--decisions 2000] [--suites 200] [--sortie fichier.txt] [--seed N]
                         (lot G1 : la recherche du journal contre une référence par parties jouées jusqu'au bout)
          spamdrafter-duel --meta-equilibre <dossier> [--joueur politique:<fichier>] [--paires-meta 2] [--tours-equilibre 8] [--cartes-par-tour N]
                         [--marge 0.02] [--paires-verification 40] [--decks-bons a.json;b.json] [--controle <joueur>] [--paires-controle 2] [--sortie synthetique.json] [--seed N] [--threads N]
                         (méta par équilibre avec parts de jeu : meta.txt, synthetique.json ; reprise : relancer la même commande)
          spamdrafter-duel --test-duo "<deck>[ / <deck> / meta1…]" [--joueur recherche] [--duels-par-paire 400] [--seed N]
          spamdrafter-duel --correlation N [--adversaires N] [--paires N] [--groupe N] [--seed N]
          spamdrafter-duel "<deck 1>" "<deck 2>" --bench N [--p1 joueur] [--p2 joueur]
        Options :
          --bench N      banc d'essai : N duels entre deux joueurs, places échangées à chaque paire
                         (sans noms de decks : decks au hasard, le même pour les deux joueurs)
          --topk N / --rollouts N / --horizon N / --greedy-rest
                         réglages du joueur « recherche » (actions approfondies, suites imaginées, tours adverses)
          --tournoi N    tournoi : chaque paire de joueurs s'affronte sur N duels (tableau du résultat)
          --evaluer      force du deck contre un groupe d'adversaires au hasard (par défaut 50, 2 paires chacun,
                         joueur heuristique) et moyennes par carte
          --adversaires N / --paires N / --groupe N
                         taille du groupe de référence, paires de duels par adversaire, graine du groupe (défaut 2026)
          --cuisiner S   Grand Cuisinier : complète la sélection S (noms de cartes séparés par des virgules,
                         « Carte:Talent » pour imposer un talent) et propose des decks
          --test-cuisinier N  banc de test du Cuisinier sur N sélections au hasard (seuils de la phase 8)
          --analyser     Grand Analyseur : rapport en français sur un deck de 4 cartes (force, rôle des cartes,
                         synergies, talents, Tox, style, adversaires difficiles)
          --test-analyseur N  banc de test de l'Analyseur sur N decks au hasard
          --test-meta N  critère de compétitivité : N decks de référence, une carte imposée, proposition contre la méta
          --guide X      part des cartes essayées choisies selon les profils (0 à 1 ; défaut 0,5)
          --classement-meta F  classe les decks de référence entre eux (joueur --p1) et compare aux taux réels du fichier F
          --calculer-meta [F]  lot I : calcule la méta synthétique (sans les decks de référence) et l'enregistre dans F
                         (défaut : knowledge/<version>/meta/synthetique.json) ; --meta-taille N (20), --meta-tours N (3),
                         --meta-cartes N (cartes de départ tirées au hasard ; défaut : toutes), --reprendre (repart de F)
          --controle-meta [F]  la méta synthétique F contre les decks de référence (--duels-test = paires par adversaire)
          --meta-synthetique [F]  avec --test-meta : le Cuisinier affronte la méta synthétique F, pas les decks de référence
          --sans-meta    ne pas utiliser les decks de référence (adversaires tirés au hasard)
          --duels-oracle F  fait jouer des duels entre de bons decks (méta synthétique, générations à une carte) et leurs variantes,
                         et note seulement le résultat dans F (reprend là où il s'était arrêté) ; sans générations, la méta et
                         ses variantes suffisent
          --apprendre-oracle F  apprend l'oracle de deck (estimation instantanée « deck A bat deck B » du Grand Cuisinier) sur un ou
                         plusieurs fichiers de duels (ceux de --duels-oracle et les duels.csv des collectes) ;
                         à copier ensuite dans meta/oracle.bin des données
          --collecter-politique F  le joueur (par défaut la recherche) joue contre lui-même et note chaque décision dans F
                         (reprend là où il s'était arrêté) : journal pour apprendre la politique
          --apprendre-politique F  apprend la politique (« quel coup choisir ») en imitant les choix du journal F ;
                         joueur correspondant : « politique:<fichier.bin> » (pour --classement, --p1…)
          --classement D  classement Elo des joueurs (decks en miroir, toutes les paires, repère heuristique = 1 500) ;
                         bilans gardés dans D/paires (une paire déjà jouée n'est pas rejouée), résultat dans D/classement.json
          --banc         avec --classement : banc « tout contre tout » (decks différents des deux côtés, chaque joueur tient
                         les deux decks, toutes les cartes représentées) ; bilan par carte dans D/cartes.txt
          --paires-classement P  avec --classement : seulement ces paires, « a-b » séparées par « , » (numéros dans --joueurs, dès 1)
          --test-duo S   score de chaque deck de S contre les decks de la méta synthétique, le joueur --joueur jouant les deux
                         camps ; decks séparés par « / », cartes par « ; », talent après « : » ; « meta1 » = 1er deck de la méta
          --correlation N  compare les classements de N decks au hasard par les joueurs rapide et heuristique
          --p1 / --p2    joueurs (banc d'essai, ou duel entre deux decks ; par défaut : hasard) (disponibles : hasard, heuristique, recherche, rapide)
          --games N      joue N duels et affiche le bilan (sinon : un duel avec son journal)
          --seed N       graine du hasard (même graine = même partie)
          --knowledge D  dossier de la base (par défaut : knowledge/<version> le plus récent)
          --decks D      dossier des decks (par défaut : %APPDATA%\SpamDrafter\decks)
        """);
}

static string? FindKnowledgeDirectory()
{
    var env = Environment.GetEnvironmentVariable("SPAMDRAFTER_KNOWLEDGE");
    if (!string.IsNullOrWhiteSpace(env)) return env;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
    {
        var root = Path.Combine(d.FullName, "knowledge");
        if (!Directory.Exists(root)) continue;
        var latest = Directory.EnumerateDirectories(root)
            .Where(p => File.Exists(Path.Combine(p, "manifest.json")))
            .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (latest is not null) return latest;
    }
    return null;
}

/// <summary>Avancement appelé directement (affichage immédiat dans la console).</summary>
sealed class SyncProgress<T>(Action<T> f) : IProgress<T> { public void Report(T value) => f(value); }

/// <summary>Propositions du Cuisinier gardées par le test de fidélité (phase 19, lot D).</summary>
internal sealed record SavedProposals(string Key, List<SavedDeck> Decks);
internal sealed record SavedDeck(string Name, string Origin, List<SavedSlot> Cards);
internal sealed record SavedSlot(string Card, string? Talent);
