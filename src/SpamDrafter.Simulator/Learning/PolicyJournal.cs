using System.Globalization;
using SpamDrafter.Simulator.Data;
using SpamDrafter.Simulator.Engine;
using SpamDrafter.Simulator.Players;

namespace SpamDrafter.Simulator.Learning;

/// <summary>
/// Une partie du journal de la politique (phase 18, lot C) : graine, decks et <b>toutes les décisions</b>, assez pour la
/// rejouer à l'identique (le simulateur est déterministe : même graine + mêmes décisions = même partie).
/// </summary>
/// <param name="Decisions">À chaque décision du tour : numéro de l'action choisie dans <see cref="Duel.LegalActions"/>,
/// <see cref="PolicyJournal.EndTurn"/> (le joueur finit son tour) ou <see cref="PolicyJournal.ForcedEnd"/> (garde-fou).</param>
/// <param name="Choices">Décisions prises pendant les lancers (cibles, options), dans l'ordre (<see cref="Duel.Choices"/>).</param>
public sealed record PolicyGame(int Index, ulong Seed, IReadOnlyList<DuelSlot> Deck0, IReadOnlyList<DuelSlot> Deck1,
    int Winner, int Rounds, string Origin, int[] Decisions, int[] Choices)
{
    /// <summary>Pour chaque décision, ce que la recherche a pensé des choix étudiés (vide : rien cherché) ; null si le joueur ne le dit pas.</summary>
    public IReadOnlyList<StudiedChoice>[]? Studied { get; init; }
    /// <summary>
    /// Partie jouée avec l'ancienne règle de la boutique (capacités lançables boutique ouverte, avant le 29/11/2026) : se rejoue avec
    /// elle. Les lignes écrites depuis portent la marque <see cref="PolicyJournal.NewShopRule"/> dans leur origine.
    /// </summary>
    public bool OldShopRule { get; init; }
}

/// <summary>
/// Journal des choix d'un joueur (phase 18, lot C, D-102), pour apprendre une <b>politique</b> (« quel coup choisir »).
/// <para>
/// Format texte, une partie par ligne : <c>n°;graine;deck0;deck1;vainqueur;tours;origine;décisions;choix</c>
/// (deck : <c>carte:talent|…</c> ; décisions et choix : nombres séparés par des virgules). Pas de positions : elles sont
/// <b>reconstruites en rejouant</b> la partie (<see cref="Replay"/>) ; une nuit de parties tient en quelques dizaines de Mo
/// au lieu de dizaines de Go. Si les deux joueurs disent ce qu'ils pensent de leurs choix (<see cref="IStudyReporter"/>, lot E),
/// un 10ᵉ champ le garde : décisions séparées par des virgules, choix étudiés par des « | ».
/// </para>
/// </summary>
public static class PolicyJournal
{
    public const string Header = "#SDPJ1;n;graine;deck0;deck1;vainqueur;tours;origine;decisions;choix";
    public const int EndTurn = -1;
    public const int ForcedEnd = -2;
    /// <summary>Marque des parties jouées avec la vraie règle de la boutique (ajoutée à l'origine dans le fichier).</summary>
    public const string NewShopRule = "@boutique2";

    /// <summary>Joue une partie (comme <see cref="DuelRunner.Play"/>) en notant chaque décision.</summary>
    public static PolicyGame Play(SimKnowledge kb, int index, ulong seed, IReadOnlyList<DuelSlot> deck0, IReadOnlyList<DuelSlot> deck1,
        IDuelPlayer p0, IDuelPlayer p1, string origin)
    {
        var duel = new Duel(kb, deck0, deck1, seed) { Log = { Enabled = false } };
        var players = new[] { p0, p1 };
        duel.Deciders[0] = p0;
        duel.Deciders[1] = p1;
        duel.Start();
        var decisions = new List<int>();
        var studied = p0 is IStudyReporter && p1 is IStudyReporter ? new List<IReadOnlyList<StudiedChoice>>() : null;
        while (duel.Phase == DuelPhase.Main && duel.Round <= DuelRunner.MaxRounds)
        {
            var n = 0;
            for (; n < DuelRunner.MaxCastsPerTurn && duel.Phase == DuelPhase.Main; n++)
            {
                var options = duel.LegalActions();
                var choice = players[duel.CurrentPlayer].Choose(duel, options);
                studied?.Add(options.Count == 0 ? [] : ((IStudyReporter)players[duel.CurrentPlayer]).LastStudied ?? []);
                if (choice is null) { decisions.Add(EndTurn); break; }
                var k = IndexOf(duel, options, choice);
                decisions.Add(k);
                duel.Apply(options[k]);
            }
            if (duel.Phase != DuelPhase.Main) break;
            if (n == DuelRunner.MaxCastsPerTurn) { decisions.Add(ForcedEnd); studied?.Add([]); }
            duel.EndTurn();
        }
        return new PolicyGame(index, seed, deck0.ToList(), deck1.ToList(), duel.Winner ?? -1, duel.Round, origin,
            decisions.ToArray(), duel.Choices.ToArray()) { Studied = studied?.ToArray(), OldShopRule = duel.CastsDuringShop };
    }

    private static int IndexOf(Duel duel, IReadOnlyList<DuelAction> options, DuelAction choice)
    {
        for (var i = 0; i < options.Count; i++) if (ReferenceEquals(options[i], choice)) return i;
        var r = duel.RefOf(choice);
        for (var i = 0; i < options.Count; i++) if (duel.RefOf(options[i]) == r) return i;
        throw new InvalidOperationException("Le joueur a choisi une action hors de la liste.");
    }

    /// <summary>
    /// Rejoue la partie. Avant chaque décision du tour (sauf la fin forcée), appelle <paramref name="onDecision"/> avec la
    /// partie dans l'état où la décision a été prise, les actions possibles et le choix (numéro, ou <see cref="EndTurn"/>).
    /// La partie passée à <paramref name="onDecision"/> ne doit pas être modifiée.
    /// </summary>
    public static void Replay(SimKnowledge kb, PolicyGame game, Action<Duel, IReadOnlyList<DuelAction>, int>? onDecision) =>
        ReplayNumbered(kb, game, onDecision is null ? null : (duel, options, chosen, _) => onDecision(duel, options, chosen));

    /// <summary>Comme <see cref="Replay"/> ; le rappel reçoit aussi le numéro de la décision dans <see cref="PolicyGame.Decisions"/>.</summary>
    public static void ReplayNumbered(SimKnowledge kb, PolicyGame game, Action<Duel, IReadOnlyList<DuelAction>, int, int>? onDecision)
    {
        var duel = new Duel(kb, game.Deck0, game.Deck1, game.Seed) { Log = { Enabled = false }, CastsDuringShop = game.OldShopRule };
        duel.BeginReplay(game.Choices);
        duel.Start();
        for (var number = 0; number < game.Decisions.Length; number++)
        {
            var d = game.Decisions[number];
            if (duel.Phase != DuelPhase.Main) throw new InvalidOperationException($"Rejeu de la partie {game.Index} : décision après la fin.");
            if (d == ForcedEnd) { duel.EndTurn(); continue; }
            var options = duel.LegalActions();
            if (onDecision is not null)
            {
                // Pause du rejeu : le rappel peut faire essayer des coups au joueur (copies de la partie).
                var left = duel.SuspendReplay();
                onDecision(duel, options, d, number);
                duel.ResumeReplay(left);
            }
            if (d == EndTurn) duel.EndTurn();
            else if (d >= 0 && d < options.Count) duel.Apply(options[d]);
            else throw new InvalidOperationException($"Rejeu de la partie {game.Index} : action n° {d} sur {options.Count}.");
        }
        if (duel.ReplayLeft != 0 || (duel.Winner ?? -1) != game.Winner)
            throw new InvalidOperationException($"Rejeu de la partie {game.Index} : la partie rejouée diffère de l'originale.");
        duel.EndReplay();
    }

    // ================================================================ fichier

    public static string ToLine(PolicyGame g) => string.Join(';',
        g.Index.ToString(CultureInfo.InvariantCulture), g.Seed.ToString(CultureInfo.InvariantCulture), DeckText(g.Deck0), DeckText(g.Deck1),
        g.Winner.ToString(CultureInfo.InvariantCulture), g.Rounds.ToString(CultureInfo.InvariantCulture), g.OldShopRule ? g.Origin : g.Origin + NewShopRule,
        string.Join(',', g.Decisions), string.Join(',', g.Choices))
        + (g.Studied is null ? "" : ";" + string.Join(',', g.Studied.Select(d => string.Join('|', d.Select(c => c.Text)))));

    public static PolicyGame? TryParse(string line)
    {
        if (line.Length == 0 || line[0] == '#') return null;
        var f = line.Split(';');
        if (f.Length is not (9 or 10)) return null;
        try
        {
            // Sans la marque de la nouvelle règle : partie enregistrée avant le 29/11/2026 (ancienne règle de la boutique).
            var newRule = f[6].EndsWith(NewShopRule, StringComparison.Ordinal);
            var game = new PolicyGame(int.Parse(f[0], CultureInfo.InvariantCulture), ulong.Parse(f[1], CultureInfo.InvariantCulture),
                ParseDeck(f[2]), ParseDeck(f[3]), int.Parse(f[4], CultureInfo.InvariantCulture), int.Parse(f[5], CultureInfo.InvariantCulture),
                newRule ? f[6][..^NewShopRule.Length] : f[6], Numbers(f[7]), Numbers(f[8])) { OldShopRule = !newRule };
            if (f.Length == 9) return game;
            var studied = f[9].Split(',').Select(d => (IReadOnlyList<StudiedChoice>)(d.Length == 0 ? [] : d.Split('|').Select(StudiedChoice.Parse).ToArray())).ToArray();
            return studied.Length == game.Decisions.Length ? game with { Studied = studied } : null;   // ligne coupée
        }
        catch (FormatException) { return null; }
        catch (OverflowException) { return null; }
    }

    /// <summary>Parties d'un ou plusieurs fichiers (lignes abîmées ignorées : arrêt brutal pendant l'écriture).</summary>
    public static List<PolicyGame> Read(params string[] paths)
    {
        var games = new List<PolicyGame>();
        foreach (var p in paths)
            foreach (var line in File.ReadLines(p))
                if (TryParse(line) is { } g) games.Add(g);
        return games;
    }

    private static string DeckText(IReadOnlyList<DuelSlot> d) => string.Join('|', d.Select(s => s.CardId + ":" + (s.TalentId ?? "")));

    private static List<DuelSlot> ParseDeck(string text) => text.Split('|').Select(p =>
    {
        var cut = p.IndexOf(':');
        if (cut <= 0) throw new FormatException("Deck illisible.");
        return new DuelSlot(p[..cut], cut == p.Length - 1 ? null : p[(cut + 1)..]);
    }).ToList();

    private static int[] Numbers(string text) => text.Length == 0 ? [] :
        text.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
}
