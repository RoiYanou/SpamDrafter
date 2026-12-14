using System.Text.Json;
using System.Collections.ObjectModel;
using SpamDrafter.Core.Account;

namespace SpamDrafter.App.ViewModels;

public sealed record MatchLine(string Result, string Header, string Mine, string Theirs)
{
    public string ResultColor => Result switch { "Victoire" => StatsDashboard.Win, "Nul" => StatsDashboard.Draw, _ => StatsDashboard.Loss };
}

/// <summary>Le joueur montré : son pseudo et son image de profil.</summary>
public sealed record ProfileSheet(string Name)
{
    public string? Avatar { get; init; }
}

/// <summary>Un succès affiché : paliers obtenus (★), progression vers le palier suivant.</summary>
public sealed record TierChip(string Text, bool Done);

public sealed record AchievementLine(string Title, string Description, string Stars, string Progress, double Fraction, bool Started, bool Complete)
{
    /// <summary>Les paliers du succès, du premier au dernier (cochés quand ils sont obtenus).</summary>
    public IReadOnlyList<TierChip> Chips { get; init; } = [];
    public bool HasChips => Chips.Count > 1;
    /// <summary>Au moins un palier (ou un niveau de maîtrise) atteint.</summary>
    public bool Done { get; init; }
    /// <summary>Récompense du succès, quand il y en a une (texte court).</summary>
    public string Reward { get; init; } = "";
    public bool HasReward => Reward.Length > 0;
    /// <summary>Code demandé au serveur pour la récolte.</summary>
    public string Code { get; init; } = "";
    /// <summary>Poussière obtenue et pas encore récoltée.</summary>
    public int Pending { get; init; }
    public bool CanCollect => Pending > 0;
    public string CollectText => $"Récolter {Pending:N0} ✦";
}

public sealed class AchievementGroup(string name, IReadOnlyList<AchievementLine> items) : ViewModelBase
{
    public string Name { get; } = name;
    public IReadOnlyList<AchievementLine> Items { get; } = items;
    /// <summary>Ce que la catégorie rapporte, ou comment elle marche.</summary>
    public string Note { get; init; } = "";
    public string Icon { get; init; } = "★";
    public string Color { get; init; } = "#FFD84D";
    /// <summary>Catégorie affichée dans l'onglet Succès.</summary>
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    private bool _selected;
    /// <summary>Succès terminés et nombre de succès de la catégorie.</summary>
    public int Done => Items.Count(i => i.Complete);
    public bool HasPending => Items.Any(i => i.CanCollect);
    public string Summary => Name == "Maîtrise de cartes" ? $"{Items.Count} carte{(Items.Count > 1 ? "s" : "")}" : $"{Done} / {Items.Count}";
}

/// <summary>Une carte montrée dans son contour de maîtrise (emplacement de la vitrine, ou carte proposée au choix).</summary>
public sealed record MasteryCard(int Slot, string? CardId, string Name, int Level)
{
    public bool Empty => CardId is null;
    /// <summary>Vitrine d'un autre joueur : un emplacement vide n'invite pas à choisir.</summary>
    public bool ReadOnly { get; init; }
    public string? Hint => CardId is not null ? $"{Name} · maîtrise niveau {Level}" : ReadOnly ? null : "Choisir une carte à montrer";
    public string Caption => CardId is null ? "" : $"Niv. {Level}";
}

/// <summary>Succès pas encore commencé : affiché plus pâle.</summary>
/// <summary>Illustrations des cartes pour les graphiques (donnée par l'application une fois les données du jeu lues).</summary>
public static class CardPictures
{
    public static Func<string?, Avalonia.Media.Imaging.Bitmap?>? Provider { get; set; }
    public static readonly Avalonia.Data.Converters.FuncValueConverter<string?, Avalonia.Media.Imaging.Bitmap?> Image = new(k => k is null ? null : Provider?.Invoke(k));
}

/// <summary>Icônes des rangs (données par l'application une fois les données du jeu lues).</summary>
public static class RankPictures
{
    public static Func<string?, Avalonia.Media.Imaging.Bitmap?>? Provider { get; set; }
    public static readonly Avalonia.Data.Converters.FuncValueConverter<string?, Avalonia.Media.Imaging.Bitmap?> Image = new(p => p is null ? null : Provider?.Invoke(p));
}

public static class AchievementLook
{
    /// <summary>Couleur hexadécimale (« #RRGGBB ») → pinceau, pour les graphiques.</summary>
    public static readonly Avalonia.Data.Converters.FuncValueConverter<string?, Avalonia.Media.IBrush?> Hex = new(h => h is null ? null : new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(h)));
    /// <summary>Initiale d'un pseudo, pour la pastille de profil sans image.</summary>
    public static readonly Avalonia.Data.Converters.FuncValueConverter<string?, string> Initial = new(n => string.IsNullOrEmpty(n) ? "?" : n[..1].ToUpperInvariant());
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Media.IBrush?> CompleteBorder = new(c => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(c ? "#FFD84D" : "#33FFFFFF")));
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Media.IBrush?> CompleteFill = new(c => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(c ? "#FFD84D" : "#44FFFFFF")));
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Media.IBrush?> ChipText = new(c => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(c ? "#2A1E4F" : "#CCFFFFFF")));
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, string> Badge = new(c => c ? "✓" : "★");
    /// <summary>Fraction (0 à 1) → angle de l'anneau (degrés).</summary>
    public static readonly Avalonia.Data.Converters.FuncValueConverter<double, double> Sweep = new(f => Math.Clamp(f * 360, 0, 359.9));
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, double> Dim = new(started => started ? 1 : 0.6);
}

/// <summary>
/// « Statistiques » (les siennes, l'historique gardé, le profil public) et « Joueurs » (profils que les autres ont activés).
/// </summary>
public sealed class ProfileViewModel : ViewModelBase
{
    private const int PageSize = 30;
    private readonly AccountClient _client;
    private readonly Func<string?> _token;
    private bool _visible;

    public ProfileViewModel(AccountClient client, Func<string?> token)
    {
        _client = client;
        _token = token;
        Look = new CosmeticsPanel(client, token);
        ShowCardShowcase();   // trois emplacements, même avant toute lecture
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync());
        MoreCommand = new RelayCommand(_ => _ = MoreAsync());
        SearchCommand = new RelayCommand(_ => _ = SearchAsync());
        OpenPlayerCommand = new RelayCommand(p => { if (p is FoundPlayer f) _ = OpenPlayerAsync(f); });
        BackCommand = new RelayCommand(_ => Other = null);
        RefreshOtherCommand = new RelayCommand(_ => _ = RefreshOtherAsync(), _ => !_otherRefreshing);
        ReloadCommand = RefreshCommand;
    }

    public RelayCommand RefreshCommand { get; }
    /// <summary>Relit le profil ouvert (ce que le serveur en sait : il est tenu à jour après chaque partie).</summary>
    public RelayCommand RefreshOtherCommand { get; }
    /// <summary>Le bouton « Actualiser » de la page : son propre profil, ou celui qu'on consulte.</summary>
    public RelayCommand ReloadCommand { get; private set; }
    private bool _otherRefreshing;
    private FoundPlayer? _opened;

    // ----- La même page pour soi et pour un joueur recherché -----
    /// <summary>L'identifiant SPAM du joueur montré quand ce n'est pas le sien.</summary>
    private string? _otherId;
    public bool IsOwn => _otherId is null;
    /// <summary>Profil privé d'un autre : seul le bandeau se montre.</summary>
    public bool IsPrivate { get; private set; }
    public bool ShowDetails => !IsPrivate;
    public string PrivateText => "Profil trouvé : ce joueur a choisi de le garder privé. Seul son bandeau est visible.";
    public string MonthsNote => IsOwn ? "Vert : victoires. Rouge : le reste. Depuis que ton compte est relié." : "Vert : victoires. Rouge : le reste.";
    public string HeadName => Mine?.Name ?? "";

    /// <summary>L'image de profil SPAM (donnée par l'application).</summary>
    public Func<string?, Avalonia.Media.Imaging.Bitmap?> AvatarOf { get; set; } = _ => null;
    public Avalonia.Media.Imaging.Bitmap? AvatarImage => Mine?.Avatar is { } id ? AvatarOf(id) : null;
    public bool HasAvatar => AvatarImage is not null;
    public bool NoAvatar => AvatarImage is null;

    // Vitrine et compteurs de pin's : les siens viennent de l'onglet Pin's, ceux d'un autre de son profil.
    public IReadOnlyList<ShowcaseSlot> PinSlots { get => _pinSlots; set => Set(ref _pinSlots, value); }
    private IReadOnlyList<ShowcaseSlot> _pinSlots = [];
    /// <summary>Sur le profil d'un autre, cliquer ne fait rien ; sans commande, le bouton serait désactivé et le pin's ne réagirait plus à la souris.</summary>
    public RelayCommand PickPinCommand { get; set; } = new(_ => { });
    public Donut? PinDonut { get => _pinDonut; set => Set(ref _pinDonut, value); }
    private Donut? _pinDonut;
    public IReadOnlyList<PinCount> PinCounts { get => _pinCounts; set => Set(ref _pinCounts, value); }
    private IReadOnlyList<PinCount> _pinCounts = [];
    /// <summary>Le cercle « Pin's obtenus » d'un autre joueur, depuis ses points (donné par l'application).</summary>
    public Func<long, Donut?> PinDonutOf { get; set; } = _ => null;

    /// <summary>Titre, vitrine et autres cosmétiques du joueur.</summary>
    public CosmeticsPanel Look { get; }
    public CardTable Table { get; } = new();
    /// <summary>Toutes les cartes du jeu et le nombre de talents à débloquer (données par l'application).</summary>
    public IReadOnlyList<(string Id, string Name)> AllCards { get; set; } = [];
    public int TalentTotal { get; set; }
    public IReadOnlyList<Donut> CardDonuts { get => _cardDonuts; private set => Set(ref _cardDonuts, value); }
    private IReadOnlyList<Donut> _cardDonuts = [];
    public RelayCommand MoreCommand { get; }
    public RelayCommand SearchCommand { get; }
    public RelayCommand OpenPlayerCommand { get; }
    public RelayCommand BackCommand { get; }

    /// <summary>Noms des cartes et des talents, donnés par l'application une fois les données du jeu lues.</summary>
    public Func<string, string?> CardName { get; set; } = _ => null;
    public Func<string, string?> TalentName { get; set; } = _ => null;
    public Func<string, string?> ElementName { get; set; } = _ => null;

    /// <summary>La vitrine d'un joueur, en images (donnée par l'application).</summary>
    public Func<PinSummary, IReadOnlyList<ShowcaseSlot>> PinShowcase { get; set; } = _ => [];
    /// <summary>Le rang d'un score d'étoiles (donné par l'application ; null si la base ne décrit pas les rangs).</summary>
    public Func<long?, RankShown?> RankOf { get; set; } = _ => null;

    // ----- Succès -----
    // ---------- catégories de la page Statistiques ----------
    private string _tab = "Games";
    public bool IsGamesTab => _tab == "Games";
    public bool IsCardsTab => _tab == "Cards";
    public bool IsTournamentsTab => _tab == "Tournaments";
    public bool IsPinsTab => _tab == "Pins";
    public bool IsAchievementsTab => _tab == "Achievements";
    public RelayCommand TabCommand => _tabCommand ??= new RelayCommand(p =>
    {
        if (p is not string tab) return;
        _tab = tab;
        foreach (var n in new[] { nameof(IsGamesTab), nameof(IsCardsTab), nameof(IsTournamentsTab), nameof(IsPinsTab), nameof(IsAchievementsTab) }) Raise(n);
    });
    private RelayCommand? _tabCommand;

    public ObservableCollection<AchievementGroup> Achievements { get; } = new();
    public bool HasAchievementCount => Achievements.Count > 0;
    public string AchievementsStatus { get => _achievementsStatus; private set { if (Set(ref _achievementsStatus, value)) Raise(nameof(HasAchievementsStatus)); } }
    private string _achievementsStatus = "";
    public bool HasAchievementsStatus => AchievementsStatus.Length > 0;
    /// <summary>Au moins un succès attend d'être récolté (signal sur l'onglet « Succès »).</summary>
    public bool HasPendingRewards => Achievements.Any(g => g.HasPending);

    /// <summary>Appelé avec les éléments dont le succès « Thème » est obtenu : le thème de couleur correspondant se débloque.</summary>
    public Action<IReadOnlyCollection<string>>? ThemesUnlocked { get; set; }

    /// <summary>Catégorie de succès affichée (les autres sont dans leurs onglets).</summary>
    public AchievementGroup? SelectedGroup { get => _selectedGroup; private set => Set(ref _selectedGroup, value); }
    private AchievementGroup? _selectedGroup;
    private void Select(AchievementGroup? g)
    {
        foreach (var x in Achievements) x.IsSelected = ReferenceEquals(x, g);
        SelectedGroup = g;
    }
    private RelayCommand? _selectGroup;
    public RelayCommand SelectGroupCommand => _selectGroup ??= new RelayCommand(p => { if (p is AchievementGroup g) Select(g); });

    /// <summary>Poussière d'étoile gagnée avec les succès et la maîtrise depuis le début (tiret : pas encore lue).</summary>
    public string EarnedText => EarnedNumber + " ✦";
    public string EarnedNumber => _earned is { } n ? n.ToString("N0") : "—";
    private long? _earned;
    /// <summary>Les succès réussis seulement (onglet « Succès » des statistiques).</summary>
    public ObservableCollection<AchievementGroup> DoneAchievements { get; } = new();
    public bool HasNoDoneAchievement => DoneAchievements.Count == 0;

    private void ShowDone()
    {
        DoneAchievements.Clear();
        foreach (var g in Achievements)
        {
            var done = g.Items.Where(i => i.Done).Select(i => i with { Chips = i.Chips.Where(x => x.Done).ToList() }).ToList();
            if (done.Count > 0) DoneAchievements.Add(new(g.Name, done) { Icon = g.Icon, Color = g.Color });
        }
        Raise(nameof(HasNoDoneAchievement));
    }

    public async Task LoadAchievementsAsync()
    {
        if (_token() is not { } token) return;
        AchievementsStatus = "Chargement…";
        var r = await _client.MyAchievementsAsync(token);
        if (!r.Ok || r.Value is null) { AchievementsStatus = "Succès indisponibles pour le moment."; return; }
        await ApplyAchievementsAsync(r.Value);
    }

    /// <summary>Relecture discrète (toutes les 30 s et au retour sur la fenêtre) : un succès gagné dans SPAM apparaît tout
    /// seul. L'écran n'est reconstruit que si quelque chose a changé.</summary>
    public async Task RefreshAchievementsAsync()
    {
        if (_refreshing || _collecting || _token() is not { } token) return;
        _refreshing = true;
        try
        {
            var r = await _client.MyAchievementsAsync(token);
            if (r.Ok && r.Value is { } list && JsonSerializer.Serialize(list) != _seenAchievements) await ApplyAchievementsAsync(list);
        }
        finally { _refreshing = false; }
    }

    private bool _refreshing;
    private string _seenAchievements = "";

    private async Task ApplyAchievementsAsync(IReadOnlyList<SpamDrafter.Core.Account.Achievement> list)
    {
        _seenAchievements = JsonSerializer.Serialize(list);
        await LoadMasteryAsync();
        var previous = SelectedGroup?.Name;
        Achievements.Clear();
        foreach (var g in Group(list)) Achievements.Add(g);
        Select(Achievements.FirstOrDefault(g => g.Name == previous) ?? Achievements.FirstOrDefault());
        AchievementsLoaded?.Invoke(Achievements);
        ThemesUnlocked?.Invoke(list.Where(a => a.Code.StartsWith("theme:", StringComparison.Ordinal) && a.Target is not null && a.Obtained is { Count: > 0 }).Select(a => a.Target!).ToList());
        ShowDone();
        Raise(nameof(HasAchievementCount));
        AchievementsStatus = "";
        Raise(nameof(HasAchievementsStatus));
        Raise(nameof(HasPendingRewards));
    }

    /// <summary>Affiche le solde de poussière pendant l'animation de récolte (donné par l'application).</summary>
    public Action<long>? DustShown { get; set; }
    /// <summary>De la poussière vient d'être récoltée (titre du succès, montant).</summary>
    public Action<string, int>? Rewarded { get; set; }
    /// <summary>Les succès viennent d'être lus (la cloche annonce les nouveaux).</summary>
    public Action<IReadOnlyList<AchievementGroup>>? AchievementsLoaded { get; set; }
    /// <summary>Le joueur possède-t-il cette carte dans SPAM (donné par l'application) ?</summary>
    public Func<string, bool> Owns { get; set; } = _ => false;
    private bool _collecting;

    /// <summary>Récolte un succès ; null si rien n'a été versé.</summary>
    public async Task<Harvest?> CollectAsync(AchievementLine line)
    {
        if (_collecting || !line.CanCollect || _token() is not { } token) return null;
        _collecting = true;
        try
        {
            var r = await _client.HarvestAsync(token, line.Code);
            if (r.Ok && r.Value is { Amount: > 0 } won) Rewarded?.Invoke(line.Title, won.Amount);
            if (!r.Ok || r.Value is null) { AchievementsStatus = "La récolte n'a pas pu se faire : réessaie dans un instant."; return null; }
            await LoadAchievementsAsync();
            _ = Look.LoadAsync();   // la récolte peut donner un titre ou une bannière
            return r.Value;
        }
        finally { _collecting = false; }
    }

    private const string MasteryGroupName = "Maîtrise de cartes";
    private static readonly (string Key, string Name, string Icon, string Color, string Note)[] Families =
    [
        ("permanent", "Permanents", "♾️", "#5BE37D", "Sans fin pour les niveaux, les parties, les tournois, les cartes et les talents."),
        ("themes", "Thèmes élémentaires", "🎨", "#FF9AE0", "Les 6 thèmes réussis donnent la bannière « élémentaire »."),
        ("challenges", "Challenges", "🏆", "#FFD84D", "Pour valider un challenge :\n1. Dans SpamDrafter, crée d'abord le deck avec la restriction du challenge (onglet « Challenges »).\n2. Gagne ensuite une partie dans SPAM avec ce même deck.\nLes talents et l'ordre des cartes ne comptent pas. Seules les parties jouées après la création du deck sont prises en compte."),
        ("secrets", "Secrets", "❔", "#B28DFF", "Leur nom et leur condition restent masqués tant qu'ils ne sont pas réussis."),
    ];

    private List<AchievementGroup> Group(IReadOnlyList<SpamDrafter.Core.Account.Achievement> list)
    {
        var groups = Families.Select(f => new AchievementGroup(f.Name, list.Where(a => a.Family == f.Key).Select(Line).OrderByDescending(l => l.CanCollect).ToList())
            { Icon = f.Icon, Color = f.Color, Note = f.Note }).ToList();
        // Les secrets pas encore réussis : présents mais masqués, pour savoir combien il en reste.
        var secrets = groups.FindIndex(g => g.Name == "Secrets");
        if (secrets >= 0)
        {
            var shown = groups[secrets];
            var hidden = Enumerable.Range(0, Math.Max(0, SecretAchievements.Count - shown.Items.Count)).Select(i =>
                new AchievementLine("Succès secret", "??? Réussis-le pour découvrir son nom et sa condition.", "", "???", 0, false, false) { Code = "secret:cache-" + i });
            groups[secrets] = new(shown.Name, [.. shown.Items, .. hidden]) { Icon = shown.Icon, Color = shown.Color, Note = shown.Note };
        }
        groups.Insert(3, MasteryGroup());
        return groups;
    }

    private AchievementGroup MasteryGroup()
    {
        var lines = _mastery.Where(m => CardName(m.Key) is not null).OrderByDescending(m => _pending.GetValueOrDefault(m.Key) > 0).ThenByDescending(m => m.Value).ThenBy(m => Card(m.Key), StringComparer.CurrentCulture).Select(m =>
        {
            var level = Mastery.Level(m.Value);
            var inLevel = m.Value % Mastery.XpPerLevel;
            return new AchievementLine(Card(m.Key), $"Niveau {level}", "", $"{inLevel} / {Mastery.XpPerLevel} XP", inLevel / (double)Mastery.XpPerLevel, true, false)
            {
                Done = level > 0, Code = "maitrise:" + m.Key, Pending = _pending.GetValueOrDefault(m.Key),
                Reward = level < Mastery.TitleLevel ? $"Titre de la carte au niveau {Mastery.TitleLevel}" : "Titre de la carte obtenu",
            };
        }).ToList();
        return new(MasteryGroupName, lines)
        {
            Icon = "🃏", Color = "#7DE3FF",
            Note = $"Victoire ou égalité : {Mastery.WinXp} XP ; défaite : {Mastery.LossXp} XP. {Mastery.XpPerLevel} XP par niveau, sans limite, et {Mastery.DustPerLevel} ✦ à chaque niveau.",
        };
    }

    private string Target(SpamDrafter.Core.Account.Achievement a, string text) =>
        text.Replace("{carte}", a.Target is { } t ? Card(t) : "?");

    internal AchievementLine Line(SpamDrafter.Core.Account.Achievement a)
    {
        var got = Math.Min(a.Obtained?.Count ?? 0, a.Tiers.Count);
        var next = got < a.Tiers.Count ? a.Tiers[got] : a.Tiers[^1];
        var title = Target(a, a.Title);
        if (a.Code.StartsWith("theme:", StringComparison.Ordinal) && a.Target is { } e) title += " : " + (ElementName(e) ?? e);
        var description = Target(a, a.Description).Replace("{n}", next.ToString("N0"));
        var v = a.Value ?? 0;
        var complete = got == a.Tiers.Count;
        var progress = complete ? "terminé" : a.Tiers is [1] ? "à réussir" : $"{v:N0} / {next:N0}";
        var fraction = complete ? 1 : Math.Clamp((double)v / next, 0, 1);
        var stars = new string('★', got) + new string('☆', a.Tiers.Count - got);
        var chips = a.Tiers.Select((t, i) => new TierChip(a.Labels is { } l && i < l.Count ? l[i] : t.ToString("N0"), i < got)).ToList();
        var reward = a.Reward <= 0 ? "" : $"Récompense : {a.Reward} ✦" + (a.Tiers.Count > 1 ? " par palier" : "") + (a.Bonus is { } b ? " et " + b : "");
        return new(title, description, stars, progress, fraction, got > 0 || v > 0, complete) { Chips = chips, Done = got > 0, Reward = reward, Code = a.Code, Pending = a.Pending };
    }

    // ----- Maîtrise des cartes et vitrine de 3 cartes -----
    private Dictionary<string, long> _mastery = new();
    private Dictionary<string, int> _pending = new();
    private string?[] _cardShowcase = new string?[Mastery.ShowcaseSize];
    public ObservableCollection<MasteryCard> CardShowcase { get; } = new();
    public ObservableCollection<MasteryCard> CardChoices { get; } = new();
    /// <summary>Emplacement de la vitrine en cours de choix (-1 : aucun).</summary>
    private int _pickingSlot = -1;
    public bool IsPickingCard => _pickingSlot >= 0;
    public string PickerHint => CardChoices.Count > 0 ? "Tes cartes, avec leur plus haut contour de maîtrise." : "Aucune carte connue : importe tes cartes avec le bouton « Importer » du bandeau.";

    private MasteryCard Shown(string? id, int slot, long xp) => new(slot, id, id is null ? "" : Card(id), Mastery.Level(xp));

    private void ShowCardShowcase()
    {
        CardShowcase.Clear();
        for (var i = 0; i < _cardShowcase.Length; i++)
            CardShowcase.Add(Shown(_cardShowcase[i], i, _cardShowcase[i] is { } id ? _mastery.GetValueOrDefault(id) : 0));
    }

    private async Task LoadMasteryAsync()
    {
        if (_token() is not { } token) return;
        var r = await _client.MyMasteryAsync(token);
        if (!r.Ok || r.Value is null) return;
        _mastery = r.Value.Cards.ToDictionary(c => c.Card, c => c.Xp);
        _pending = r.Value.Cards.ToDictionary(c => c.Card, c => c.Pending);
        _cardShowcase = Enumerable.Range(0, Mastery.ShowcaseSize).Select(i => i < r.Value.Showcase.Count ? r.Value.Showcase[i] : null).ToArray();
        ShowCardShowcase();
        _earned = r.Value.Earned;
        Raise(nameof(EarnedText));
        Raise(nameof(EarnedNumber));
        RebuildDashboard();
    }

    private RelayCommand? _pickCard, _chooseCard, _removeCard, _closeCards;
    public RelayCommand PickCardCommand => _pickCard ??= new RelayCommand(p =>
    {
        if (p is not MasteryCard slot || !IsOwn) return;
        CardChoices.Clear();
        var others = _cardShowcase.Where((_, i) => i != slot.Slot).ToHashSet();
        // Les cartes du joueur : sa collection, plus celles qu'il a jouées.
        foreach (var c in AllCards.Where(c => !others.Contains(c.Id) && (Owns(c.Id) || _mastery.ContainsKey(c.Id))).OrderByDescending(c => _mastery.GetValueOrDefault(c.Id)).ThenBy(c => c.Name, StringComparer.CurrentCulture))
            CardChoices.Add(Shown(c.Id, slot.Slot, _mastery.GetValueOrDefault(c.Id)));
        _pickingSlot = slot.Slot;
        Raise(nameof(IsPickingCard));
        Raise(nameof(PickerHint));
    });
    public RelayCommand ChooseCardCommand => _chooseCard ??= new RelayCommand(p => { if (p is MasteryCard c) _ = ShowCardAsync(c.CardId); });
    public RelayCommand RemoveCardCommand => _removeCard ??= new RelayCommand(_ => _ = ShowCardAsync(null));
    public RelayCommand CloseCardsCommand => _closeCards ??= new RelayCommand(_ => ClosePicker());

    private void ClosePicker() { _pickingSlot = -1; CardChoices.Clear(); Raise(nameof(IsPickingCard)); }

    private async Task ShowCardAsync(string? cardId)
    {
        var slot = _pickingSlot;
        ClosePicker();
        if (slot < 0 || _token() is not { } token) return;
        var next = (string?[])_cardShowcase.Clone();
        next[slot] = cardId;
        if (!(await _client.SetMasteryShowcaseAsync(token, next)).Ok) { Status = "La vitrine n'a pas pu être enregistrée."; return; }
        _cardShowcase = next;
        ShowCardShowcase();
    }

    // ----- Les miennes -----
    public ProfileSheet? Mine
    {
        get => _mine;
        private set
        {
            if (!Set(ref _mine, value)) return;
            foreach (var n in new[] { nameof(HasMine), nameof(HeadName), nameof(AvatarImage), nameof(HasAvatar), nameof(NoAvatar) }) Raise(n);
        }
    }
    private ProfileSheet? _mine;
    public bool HasMine => Mine is not null;
    private ProfileSummary? _mineSummary;
    private readonly List<MatchRecord> _mineMatches = new();
    /// <summary>Graphiques de l'onglet « Statistiques » (null tant que le profil n'est pas lu).</summary>
    public StatsDashboard? Dashboard { get => _dashboard; private set { if (Set(ref _dashboard, value)) Raise(nameof(HasDashboard)); } }
    private StatsDashboard? _dashboard;
    public bool HasDashboard => _dashboard is not null;
    private void RebuildDashboard()
    {
        Dashboard = _mineSummary is { } s ? StatsDashboard.Build(s, _mineMatches, Card, RankOf) : null;
        var played = (_mineSummary?.MostPlayed ?? []).Where(c => c.Card is not null).GroupBy(c => c.Card!).ToDictionary(g => g.Key, g => g.First());
        CardDonuts = _mineSummary is { } m
            ? [new("Cartes", m.CardCount ?? 0, AllCards.Count, "#FFD84D"), new("Talents", m.Talents ?? 0, TalentTotal, "#FF9AE0")]
            : [];
        // Le jeu ne compte que les cartes les plus jouées : les parties gardées complètent. Jamais jouée : pas affichée.
        var kept = _mineMatches.SelectMany(m => (m.Cards ?? []).Select(c => (c.Card, Won: m.Result == "victoire"))).Where(x => x.Card is not null)
            .GroupBy(x => x.Card!).ToDictionary(g => g.Key, g => (Games: (long)g.Count(), Wins: (long)g.Count(x => x.Won)));
        Table.Set(AllCards.Select(c =>
        {
            var (games, wins) = kept.GetValueOrDefault(c.Id);
            if (played.TryGetValue(c.Id, out var p) && (p.Games ?? 0) >= games) (games, wins) = (p.Games ?? 0, p.Wins ?? 0);
            return new CardRow(c.Name, games, wins) with { Id = c.Id, Xp = _mastery.GetValueOrDefault(c.Id) };
        }).Where(r => r.Games > 0 || r.Xp > 0).ToList());
    }
    /// <summary>Les parties affichées : cinq, puis dix de plus à chaque fois.</summary>
    public ObservableCollection<MatchLine> ShownMatches { get; } = new();
    private const int FirstMatches = 5, MoreMatches = 10;
    private int _shownMatches = FirstMatches;
    private bool _serverHasMore;
    private void ShowMatches()
    {
        for (var i = ShownMatches.Count; i < Math.Min(_shownMatches, Matches.Count); i++) ShownMatches.Add(Matches[i]);
        HasMore = ShownMatches.Count < Matches.Count || _serverHasMore;
    }
    public ObservableCollection<MatchLine> Matches { get; } = new();
    private DateTimeOffset? _oldest;
    public bool HasMore { get => _hasMore; private set => Set(ref _hasMore, value); }
    private bool _hasMore;
    public string Status { get => _status; private set => Set(ref _status, value); }
    private string _status = "";
    public string MatchesTitle { get => _matchesTitle; private set => Set(ref _matchesTitle, value); }
    private string _matchesTitle = "";

    /// <summary>Case « Mon profil est visible des autres ».</summary>
    public bool IsPublic
    {
        get => _visible;
        set
        {
            if (_visible == value) return;
            _visible = value;
            Raise(nameof(IsPublic));
            _ = PublishAsync(value);
        }
    }

    public async Task LoadAsync()
    {
        if (_token() is not { } token) return;
        _ = Look.LoadAsync();
        _ = LoadMasteryAsync();
        Status = "Chargement…";
        var r = await _client.MyProfileAsync(token);
        if (!r.Ok || r.Value is null) { Status = "Statistiques indisponibles pour le moment."; return; }
        _visible = r.Value.Visible;
        Raise(nameof(IsPublic));
        _mineSummary = r.Value.Summary;
        Mine = r.Value.Summary is { } s ? Sheet(s) : null;
        MatchesTitle = r.Value.Matches > 0 ? $"Historique ({r.Value.Matches} partie{(r.Value.Matches > 1 ? "s" : "")} gardée{(r.Value.Matches > 1 ? "s" : "")})" : "";
        Status = Mine is null ? "Tes statistiques arrivent : le compte « SpamDrafter » les lit dans la minute. Clique sur « Actualiser » ensuite." : "";
        var m = await _client.MyMatchesAsync(token, null);
        Matches.Clear();
        ShownMatches.Clear();
        _shownMatches = FirstMatches;
        _mineMatches.Clear();
        _oldest = null;
        Add(m.Value);
        await LoadMonthsAsync(token, m.Value);
    }

    /// <summary>Les parties des douze derniers mois, mois par mois (victoires en bas, autres résultats au-dessus).</summary>
    public ObservableCollection<MonthBar> Months { get; } = new();
    public bool HasMonths => Months.Count > 0;

    private async Task LoadMonthsAsync(string token, List<MatchRecord>? first)
    {
        // Tout l'historique gardé, page par page.
        var all = new List<MatchRecord>(first ?? []);
        var page = first;
        for (var i = 0; i < 100 && page is { Count: PageSize }; i++)
        {
            page = (await MatchesAsync(token, page[^1].Date)).Value;
            if (page is not null) all.AddRange(page);
        }
        if (_token() != token) return;
        Months.Clear();
        foreach (var bar in MonthBar.Build(all, DateTime.Today)) Months.Add(bar);
        Raise(nameof(HasMonths));
    }

    private Task<AccountResult<List<MatchRecord>>> MatchesAsync(string token, DateTimeOffset? before) =>
        _otherId is { } id ? _client.PlayerMatchesAsync(token, id, before) : _client.MyMatchesAsync(token, before);

    private async Task RefreshAsync()
    {
        if (_token() is not { } token) return;
        var r = await _client.RefreshProfileAsync(token);
        if (!r.Ok) { Status = r.Status == AccountCallStatus.TooManyAttempts ? "Patiente un peu avant d'actualiser à nouveau." : "Actualisation impossible pour le moment."; return; }
        Status = "Lecture demandée…";
        await Task.Delay(TimeSpan.FromSeconds(12));   // le bot consulte la liste toutes les minutes au plus
        await LoadAsync();
    }

    private async Task MoreAsync()
    {
        _shownMatches += MoreMatches;
        if (_shownMatches > Matches.Count && _serverHasMore && _token() is { } token && _oldest is { } d) Add((await MatchesAsync(token, d)).Value);
        else ShowMatches();
    }

    private void Add(List<MatchRecord>? matches)
    {
        foreach (var m in matches ?? []) { Matches.Add(Line(m)); _mineMatches.Add(m); _oldest = m.Date; }
        _serverHasMore = matches?.Count == PageSize;
        ShowMatches();
        RebuildDashboard();
    }

    private async Task PublishAsync(bool visible)
    {
        if (_token() is not { } token) return;
        var r = await _client.SetProfileVisibleAsync(token, visible);
        if (r.Ok) { Status = visible ? "Ton profil est maintenant visible des utilisateurs de SpamDrafter." : "Ton profil n'est plus visible."; return; }
        _visible = !visible;
        Raise(nameof(IsPublic));
        Status = "Le changement n'a pas pu être enregistré.";
    }

    // ----- Les autres joueurs -----
    public string Query { get => _query; set => Set(ref _query, value); }
    private string _query = "";
    public ObservableCollection<FoundPlayer> Found { get; } = new();
    public string SearchStatus { get => _searchStatus; private set => Set(ref _searchStatus, value); }
    private string _searchStatus = "";
    /// <summary>Le profil ouvert depuis la recherche : la même page que la sienne.</summary>
    public ProfileViewModel? Other { get => _other; private set { if (Set(ref _other, value)) { Raise(nameof(HasOther)); Raise(nameof(IsSearching)); } } }
    private ProfileViewModel? _other;
    public bool HasOther => Other is not null;
    public bool IsSearching => Other is null;

    private async Task SearchAsync()
    {
        if (_token() is not { } token || Query.Trim().Length == 0) return;
        var r = await _client.SearchPlayersAsync(token, Query.Trim());
        Found.Clear();
        foreach (var f in r.Value ?? []) Found.Add(f);
        SearchStatus = r.Status == AccountCallStatus.TooManyAttempts ? "Trop de recherches d'affilée : patiente un peu."
            : !r.Ok ? "Recherche impossible pour le moment."
            : Found.Count == 0 ? "Aucun joueur de SpamDrafter ne porte ce pseudo." : "";
    }

    private async Task RefreshOtherAsync()
    {
        if (_opened is not { } player || Other is not { } shown || _otherRefreshing) return;
        _otherRefreshing = true;
        RefreshOtherCommand.RaiseCanExecuteChanged();
        await OpenPlayerAsync(player, shown._tab);
        await Task.Delay(TimeSpan.FromSeconds(5));   // pas de rafale de clics
        _otherRefreshing = false;
        RefreshOtherCommand.RaiseCanExecuteChanged();
    }

    private async Task OpenPlayerAsync(FoundPlayer player, string tab = "Games")
    {
        if (_token() is not { } token) return;
        var r = await _client.PlayerProfileAsync(token, player.Id);
        if (r.Status == AccountCallStatus.TooManyAttempts) { SearchStatus = "Trop de profils ouverts d'affilée : patiente un peu."; return; }
        if (!r.Ok || r.Value?.Summary is null) { SearchStatus = "Ce profil n'est plus visible."; Other = null; return; }
        var other = new ProfileViewModel(_client, _token)
        {
            _otherId = player.Id, CardName = CardName, TalentName = TalentName, ElementName = ElementName, RankOf = RankOf,
            _tab = tab, ReloadCommand = RefreshOtherCommand, AllCards = AllCards, TalentTotal = TalentTotal, AvatarOf = AvatarOf, PinShowcase = PinShowcase, PinDonutOf = PinDonutOf,
        };
        await other.ShowOtherAsync(token, r.Value);
        _opened = player;
        SearchStatus = "";
        Other = other;
    }

    /// <summary>Remplit la page avec le profil d'un autre joueur, comme la sienne.</summary>
    private async Task ShowOtherAsync(string token, PublicProfile p)
    {
        var s = p.Summary!;
        IsPrivate = p.Private;
        Look.Show(p.Look);
        _mastery = (p.Cards ?? p.Mastery ?? []).GroupBy(c => c.Card).ToDictionary(g => g.Key, g => g.First().Xp);
        CardShowcase.Clear();
        var shown = p.Mastery ?? [];
        for (var i = 0; i < Mastery.ShowcaseSize; i++)
            CardShowcase.Add((i < shown.Count ? Shown(shown[i].Card, i, shown[i].Xp) : Shown(null, i, 0)) with { ReadOnly = true });
        var filled = p.Pins is { } pins ? PinShowcase(pins) : [];
        PinSlots = Enumerable.Range(0, Mastery.ShowcaseSize).Select(i => i < filled.Count ? filled[i] : new ShowcaseSlot(i) { ReadOnly = true }).ToList();
        _earned = p.Earned;
        _mineSummary = s;
        Mine = Sheet(s);
        RebuildDashboard();
        if (p.Private) return;
        PinCounts = p.Pins is { } counted ? PinsViewModel.CountsOf(counted) : [];
        PinDonut = p.PinPoints is { } points ? PinDonutOf(points) : null;
        foreach (var g in Group(p.Achievements ?? [])) Achievements.Add(g);
        ShowDone();
        MatchesTitle = "Historique";
        Add(p.Matches?.ToList());
        await LoadMonthsAsync(token, p.Matches?.ToList());
    }

    /// <summary>Déconnexion : rien ne reste affiché.</summary>
    public void Clear()
    {
        Mine = null; Dashboard = null; _mineSummary = null; _mineMatches.Clear(); Other = null; _oldest = null; _visible = false; HasMore = false;
        Look.Clear(); ShownMatches.Clear(); CardDonuts = []; Table.Set([]); Matches.Clear(); Found.Clear(); Achievements.Clear(); DoneAchievements.Clear(); Months.Clear(); Raise(nameof(HasMonths)); Raise(nameof(HasPendingRewards)); _earned = null; Raise(nameof(EarnedText)); Raise(nameof(EarnedNumber)); SelectedGroup = null; AchievementsStatus = ""; Raise(nameof(HasAchievementCount));
        Query = ""; Status = ""; SearchStatus = ""; MatchesTitle = "";
        _mastery = new(); _pending = new(); _cardShowcase = new string?[Mastery.ShowcaseSize]; ShowCardShowcase(); ClosePicker();
        Raise(nameof(IsPublic));
    }

    // ----- Mise en forme -----
    private static string N(long? v) => v?.ToString("N0") ?? "—";

    private static ProfileSheet Sheet(ProfileSummary s) => new(s.Name ?? "?") { Avatar = s.Avatar };

    private string Card(string? id) => (id is null ? null : CardName(id)) ?? "Carte inconnue";

    private string Team(IReadOnlyList<MatchCard>? cards) => string.Join(" · ", (cards ?? []).Select(c =>
        Card(c.Card) + (c.Talent is { } t && TalentName(t) is { } n ? $" ({n})" : "")));

    private MatchLine Line(MatchRecord m) => new(
        m.Result switch { "victoire" => "Victoire", "nul" => "Nul", _ => "Défaite" },
        $"contre {m.Opponent ?? "?"} · {m.Mode switch { "Ranked" => "Classée", "Tournament" => "Tournoi", "Normal" => "Normale", "Friend" => "Amicale", _ => m.Mode }} · {m.Date.ToLocalTime():dd/MM/yyyy HH:mm}",
        Team(m.Cards), "En face : " + Team(m.OpponentCards));
}
