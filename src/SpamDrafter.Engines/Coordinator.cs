using SpamDrafter.Engines.Analysis;
using SpamDrafter.Engines.Cooking;
using SpamDrafter.Engines.Evaluation;
using SpamDrafter.Engines.Meta;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;

namespace SpamDrafter.Engines;

/// <summary>Niveau d'effort choisi par le joueur : moins de duels (plus vite) ou plus de duels (plus juste).</summary>
public enum Effort { Rapide, Normal, Precis }

/// <summary>Une proposition prête à afficher : le deck, son score de confirmation et sa marge.</summary>
public sealed record GeneratedDeck(IReadOnlyList<DuelSlot> Deck, double Score, double Margin95, int Games, int RandomOpponents, bool UsesMeta = false,
    bool Precomputed = false, bool Measured = false);

/// <summary>Adversaires des moteurs (D-065) : la méta synthétique livrée avec les données, contrôlée par le Studio ;
/// à défaut (données sans méta, développement), des decks tirés au hasard.</summary>
public enum OpponentSource { Random, Synthetic }

/// <summary>Méta synthétique et pré-calcul des générations à une carte, lus dans le dossier des données (phase 9, lot D).</summary>
public sealed record SyntheticData(IReadOnlyList<NamedDeck> Meta, IReadOnlyDictionary<string, IReadOnlyList<GeneratedDeck>>? OneCard,
    string? Warning)
{
    public static SyntheticData None { get; } = new([], null, null);

    /// <summary>Oracle de deck livré avec les données (<c>meta/oracle.bin</c>, D-098) : il trie les decks du Cuisinier à la
    /// place des duels du joueur rapide. Null = absent ou inutilisable (tri par duels, comme avant).</summary>
    public SpamDrafter.Engines.Oracle.DeckOracle? Oracle { get; init; }

    /// <summary>Intuition du Grand Joueur livrée avec les données (<c>meta/politique.bin</c>, phase 20) : elle confirme les
    /// meilleurs candidats du Cuisinier à la place du joueur heuristique. Null = absente ou inutilisable (heuristique).</summary>
    public SpamDrafter.Engines.Oracle.Intuition? Intuition { get; init; }

    /// <summary>Adversaires du Cuisinier : la méta, chaque deck répété selon sa part si la méta en a (phase 21). Null = <see cref="Meta"/> tel quel.</summary>
    public IReadOnlyList<IReadOnlyList<DuelSlot>>? CookMeta { get; init; }

    /// <summary>
    /// Lit <c>meta/synthetique.json</c> et <c>meta/generations-1-carte.json</c>. Absents : rien (adversaires au hasard).
    /// Le pré-calcul n'est gardé que s'il a été fait contre ce fichier de méta exactement (empreinte), au réglage normal
    /// et avec la graine de l'application : il donne alors les mêmes propositions qu'un calcul lancé maintenant.
    /// </summary>
    public static SyntheticData Load(string knowledgeDir, SimKnowledge kb)
    {
        var (oracle, oracleWarning) = SpamDrafter.Engines.Oracle.DeckOracle.TryLoad(kb, knowledgeDir);
        var (intuition, intuitionWarning) = SpamDrafter.Engines.Oracle.Intuition.TryLoad(kb, knowledgeDir);
        var data = LoadMeta(knowledgeDir, kb, oracle, intuition);
        return data with { Oracle = oracle, Intuition = intuition, Warning = data.Warning ?? oracleWarning ?? intuitionWarning };
    }

    private static SyntheticData LoadMeta(string knowledgeDir, SimKnowledge kb, SpamDrafter.Engines.Oracle.DeckOracle? oracle,
        SpamDrafter.Engines.Oracle.Intuition? intuition)
    {
        var metaPath = SyntheticMeta.DefaultPath(knowledgeDir);
        if (!File.Exists(metaPath)) return None;
        // Nom affiché : numéro dans la méta et les 4 cartes (le joueur reconnaît le deck à craindre).
        var loaded = SyntheticMeta.Load(metaPath, kb);
        // Une combinaison de 4 cartes = un deck de la méta pour la note et les analyses (sa version la plus jouée) ;
        // le Cuisinier garde toutes les versions, pondérées (CookMeta).
        var meta = SyntheticMeta.Groups(loaded).Select((g, i) => new NamedDeck(
            $"Méta {i + 1} ({string.Join(", ", g.Main.Deck.Select(s => kb.CardName(kb.Card(s.CardId))))})", g.Main.Deck)).ToList();
        var cookMeta = SyntheticMeta.CookOpponents(loaded);
        var genPath = OneCardGenerations.DefaultPath(knowledgeDir);
        if (!File.Exists(genPath)) return new(meta, null, null) { CookMeta = cookMeta };
        try
        {
            var head = OneCardGenerations.Read(genPath);
            if (head.MetaSha256 != OneCardGenerations.FileSha256(metaPath))
                return new(meta, null, "pré-calcul fait contre une autre méta : ignoré") { CookMeta = cookMeta };
            if (head.PlayerSha256 != SpamDrafter.Simulator.Players.PlayerWeightsFile.Fingerprint(kb.PlayerWeights))
                return new(meta, null, "pré-calcul fait avec d'autres poids du Grand Joueur : ignoré") { CookMeta = cookMeta };
            if (head.OracleSha256 != oracle?.Sha256)
                return new(meta, null, head.OracleSha256 is null ? "pré-calcul fait sans l'oracle de deck : ignoré" : "pré-calcul fait avec un autre oracle de deck : ignoré");
            if (head.IntuitionSha256 != intuition?.Sha256)
                return new(meta, null, "pré-calcul fait avec une autre confirmation du Cuisinier : ignoré") { CookMeta = cookMeta };
            if (head.Effort != Effort.Normal.ToString().ToLowerInvariant() || head.Seed != Coordinator.AppSeed)
                return new(meta, null, "pré-calcul fait avec d'autres réglages : ignoré") { CookMeta = cookMeta };
            return new(meta, OneCardGenerations.Load(genPath, kb), null) { CookMeta = cookMeta };
        }
        catch (Exception e) when (e is InvalidDataException or IOException or System.Text.Json.JsonException)
        {
            return new(meta, null, "pré-calcul illisible : " + e.Message) { CookMeta = cookMeta };
        }
    }
}

/// <summary>Rapport prêt à afficher : la fiche joueur (texte court) et le détail (Markdown).</summary>
public sealed record AnalysisResult(AnalysisReport Report, string Sheet, string Markdown);

/// <summary>Avancement commun aux deux travaux : texte de l'étape et fraction (0 à 1).</summary>
public sealed record WorkProgress(string Step, double Fraction);

/// <summary>
/// Coordinateur central (phase 8, lot D) : reçoit les demandes de l'interface, appelle le Grand Cuisinier ou le Grand
/// Analyseur sur un fil de travail, et rend des résultats prêts à afficher. Il ne contient aucune règle de jeu.
/// Un seul travail à la fois (les deux utilisent tous les cœurs).
/// </summary>
public sealed class Coordinator
{
    private readonly SimKnowledge _kb;
    private int _busy;

    public Coordinator(SimKnowledge kb, SyntheticData? synthetic = null) { _kb = kb; Synthetic = synthetic ?? SyntheticData.None; }

    /// <summary>Graine utilisée par l'application (même sélection = mêmes propositions) et par le pré-calcul.</summary>
    public const ulong AppSeed = 1;

    /// <summary>Méta synthétique et pré-calcul livrés avec les données (D-054).</summary>
    public SyntheticData Synthetic { get; }

    public string GameVersion => _kb.GameVersion;

    /// <summary>
    /// À changer quand un moteur change de façon à modifier ses résultats : les résultats gardés en mémoire (phase 12, lot B)
    /// d'une autre version des moteurs ne sont alors plus réutilisés.
    /// </summary>
    public const int EngineVersion = 11;   // 11 : note sur 100 mesurée sur 4 ordres tournants et plus de duels (D-120, étape 4a) ; 10 : fiche mise en forme, bonus d'une capacité visée vers une seule carte ; 9 : Cuisinier par orientation (plats), priorités, dons et liens ; fiche avec description, liens et Tox conseillés ; 8 : versions d'une même combinaison de 4 cartes regroupées pour la note et les analyses ; 7 : note, analyses et confrontation jouées par l'intuition du Grand Joueur si elle est livrée ; 6 : confirmation du Cuisinier par l'intuition du Grand Joueur si elle est livrée (phase 20) ; 5 : tri du Cuisinier par l'oracle de deck s'il est livré (D-098) ; 2 : note sur 100 mesurée de la même façon partout (D-074) ; 3 : nouveaux libellés de note (Parfait… Intankable) ; 4 : plus aucun nom de deck de la méta dans les analyses

    /// <summary>
    /// Ce dont dépendent les résultats d'un moteur en dehors de la demande : version de SPAM, adversaires (méta), poids du
    /// Grand Joueur, version des moteurs. Deux demandes identiques avec le même contexte donnent exactement les mêmes
    /// résultats (les moteurs sont reproductibles) : un résultat gardé en mémoire est alors sûr à réutiliser.
    /// </summary>
    public string CacheContext
    {
        get
        {
            var meta = string.Join(";", Synthetic.Meta.Select(m => string.Join(",", m.Deck.Select(s => $"{s.CardId}:{s.TalentId}"))))
                       + "|" + string.Join(";", (Synthetic.CookMeta ?? []).Select(m => string.Join(",", m.Select(s => $"{s.CardId}:{s.TalentId}"))));
            var text = $"{_kb.GameVersion}|{Opponents}|{meta}|{SpamDrafter.Simulator.Players.PlayerWeightsFile.Fingerprint(_kb.PlayerWeights)}|o{Synthetic.Oracle?.Sha256 ?? "-"}|i{Synthetic.Intuition?.Sha256 ?? "-"}|e{EngineVersion}";
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..24];
        }
    }

    /// <summary>Adversaires utilisés : la méta synthétique (D-065), ou des decks au hasard si les données n'en ont pas.</summary>
    public OpponentSource Opponents => Synthetic.Meta.Count >= 2 ? OpponentSource.Synthetic : OpponentSource.Random;
    public bool UsesMeta => Opponents != OpponentSource.Random;
    private IReadOnlyList<NamedDeck>? ActiveMeta => Opponents == OpponentSource.Synthetic ? Synthetic.Meta : null;
    private AnalysisSettings WithOpponents(AnalysisSettings s) =>
        s with
        {
            Meta = ActiveMeta, MetaIsSynthetic = Opponents == OpponentSource.Synthetic, Player = MainPlayer(s.Player),
            Pairs = Synthetic.Intuition is null ? s.Pairs : s.Pairs * IntuitionDuelFactor,
        };

    /// <summary>
    /// L'intuition joue ≈ 3 fois plus vite que le joueur heuristique (mesuré le 24/11/2026 : 10,6 s contre 31,4 s pour 5 notes) :
    /// les mesures jouent 3 fois plus de duels pour le même temps, donc des notes plus précises (marge ≈ ± 6 au lieu de ± 10).
    /// Réglage de l'outil, pas du jeu.
    /// </summary>
    public const int IntuitionDuelFactor = 3;

    /// <summary>
    /// Joueur des mesures (note sur 100, analyses, confrontation) : l'intuition du Grand Joueur si elle est livrée avec les
    /// données (phase 20, demande de l'utilisateur du 24/11/2026 : même mesure partout, méta à parts égales), sinon le joueur prévu.
    /// </summary>
    private string MainPlayer(string planned) => Synthetic.Intuition?.Player ?? planned;

    /// <summary>
    /// Propositions pré-calculées (lot D) : une seule carte, talent au choix, adversaires = méta synthétique, réglage
    /// rapide ou normal (le pré-calcul est au réglage normal, au moins aussi juste que le rapide). Sinon null.
    /// </summary>
    public IReadOnlyList<GeneratedDeck>? Precomputed(IReadOnlyList<FixedCard> selection, Effort effort, ulong seed) =>
        selection is [{ TalentId: null } one] && effort != Effort.Precis && seed == AppSeed
        && Opponents == OpponentSource.Synthetic && Synthetic.OneCard is { } all
        && all.TryGetValue(one.CardId, out var props) && props.Count > 0 ? props : null;
    public bool IsBusy => Volatile.Read(ref _busy) == 1;

    /// <summary>Tests automatiques seulement : réglages miniatures du Cuisinier (les tests de l'interface vérifient les
    /// boutons et messages ; la qualité des moteurs est vérifiée par leurs propres tests).</summary>
    public CookSettings? CookOverride { get; init; }
    /// <summary>Tests automatiques seulement : réglages miniatures de l'Analyseur (fiche et analyse complète).</summary>
    public AnalysisSettings? AnalysisOverride { get; init; }
    /// <summary>Tests automatiques seulement : réglages miniatures de la confrontation.</summary>
    public ConfrontationSettings? ConfrontationOverride { get; init; }

    /// <summary>Poids de la cohérence jugée dans les propositions du Générateur (D-118). Essai sur 12 cartes (02/12/2026) :
    /// poids 0 → 67 % de victoires, 33 % de cohérence calculée ; poids 1 → 67 %, 90 % ; poids 3 → 62,5 %, 95 %.</summary>
    public const double AppCoherenceWeight = 1;

    /// <summary>Refonte (D-120) : choix final « victoires d'abord, puis besoins » (voir <see cref="CookSettings.NeedsTolerance"/>) ;
    /// null = choix habituel (l'application n'utilise pas encore ce réglage).</summary>
    public double? NeedsTolerance { get; init; }
    public double NeedsWeight { get; init; }
    /// <summary>Refonte (D-120) : recherche systématique (<see cref="SpamDrafter.Engines.Cooking.WideCook"/>) quand l'oracle,
    /// l'intuition et la méta sont livrés ; faux = ancienne recherche au hasard (pour comparer).</summary>
    public bool UseWideCook { get; init; } = true;
    /// <summary>Essai demandé par l'utilisateur (04/12/2026) : Cuisinier <b>sans l'oracle de deck</b> (tri par les liens entre
    /// les cartes, puis course de duels de l'intuition). Vrai = recherche avec l'oracle, comme avant. Réglable entre deux
    /// cuisines (onglets « Type 1 » / « Type 2 » du Générateur).</summary>
    public bool CookWithOracle { get; set; }
    /// <summary>Orientation élémentaire du Cuisinier (06/12/2026) : éléments que les cartes ajoutées doivent exploiter ; null = aucune.</summary>
    public IReadOnlyCollection<string>? CookElements { get; set; }
    public IReadOnlyDictionary<string, SpamDrafter.Engines.Cooking.NeedCorrection>? NeedCorrections { get; init; }

    public static CookSettings CookSettingsFor(Effort e) => e switch
    {
        Effort.Rapide => CookSettings.Fast,
        Effort.Precis => CookSettings.Precise,
        _ => CookSettings.Default,
    };

    /// <summary>
    /// Réglages du Cuisinier pour un effort, avec l'oracle de deck s'il y en a un (D-098) : le tri ne coûte alors presque
    /// rien, le Cuisinier explore beaucoup plus de decks (population, variantes, générations) ; la confirmation par de vrais
    /// duels est celle de l'effort choisi.
    /// </summary>
    public static CookSettings CookSettingsFor(Effort e, SpamDrafter.Engines.Oracle.DeckOracle? oracle,
        SpamDrafter.Engines.Oracle.Intuition? intuition = null)
    {
        var s = oracle is null ? CookSettingsFor(e) : e switch
        {
            Effort.Rapide => CookSettings.Fast with { Oracle = oracle, Population = 100, Elites = 12, MutantsPerElite = 6, Generations = 20 },
            Effort.Precis => CookSettings.Precise with { Oracle = oracle, Population = 300, Elites = 24, MutantsPerElite = 10, Generations = 60 },
            _ => CookSettings.Default with { Oracle = oracle, Population = 200, Elites = 20, MutantsPerElite = 8, Generations = 40 },
        };
        // Phase 20 : l'intuition du Grand Joueur classe les bons decks bien mieux que l'heuristique, et plus vite.
        return intuition is null ? s : s with { ConfirmPlayer = intuition.Player };
    }

    public static AnalysisSettings AnalysisSettingsFor(Effort e) => e switch
    {
        Effort.Rapide => AnalysisSettings.Fast,
        Effort.Precis => AnalysisSettings.Precise,
        _ => AnalysisSettings.Default,
    };

    /// <summary>Réglages de la mesure de référence de la note (D-074) : ceux de la fiche joueur, avec la méta ou des decks au hasard.</summary>
    private AnalysisSettings NoteSettings(ulong seed) =>
        WithOpponents(AnalysisOverride ?? AnalysisSettings.Sheet with { Orders = NoteOrders, Pairs = NotePairs }) with { Seed = seed };

    /// <summary>Refonte du Cuisinier (D-120, étape 4a) : la note sur 100 se trompait de 3,6 points en moyenne (jusqu'à 18) contre
    /// une mesure de contrôle de 1 984 duels, surtout par manque de duels (96). Elle est mesurée sur 4 ordres tournants, avec
    /// <see cref="NotePairs"/> paires par adversaire et par ordre (× 3 avec l'intuition). Réglage de l'outil, pas du jeu.</summary>
    public const int NoteOrders = 4;
    public const int NotePairs = 2;

    /// <summary>
    /// Mesure chaque proposition avec le protocole de la fiche et remplace son score par ce résultat : la note de la
    /// proposition est alors <b>la même</b> que celle de sa fiche. Les propositions sont reclassées par cette mesure.
    /// (Le score du Cuisinier sert à choisir les candidats ; il est un peu optimiste, car le meilleur de plusieurs candidats
    /// est gardé d'après ces mêmes duels.)
    /// </summary>
    public Task<IReadOnlyList<GeneratedDeck>> MeasureNotesAsync(IReadOnlyList<GeneratedDeck> decks, ulong seed = 1,
        CancellationToken cancel = default, IProgress<WorkProgress>? progress = null) =>
        RunExclusive(() => MeasureNotes(decks, seed, cancel, progress, 0, 1), cancel);

    private IReadOnlyList<GeneratedDeck> MeasureNotes(IReadOnlyList<GeneratedDeck> decks, ulong seed, CancellationToken cancel,
        IProgress<WorkProgress>? progress, double from, double to)
    {
        var settings = NoteSettings(seed);
        var measured = new List<GeneratedDeck>();
        for (var i = 0; i < decks.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(new WorkProgress($"Mesure finale : deck {i + 1} sur {decks.Count}…", from + (to - from) * i / decks.Count));
            var m = GrandAnalyseur.MeasureStrength(_kb, decks[i].Deck, settings, cancel);
            measured.Add(decks[i] with { Score = m.Value, Margin95 = m.Margin95, Games = m.Games, Measured = true });
        }
        progress?.Report(new WorkProgress("Terminé.", to));
        return measured.OrderByDescending(d => d.Score).ToList();   // tri stable : à note égale, l'ordre du Cuisinier
    }

    /// <summary>Complète une sélection de 1 à 4 cartes (talent null = au choix du Cuisinier).</summary>
    /// <param name="owned">Collection du joueur (carte → niveau de talent, phase 15) : seuls ses cartes et talents sont proposés.
    /// Les propositions pré-calculées (toutes les cartes du jeu) ne servent alors pas.</param>
    /// <param name="focus">Orientation du levier (02/12/2026). Null : sans priorités, propositions pré-calculées possibles (faites
    /// sans priorités, elles ne servent pas avec une orientation).</param>
    public Task<IReadOnlyList<GeneratedDeck>> GenerateAsync(IReadOnlyList<FixedCard> selection, Effort effort, ulong seed = 1,
        CancellationToken cancel = default, IProgress<WorkProgress>? progress = null, IReadOnlyDictionary<string, int>? owned = null,
        CookFocus? focus = null, double exploit = 0) =>
        owned is null && focus is null && CookElements is not { Count: > 0 } && Precomputed(selection, effort, seed) is { } ready ? Task.FromResult(ready) : RunExclusive(() =>
        {
            // 90 % du temps pour la recherche, 10 % pour la mesure de la note de chaque proposition (D-074).
            var p = progress is null ? null : new Relay<CookProgress>(c => progress.Report(new WorkProgress(c.Stage switch
            {
                CookStage.Screening => UseWideCook && !CookWithOracle ? "Tri des decks par les liens entre les cartes…"
                    : Synthetic.Oracle is null ?"Tri de nombreux decks (joueur rapide)…" : "Tri de nombreux decks (estimation instantanée)…",
                CookStage.Confirming => Synthetic.Intuition is null ? "Confirmation des meilleurs (joueur heuristique)…" : "Confirmation des meilleurs (intuition du Grand Joueur)…",
                _ => "Mesure finale des propositions…",
            }, 0.9 * c.Fraction)));
            var meta = ActiveMeta is null ? null : Synthetic.CookMeta ?? ActiveMeta.Select(m => m.Deck).ToList();
            var wideOracle = CookWithOracle ? Synthetic.Oracle : null;
            var wide = UseWideCook && CookOverride is null && (wideOracle is not null || !CookWithOracle) && Synthetic.Intuition is not null && ActiveMeta is not null;
            var res = wide && Synthetic.Intuition is { } intuition && ActiveMeta is { } am
                ? SpamDrafter.Engines.Cooking.WideCook.Cook(_kb, selection, wideOracle, am.Select(m => (IReadOnlyList<DuelSlot>)m.Deck).ToList(),
                    new SpamDrafter.Engines.Cooking.WideCookSettings { Player = intuition.Player, Seed = seed, Owned = owned, NeedCorrections = NeedCorrections, Elements = CookElements }, cancel, p)
                : GrandCuisinier.Cook(_kb, selection, (CookOverride ?? CookSettingsFor(effort, Synthetic.Oracle, Synthetic.Intuition) with { CoherenceWeight = AppCoherenceWeight }) with { Seed = seed, Meta = meta, Owned = owned, Focus = focus, Exploit = exploit, NeedsTolerance = NeedsTolerance, NeedsWeight = NeedsWeight, NeedCorrections = NeedCorrections }, cancel, p);
            var proposals = res.Proposals.Select(x => new GeneratedDeck(x.Deck, x.Confirmation.Score,
                x.Confirmation.Margin95, x.Confirmation.Counted, res.RandomOpponents, res.UsesMeta)).ToList();
            // Cuisinier Type 1 (sans oracle) : plus aucun duel contre la méta (demande de l'utilisateur du 05/12/2026) ; les
            // propositions gardent l'ordre de la note du deck. La note sur 100 n'est pas affichée dans le Générateur (D-121).
            if (wide && !CookWithOracle) return proposals;
            var measured = MeasureNotes(proposals, seed, cancel, progress, 0.9, 1.0);
            // Refonte (D-120, 04/12/2026) : toutes les propositions de la recherche systématique sont bien reliées à la carte
            // imposée ; elles sont rangées par la note mesurée (la plus forte d'abord).
            if (wide) return measured;
            if (NeedsTolerance is not { } tol || measured.Count < 2) return measured;
            // Refonte (D-120) : victoires d'abord (note mesurée), puis besoins des cartes imposées parmi les decks proches du meilleur.
            var ids = selection.Select(f => f.CardId).ToHashSet();
            var best = measured.Max(d => d.Score);
            return measured.Where(d => d.Score >= best - tol)
                .OrderByDescending(d => SpamDrafter.Engines.Cooking.CookNeeds.Score(_kb, d.Deck, ids, NeedCorrections)).ThenByDescending(d => d.Score)
                .Concat(measured.Where(d => d.Score < best - tol)).ToList();
        }, cancel);

    /// <summary>
    /// Étape 4 (essai, plan P-034) : le Cuisinier <b>par idée</b> (<see cref="IdeaCook"/>) : un deck par idée de victoire, choisi par
    /// une course contre la méta ; puis la note de référence (D-074), comme pour le Cuisinier actuel, pour pouvoir comparer.
    /// </summary>
    public Task<IReadOnlyList<GeneratedDeck>> GenerateByIdeaAsync(IReadOnlyList<FixedCard> selection, Effort effort, ulong seed = 1,
        CancellationToken cancel = default, IProgress<WorkProgress>? progress = null, IReadOnlyDictionary<string, int>? owned = null) =>
        RunExclusive(() =>
        {
            var meta = Synthetic.CookMeta ?? ActiveMeta?.Select(m => m.Deck).ToList() ?? ReferenceField.Random(_kb, 30, seed ^ 0x1DEAUL).Decks;
            var player = Synthetic.Intuition is { } i ? "idee:" + i.Player : "idee:rapide";
            var s = new IdeaCookSettings { Player = player, Seed = seed, Owned = owned };
            s = effort switch
            {
                Effort.Rapide => s with { PerIdea = 4, Rounds = 2 },
                Effort.Precis => s with { Ideas = 4, PerIdea = 8, Rounds = 4 },
                _ => s,
            };
            var p = progress is null ? null : new Relay<(string Stage, double Fraction)>(x => progress.Report(new WorkProgress(x.Stage, 0.8 * x.Fraction)));
            var res = IdeaCook.Cook(_kb, selection, meta, s, cancel, p);
            var proposals = res.Best.Select(b => new GeneratedDeck(b.Deck, b.Score, 0, b.Games, meta.Count, ActiveMeta is not null)).ToList();
            return MeasureNotes(proposals, seed, cancel, progress, 0.8, 1.0);
        }, cancel);

    /// <summary>
    /// Prépare en arrière-plan le classement de référence des analyses (à l'ouverture de l'application) :
    /// la première fiche est alors aussi rapide que les suivantes. Ne bloque pas les autres calculs.
    /// </summary>
    public Task WarmUpAsync(CancellationToken cancel = default) =>
        Task.Run(() => GrandAnalyseur.WarmUp(_kb, WithOpponents(AnalysisOverride ?? AnalysisSettings.Sheet), cancel), cancel);

    /// <summary>Analyse un deck de 4 cartes : <paramref name="complete"/> = faux pour la fiche joueur (rapide),
    /// vrai pour l'analyse complète (liens entre cartes, talents avec le joueur fin).</summary>
    public Task<AnalysisResult> AnalyseAsync(IReadOnlyList<DuelSlot> deck, bool complete, Effort effort = Effort.Normal, ulong seed = 1,
        CancellationToken cancel = default, IProgress<WorkProgress>? progress = null) =>
        RunExclusive(() =>
        {
            var p = progress is null ? null : new Relay<AnalysisProgress>(a => progress.Report(new WorkProgress(a.Stage switch
            {
                AnalysisStage.Calibration => "Classement des adversaires…",
                AnalysisStage.Strength => "Mesure de la force…",
                AnalysisStage.Talents => "Essai des talents…",
                AnalysisStage.Roles => "Rôle des cartes et liens entre elles…",
                AnalysisStage.Dangers => "Recherche des adversaires difficiles…",
                _ => "Terminé.",
            }, a.Fraction)));
            var settings = WithOpponents(AnalysisOverride ?? (complete ? AnalysisSettingsFor(effort) : AnalysisSettings.Sheet)) with { Seed = seed };
            var report = GrandAnalyseur.Analyse(_kb, deck, settings, cancel, p);
            // Note sur 100 (D-074) : toujours la mesure de référence. La fiche l'a déjà (mêmes réglages) ; l'analyse complète
            // la mesure à part, pour que la note ne change pas d'un écran à l'autre.
            var reference = NoteSettings(seed);
            report = report with { NoteStrength = settings != reference ? GrandAnalyseur.MeasureStrength(_kb, deck, reference, cancel) : report.Strength };
            return new AnalysisResult(report, SheetWriter.ToText(_kb, report), ReportWriter.ToMarkdown(_kb, report));
        }, cancel);

    /// <summary>
    /// Confrontation de deux decks de 4 cartes (phase 14, lot D) : A et B s'affrontent (le joueur fin tient les deux camps), puis
    /// les deux notes sont mesurées contre la méta avec la mesure de référence (D-074), sauf celles déjà connues
    /// (<paramref name="knownNoteA"/>, <paramref name="knownNoteB"/> : reprises d'un rapport, sans nouveau calcul).
    /// </summary>
    public Task<ComparisonResult> CompareAsync(IReadOnlyList<DuelSlot> deckA, IReadOnlyList<DuelSlot> deckB, Measured? knownNoteA = null,
        Measured? knownNoteB = null, ulong seed = 1, CancellationToken cancel = default, IProgress<WorkProgress>? progress = null) =>
        RunExclusive(() =>
        {
            var baseSettings = ConfrontationOverride ?? ConfrontationSettings.Default;
            var settings = baseSettings with
            {
                Seed = seed, Player = MainPlayer(baseSettings.Player),
                Pairs = Synthetic.Intuition is null ? baseSettings.Pairs : baseSettings.Pairs * IntuitionDuelFactor,
            };
            var needed = (knownNoteA is null ? 1 : 0) + (knownNoteB is null ? 1 : 0);
            var share = needed == 0 ? 1.0 : 0.7;   // part de la barre pour la confrontation ; le reste pour les notes
            var total = settings.Pairs * 2;
            var p = progress is null ? null : new Relay<int>(n => progress.Report(new WorkProgress("Confrontation des deux decks…", share * Math.Min(1.0, (double)n / total))));
            var result = SpamDrafter.Engines.Analysis.Confrontation.Play(_kb, deckA, deckB, settings, cancel, p);
            var reference = NoteSettings(seed);
            var step = 0;
            Measured? Note(IReadOnlyList<DuelSlot> deck, Measured? known, string who)
            {
                if (known is not null) return known;
                progress?.Report(new WorkProgress($"Mesure de la note de {who}…", share + (1 - share) * step++ / Math.Max(1, needed)));
                return GrandAnalyseur.MeasureStrength(_kb, deck, reference, cancel);
            }
            var a = Note(deckA, knownNoteA, "A");
            var b = Note(deckB, knownNoteB, "B");
            progress?.Report(new WorkProgress("Terminé.", 1));
            return new ComparisonResult(result, a, b);
        }, cancel);

    /// <summary>Le texte d'une confrontation (verdict, notes, qui commence, durée, cartes), pour l'affichage.</summary>
    public string Describe(string nameA, string nameB, ComparisonResult result) => ConfrontationWriter.ToText(_kb, nameA, nameB, result);

    private Task<T> RunExclusive<T>(Func<T> work, CancellationToken cancel)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            throw new InvalidOperationException("Un calcul est déjà en cours.");
        return Task.Run(() =>
        {
            try { return work(); }
            finally { Volatile.Write(ref _busy, 0); }
        }, CancellationToken.None);
    }

    private sealed class Relay<T>(Action<T> f) : IProgress<T> { public void Report(T value) => f(value); }
}
