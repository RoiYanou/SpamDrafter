using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SpamDrafter.App.Views;
using SpamDrafter.Core.Account;
using SpamDrafter.Core.Knowledge;
using SpamDrafter.Core.Pins;

namespace SpamDrafter.App.ViewModels;

/// <summary>Une image 2D d'un pin's dans une rareté, fabriquée seulement quand l'écran la demande.</summary>
public sealed class PinThumb(PinItem pin, PinTier tier) : ViewModelBase
{
    private Bitmap? _image;
    private bool _asked;

    public Bitmap? Image
    {
        get
        {
            if (!_asked) { _asked = true; Ask(this); }
            return _image;
        }
    }

    // File d'attente : les dernières demandées (celles à l'écran) passent d'abord, deux à la fois.
    private static readonly Stack<PinThumb> Pending = new();
    private static int _workers;

    private static void Ask(PinThumb thumb)
    {
        lock (Pending)
        {
            Pending.Push(thumb);
            if (_workers >= 2) return;
            _workers++;
        }
        Task.Run(Work);
    }

    private static void Work()
    {
        while (true)
        {
            PinThumb next;
            lock (Pending)
            {
                if (Pending.Count == 0) { _workers--; return; }
                next = Pending.Pop();
            }
            next.Draw();
        }
    }

    private void Draw()
    {
        try
        {
            const int size = 260;
            var buf = PinItem.Picture(pin.BuildModel(tier), size);
            Dispatcher.UIThread.Post(() =>
            {
                _image = PinItem.ToBitmap(buf, size);
                Raise(nameof(Image));
            });
        }
        catch (Exception) { /* illustration absente : la tuile reste vide */ }
    }
}

/// <summary>Un pin's : sa carte, sa place (1 à 3, ou secret), et ce que le joueur en possède.</summary>
public sealed class PinItem : ViewModelBase
{
    private readonly string _imagePath;
    private readonly PinZone _zone;
    private readonly Dictionary<PinTier, PinThumb> _thumbs = new();

    public PinItem(string cardId, string cardName, string imagePath, PinZone zone, int slot)
    {
        CardId = cardId; CardName = cardName; Slot = slot; _imagePath = imagePath; _zone = zone;
        Name = IsSecret ? PinCatalog.SecretName(cardName)
            : string.IsNullOrWhiteSpace(zone.Name) ? cardName : string.Join(' ', zone.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public string CardId { get; }
    public string CardName { get; }
    public int Slot { get; }
    public string Name { get; }
    /// <summary>Le 4ᵉ pin's de la carte : il a toujours la finition « Secret ».</summary>
    public bool IsSecret => Slot == PinCatalog.SecretSlot;
    public PinRef Ref => new(CardId, Slot);
    public string Number => IsSecret ? "Pin's secret" : $"Pin's {Slot + 1}/3";

    // ----- ce que le joueur possède -----
    private int _points, _news;
    private bool _secretUnlocked, _showAll;
    private PinTier _viewTier = PinTier.Bronze;

    public int Points => _points;
    public PinLevel Level => PinCollection.Level(_points);
    public bool Owned => IsSecret ? _secretUnlocked : _points > 0;
    /// <summary>Montré : possédé, ou en mode « voir tous les pin's ».</summary>
    public bool Visible => Owned || _showAll;
    public bool Locked => !Visible;

    /// <summary>La rareté montrée : la sienne ; en mode « voir tous », celle choisie en haut.</summary>
    public PinTier Tier => IsSecret ? PinTier.Secret : _showAll ? _viewTier : TierOf(Level);
    public static PinTier TierOf(PinLevel level) => level switch
    {
        PinLevel.Silver => PinTier.Argent, PinLevel.Gold => PinTier.Or, PinLevel.Crystal => PinTier.Cristal, _ => PinTier.Bronze,
    };

    public void SetState(int points, int news, bool secretUnlocked, bool showAll, PinTier viewTier)
    {
        _points = points; _news = news; _secretUnlocked = secretUnlocked; _showAll = showAll; _viewTier = viewTier;
        Raise(string.Empty);   // tout ce qui est affiché peut changer
    }

    public string Label => Visible ? Name : "? ? ?";
    public string Title => !Visible ? Number : IsSecret ? Name : "Pin's " + Name;
    public string Hint => Visible ? Title + " · " + CardName : "Pas encore obtenu.";
    public Bitmap? Preview => Visible ? Thumb(Tier).Image : null;

    public PinThumb Thumb(PinTier tier)
    {
        if (!_thumbs.TryGetValue(tier, out var t))
        {
            _thumbs[tier] = t = new PinThumb(this, tier);
            t.PropertyChanged += (_, _) => { if (tier == Tier) Raise(nameof(Preview)); };
        }
        return t;
    }

    public bool IsNew => _news == 1;
    public bool IsUpgraded => _news == 2;

    // Les deux ronds sous la tuile : « il en faut deux pour passer au palier suivant ».
    public bool HasPips => !IsSecret && _points > 0 && !_showAll;
    public double Share => PinCollection.SecondShare(_points);
    public bool IsMax => Level == PinLevel.Crystal;
    public bool NotMax => !IsMax;
    public string Color => Colors(Level);
    public string NextColor => Colors(Level + 1);
    public string ProgressText => IsMax ? "Maximum" : $"{(1 + Share).ToString("0.##")}/2";

    public static string Colors(PinLevel level) => level switch
    {
        PinLevel.Silver => "#D5DCE8", PinLevel.Gold => "#FFC93C", PinLevel.Crystal => "#B27BFF", _ => "#D88A52",
    };
    public static string LevelName(PinLevel level) => level switch
    {
        PinLevel.Silver => "argent", PinLevel.Gold => "or", PinLevel.Crystal => "cristal", _ => "bronze",
    };

    // ----- images -----
    /// <summary>Modèle 3D. Il pèse une dizaine de mégaoctets : on le refabrique à chaque fois au lieu de le garder.</summary>
    public PinModel BuildModel(PinTier tier) => PinModel.Create(_imagePath, (float)_zone.X, (float)_zone.Y, (float)_zone.R, Name).With(tier);

    /// <summary>Image de face du pin's (calcul : à appeler hors de l'interface).</summary>
    public static int[] Picture(PinModel model, int size)
    {
        var buf = new int[size * size];
        var pose = PinPose.Rest;
        pose.Rotate(System.Numerics.Vector3.UnitY, -0.10f);   // à peine de biais : le reflet de l'or reste visible
        pose.Rotate(System.Numerics.Vector3.UnitX, 0.06f);
        PinRenderer.Render(model, pose, 1f, size, size, buf);
        return buf;
    }

    public static WriteableBitmap ToBitmap(int[] buf, int size)
    {
        var bmp = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = bmp.Lock()) System.Runtime.InteropServices.Marshal.Copy(buf, 0, fb.Address, buf.Length);
        return bmp;
    }
}

/// <summary>Un des cinq pin's d'une pluie d'étoiles. Les images arrivent pendant que le joueur trace son trait.</summary>
public sealed class RainPin(PinItem pin, PinTier tier, bool fakeOut, int before, int after)
{
    public PinItem Pin { get; } = pin;
    /// <summary>La rareté tombée.</summary>
    public PinTier Tier { get; } = tier;
    public bool FakeOut { get; } = fakeOut;
    public int Before { get; } = before;
    public int After { get; } = after;
    public bool IsNew => Before == 0;
    /// <summary>Deux pin's se réunissent en un pin's d'un palier plus haut que ce qui est tombé.</summary>
    public bool Fuses => Before > 0 && PinCollection.Level(After) > PinCollection.Level(Before) && PinItem.TierOf(PinCollection.Level(After)) > Tier;
    public PinTier FinalTier => Fuses ? PinItem.TierOf(PinCollection.Level(After)) : Tier;

    public Bitmap? Image { get; private set; }
    /// <summary>Le même pin's en argent, montré avant que le fake-out ne se dévoile.</summary>
    public Bitmap? FakeImage { get; private set; }
    public Bitmap? FusedImage { get; private set; }
    public bool Ready => Image is not null && (!FakeOut || FakeImage is not null) && (!Fuses || FusedImage is not null);

    /// <summary>Calcule les images (long : à appeler hors de l'interface).</summary>
    public void Prepare(int size)
    {
        try
        {
            var model = Pin.BuildModel(Tier);
            var image = PinItem.Picture(model, size);
            var fake = FakeOut ? PinItem.Picture(model.With(PinTier.Argent), size) : null;
            var fused = Fuses ? PinItem.Picture(model.With(FinalTier), size) : null;
            Dispatcher.UIThread.Post(() =>
            {
                if (fake is not null) FakeImage = PinItem.ToBitmap(fake, size);
                if (fused is not null) FusedImage = PinItem.ToBitmap(fused, size);
                Image = PinItem.ToBitmap(image, size);
            });
        }
        catch (Exception) { /* illustration absente : l'étoile reste fermée */ }
    }
}

/// <summary>Une pluie d'étoiles (cinq pin's, la rare en dernier) ou dix à la suite, et les pin's secrets qu'elle débloque.</summary>
public sealed record RainSession(IReadOnlyList<RainPin> Pins, IReadOnlyList<string> Secrets);

/// <summary>Les pin's d'une carte, présentés ensemble.</summary>
public sealed class PinGroup(string cardName, IReadOnlyList<PinItem> pins) : ViewModelBase
{
    public string CardName { get; } = cardName;
    public IReadOnlyList<PinItem> Pins { get; } = pins;
    /// <summary>Les tuiles montrées : le pin's secret n'existe pas tant qu'il n'est pas débloqué.</summary>
    public IReadOnlyList<PinItem> Shown => Pins.Where(p => !p.IsSecret || p.Visible).ToList();
    public const int TileWidth = 104, TileGap = 6, Padding = 8, Spacing = 10;
    /// <summary>Largeur du cadre de la carte : autant que de tuiles montrées.</summary>
    public double Width => Shown.Count * (TileWidth + TileGap) - TileGap + 2 * Padding;
    public string Progress => $"{Pins.Count(p => !p.IsSecret && p.Owned)}/{Pins.Count(p => !p.IsSecret)}";
    public bool Complete => Pins.Where(p => !p.IsSecret).All(p => p.Owned);
    public void Refresh() { Raise(nameof(Progress)); Raise(nameof(Complete)); Raise(nameof(Shown)); Raise(nameof(Width)); }
}

/// <summary>Une ligne de la liste (une ou plusieurs cartes côte à côte selon la largeur de la fenêtre).</summary>
public sealed record PinRow(IReadOnlyList<PinGroup> Groups);

/// <summary>Une pastille « nombre de pin's de cette rareté ».</summary>
public sealed record PinCount(string Name, string Color, int Count);

/// <summary>Une des trois places de la vitrine.</summary>
public sealed class ShowcaseSlot(int index) : ViewModelBase
{
    public int Index { get; } = index;
    private PinItem? _pin;
    private PinThumb? _thumb;
    public PinItem? Pin => _pin;
    public bool Empty => _thumb is null;
    public Bitmap? Image => _thumb?.Image;
    /// <summary>Vitrine d'un autre joueur : un emplacement vide n'invite pas à choisir.</summary>
    public bool ReadOnly { get; init; }
    // Vitrine d'un autre joueur : son pin's garde son nom même si on ne l'a pas soi-même (sauf un secret, gardé caché).
    public string? Hint => _pin is not null ? (ReadOnly && !_pin.IsSecret ? "Pin's " + _pin.Name : _pin.Title) : ReadOnly ? null : "Choisir un pin's à montrer";

    public void Show(PinItem? pin, PinTier tier)
    {
        if (_thumb is not null) _thumb.PropertyChanged -= Arrived;
        _pin = pin;
        _thumb = pin?.Thumb(tier);
        if (_thumb is not null) _thumb.PropertyChanged += Arrived;
        Raise(string.Empty);
    }
    private void Arrived(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Raise(nameof(Image));
}

/// <summary>Onglet « Pin's » : la collection du joueur et la pluie d'étoiles ; sert aussi au profil (compteurs et vitrine).</summary>
public sealed class PinsViewModel : ViewModelBase
{
    private readonly List<PinGroup> _all = new();
    private readonly Dictionary<(string, int), PinItem> _byRef = new();
    private readonly Dictionary<(string, int), (int Points, int News)> _owned = new();
    private readonly AccountClient? _client;
    private readonly Func<string?> _token;

    public PinsViewModel(KnowledgeBase kb, IReadOnlyList<CardItem> items, AccountClient? client = null, Func<string?>? token = null)
    {
        _client = client;
        _token = token ?? (() => null);
        // Les zones et les noms des pin's viennent de SpamDrafter Studio (page « Pin's des cartes »).
        var catalog = PinCatalog.Load(kb.SharedFile(PinCatalog.FileName) ?? "");
        foreach (var item in items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (catalog.Count(item.Card.Id) == 0 || PinArt.Path(kb, item.Card) is not { } path) continue;
            var pins = catalog.Get(item.Card.Id).Select((z, slot) => z is null ? null : new PinItem(item.Card.Id, item.Name, path, z, slot))
                .OfType<PinItem>().ToList();
            _all.Add(new PinGroup(item.Name, pins));
            foreach (var p in pins) _byRef[(p.CardId, p.Slot)] = p;
        }

        ShowCollectionCommand = new RelayCommand(_ => IsRainPage = false);
        ShowRainCommand = new RelayCommand(_ => IsRainPage = true);
        TierCommand = new RelayCommand(p => { if (p is string s && Enum.TryParse<PinTier>(s, out var t)) Tier = t; });
        FilterCommand = new RelayCommand(p => { if (p is string s) OwnedFilter = s; });
        OpenCommand = new RelayCommand(p => { if (p is PinItem pin) Open(pin); });
        CloseCommand = new RelayCommand(_ => Close());
        ResetCommand = new RelayCommand(_ => ResetRequested?.Invoke());
        SeenAllCommand = new RelayCommand(_ => _ = MarkSeenAsync(null));
        DrawCommand = new RelayCommand(_ => _ = DrawAsync(false));
        DrawManyCommand = new RelayCommand(_ => _ = DrawAsync(true));
        DemoCommand = new RelayCommand(p => Demo(p as string));
        CloseRainCommand = new RelayCommand(_ => Rain = null);
        TestDustCommand = new RelayCommand(_ => _ = TestDustAsync());
        PickCommand = new RelayCommand(p => { if (p is ShowcaseSlot s) OpenPicker(s); });
        ChooseCommand = new RelayCommand(p => _ = ChooseAsync(p as PinItem));
        RemoveCommand = new RelayCommand(_ => _ = ChooseAsync(null));
        ClosePickerCommand = new RelayCommand(_ => Picking = null);
        Refresh();
    }

    // ---------- les deux pages ----------
    private bool _isRainPage;
    public bool IsRainPage
    {
        get => _isRainPage;
        set { if (Set(ref _isRainPage, value)) { Raise(nameof(IsCollectionPage)); if (!value) Rain = null; } }
    }
    public bool IsCollectionPage => !IsRainPage;
    public RelayCommand ShowCollectionCommand { get; }
    public RelayCommand ShowRainCommand { get; }

    // ---------- le compte ----------
    private bool _connected, _tester;
    private long _dust;
    private string _status = "";
    public bool Connected { get => _connected; private set { if (Set(ref _connected, value)) { Raise(nameof(Disconnected)); Raise(nameof(CanDraw)); Raise(nameof(CanDrawMany)); } } }
    public bool Disconnected => !Connected;
    public bool IsTester { get => _tester; private set { if (Set(ref _tester, value) && !value) ShowAll = false; } }
    public long Dust { get => _dust; private set { if (Set(ref _dust, value)) { Raise(nameof(DustText)); Raise(nameof(CanDraw)); Raise(nameof(CanDrawMany)); Raise(nameof(MissingText)); Raise(nameof(HasMissing)); } } }
    public string DustText => Dust.ToString("N0");
    /// <summary>Solde affiché pendant l'animation de récolte.</summary>
    public void ShowDust(long dust) => Dust = dust;
    public string Status { get => _status; private set { if (Set(ref _status, value)) Raise(nameof(HasStatus)); } }
    public bool HasStatus => Status.Length > 0;

    /// <summary>Relit la collection sur le serveur (à l'ouverture de l'onglet, à la connexion, à la déconnexion).</summary>
    public async Task ReloadAsync()
    {
        if (_client is null || _token() is not { } token)
        {
            _owned.Clear(); Connected = false; IsTester = false; Dust = 0; Status = ""; ApplyShowcase([]); Refresh();
            return;
        }
        var r = await _client.MyPinsAsync(token);
        if (!r.Ok || r.Value is null)
        {
            Connected = false;
            Status = r.Status == AccountCallStatus.Unreachable ? "Serveur injoignable : ta collection s'affichera quand la connexion reviendra."
                : "Les pin's ne sont pas encore disponibles sur le serveur.";
            return;
        }
        Connected = true; Status = ""; IsTester = r.Value.Tester; Dust = r.Value.Dust;
        _owned.Clear();
        foreach (var p in r.Value.Pins) _owned[(p.Card, p.Slot)] = (p.Points, p.News);
        Refresh();
        ApplyShowcase(r.Value.Showcase);
    }

    // ---------- la collection ----------
    private bool _showAll;
    /// <summary>Essai, comptes testeurs seulement : montre tous les pin's, comme si on les avait.</summary>
    public bool ShowAll { get => _showAll; set { if (Set(ref _showAll, value)) Refresh(); } }

    private PinTier _tier = PinTier.Bronze;
    /// <summary>Rareté regardée en mode « voir tous ».</summary>
    public PinTier Tier
    {
        get => _tier;
        set
        {
            if (!Set(ref _tier, value)) return;
            if (ViewerModel is { } m && CanChooseTier) ViewerModel = m.With(value);
            foreach (var n in new[] { nameof(IsBronze), nameof(IsArgent), nameof(IsOr), nameof(IsCristal) }) Raise(n);
            Refresh();
        }
    }
    public bool IsBronze => Tier == PinTier.Bronze;
    public bool IsArgent => Tier == PinTier.Argent;
    public bool IsOr => Tier == PinTier.Or;
    public bool IsCristal => Tier == PinTier.Cristal;
    public RelayCommand TierCommand { get; }

    private string _ownedFilter = "tous";
    public string OwnedFilter
    {
        get => _ownedFilter;
        set { if (!Set(ref _ownedFilter, value)) return; Raise(nameof(FilterAll)); Raise(nameof(FilterOwned)); Raise(nameof(FilterMissing)); Filter(); }
    }
    public bool FilterAll => OwnedFilter == "tous";
    public bool FilterOwned => OwnedFilter == "obtenus";
    public bool FilterMissing => OwnedFilter == "manquants";
    public RelayCommand FilterCommand { get; }

    private IReadOnlyList<PinRow> _rows = Array.Empty<PinRow>();
    public IReadOnlyList<PinRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    private bool _hasRows;
    public bool HasRows { get => _hasRows; private set { if (Set(ref _hasRows, value)) Raise(nameof(NoRows)); } }
    public bool NoRows => !HasRows;

    private string _search = "";
    /// <summary>Cherche dans les noms des cartes et des pin's déjà visibles, sans tenir compte des accents.</summary>
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Filter(); } }

    private double _width = 1200;
    /// <summary>Largeur disponible : les cartes se rangent côte à côte tant qu'elles tiennent.</summary>
    public double AvailableWidth { get => _width; set { if (value > 0 && Math.Abs(value - _width) >= 1) { _width = value; Filter(); } } }

    /// <summary>La taille par défaut des pin's dans la collection.</summary>
    public const double DefaultTileScale = 1.3;
    private double _tileScale = SpamDrafter.App.Views.TileScales.Get("pins", DefaultTileScale);
    /// <summary>Taille des pin's dans la collection, réglée au curseur et retenue : plus petits, on en voit plus.</summary>
    public double TileScale
    {
        get => _tileScale;
        set { if (Set(ref _tileScale, value)) { SpamDrafter.App.Views.TileScales.Set("pins", value, DefaultTileScale); Raise(nameof(TileTransform)); Filter(); } }
    }
    public RelayCommand ResetTileScaleCommand => _resetTileScale ??= new RelayCommand(_ => TileScale = DefaultTileScale);
    private RelayCommand? _resetTileScale;
    public Avalonia.Media.ITransform TileTransform => new Avalonia.Media.ScaleTransform(TileScale, TileScale);

    private List<PinRow> Pack(IReadOnlyList<PinGroup> groups)
    {
        var rows = new List<PinRow>();
        var row = new List<PinGroup>();
        double used = 0;
        foreach (var g in groups)
        {
            var w = g.Width * TileScale + PinGroup.Spacing;
            if (row.Count > 0 && used + w - PinGroup.Spacing > AvailableWidth) { rows.Add(new PinRow(row)); row = new(); used = 0; }
            row.Add(g); used += w;
        }
        if (row.Count > 0) rows.Add(new PinRow(row));
        return rows;
    }

    private static bool Contains(string text, string part) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(
        text, part, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    private void Filter()
    {
        var q = Search.Trim();
        var groups = _all.Where(g => q.Length == 0 || Contains(g.CardName, q) || g.Pins.Any(p => p.Visible && Contains(p.Name, q)));
        if (FilterOwned) groups = groups.Where(g => g.Pins.Any(p => p.Owned));
        if (FilterMissing) groups = groups.Where(g => !g.Complete);
        var list = groups.ToList();
        Rows = Pack(list);
        HasRows = list.Count > 0;
    }

    private bool SecretUnlocked(PinGroup g) => g.Pins.Count(p => !p.IsSecret) == 3
        && g.Pins.Where(p => !p.IsSecret).All(p => _owned.GetValueOrDefault((p.CardId, p.Slot)).Points >= PinCollection.CrystalPoints);

    /// <summary>Reporte la collection sur les tuiles, puis recompte.</summary>
    private void Refresh()
    {
        foreach (var g in _all)
        {
            var secret = SecretUnlocked(g);
            foreach (var p in g.Pins)
            {
                var (points, news) = _owned.GetValueOrDefault((p.CardId, p.Slot));
                p.SetState(points, news, secret, ShowAll, Tier);
            }
            g.Refresh();
        }
        var pins = _all.SelectMany(g => g.Pins).ToList();
        var normal = pins.Where(p => !p.IsSecret).ToList();
        Discovered = normal.Count(p => p.Owned);
        Total = normal.Count;
        Counts = new[] { PinLevel.Bronze, PinLevel.Silver, PinLevel.Gold, PinLevel.Crystal }
            .Select(l => new PinCount(Capital(PinItem.LevelName(l)), PinItem.Colors(l), normal.Count(p => p.Owned && p.Level == l)))
            .Concat(SecretCount(pins.Count(p => p.IsSecret && p.Owned))).ToList();
        NewCount = normal.Count(p => p.IsNew || p.IsUpgraded);
        Obtained = new("Pin's obtenus", normal.Sum(p => Math.Min(PinCollection.CrystalPoints, _owned.GetValueOrDefault((p.CardId, p.Slot)).Points)),
            normal.Count * PinCollection.CrystalPoints, "#5BE37D");
        Filter();
    }
    private static string Capital(string s) => char.ToUpper(s[0]) + s[1..];

    private int _discovered, _total, _newCount;
    private IReadOnlyList<PinCount> _counts = [];
    public int Discovered { get => _discovered; private set { if (Set(ref _discovered, value)) Raise(nameof(DiscoveredText)); } }
    public int Total { get => _total; private set { if (Set(ref _total, value)) Raise(nameof(DiscoveredText)); } }
    public string DiscoveredText => $"{Discovered} / {Total} pin's découverts";
    public IReadOnlyList<PinCount> Counts { get => _counts; private set => Set(ref _counts, value); }
    /// <summary>Pin's obtenus, comptés en exemplaires bronze (un cristal en vaut huit) ; les secrets ne comptent pas.</summary>
    public Donut? Obtained { get => _obtained; private set => Set(ref _obtained, value); }
    private Donut? _obtained;
    public int NewCount { get => _newCount; private set { if (Set(ref _newCount, value)) Raise(nameof(HasNew)); } }
    public bool HasNew => NewCount > 0;
    public RelayCommand SeenAllCommand { get; }

    private async Task MarkSeenAsync(PinItem? pin)
    {
        foreach (var k in _owned.Keys.ToList())
            if (pin is null || k == (pin.CardId, pin.Slot)) _owned[k] = (_owned[k].Points, 0);
        Refresh();
        if (_client is not null && _token() is { } token) await _client.MarkPinsSeenAsync(token, pin?.Ref);
    }

    // ---------- la pluie d'étoiles ----------
    private RainSession? _rain;
    public RainSession? Rain { get => _rain; private set { if (Set(ref _rain, value)) { Raise(nameof(IsRaining)); Raise(nameof(NotRaining)); } } }
    public bool IsRaining => _rain is not null;
    public bool NotRaining => _rain is null;
    private bool _drawing;
    public bool CanDraw => Connected && Dust >= PinCollection.DrawCost && !_drawing;
    public bool HasMissing => Connected && Dust < PinCollection.DrawCost;
    public string MissingText => HasMissing ? $"Il te manque {PinCollection.DrawCost - Dust} ✦ pour une pluie : récolte tes succès pour en gagner." : "";
    public RelayCommand DrawCommand { get; }
    public RelayCommand DrawManyCommand { get; }
    public bool CanDrawMany => Connected && Dust >= PinCollection.DrawCost * PinCollection.BigDraw && !_drawing;
    public RelayCommand DemoCommand { get; }
    public RelayCommand CloseRainCommand { get; }
    public RelayCommand TestDustCommand { get; }

    private async Task DrawAsync(bool many)
    {
        if (_client is null || _token() is not { } token || _drawing) return;
        _drawing = true; Raise(nameof(CanDraw)); Raise(nameof(CanDrawMany));
        try
        {
            var r = many ? await _client.DrawManyPinsAsync(token) : await _client.DrawPinsAsync(token);
            if (!r.Ok || r.Value is null)
            {
                await ReloadAsync();
                Status = r.Status == AccountCallStatus.Conflict ? "Pluie impossible : pas assez de poussière d'étoile, ou collection terminée."
                    : many ? "L'ouverture x10 n'a pas répondu : elle n'est peut-être pas encore disponible sur le serveur. Rien n'a été dépensé."
                    : "La pluie n'a pas pu tomber. Réessaie dans un instant.";
                return;
            }
            var pins = new List<RainPin>();
            var before = _all.Where(SecretUnlocked).ToHashSet();
            foreach (var d in r.Value.Pins)
            {
                _owned.TryGetValue((d.Card, d.Slot), out var had);
                var news = d.Before == 0 ? 1 : had.News != 0 ? had.News : PinCollection.Level(d.After) > PinCollection.Level(d.Before) ? 2 : 0;
                _owned[(d.Card, d.Slot)] = (d.After, news);
                if (_byRef.TryGetValue((d.Card, d.Slot), out var item))
                    pins.Add(new RainPin(item, d.Rarity switch { "or" => PinTier.Or, "argent" => PinTier.Argent, _ => PinTier.Bronze }, d.FakeOut, d.Before, d.After));
            }
            Status = "";
            Start(pins, _all.Where(SecretUnlocked).Except(before).Select(g => g.CardName).ToList());
            Dust = r.Value.Dust;
            Refresh();
        }
        finally { _drawing = false; Raise(nameof(CanDraw)); Raise(nameof(CanDrawMany)); }
    }

    private void Start(IReadOnlyList<RainPin> pins, IReadOnlyList<string> secrets)
    {
        Rain = new RainSession(pins, secrets);
        // Quelques images à la fois : cinquante d'un coup figeraient l'application. Petites pour le x10, elles sont affichées petites.
        var size = pins.Count > PinRain.Size ? 220 : 380;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        _ = Task.Run(() => Parallel.ForEach(pins, options, p => p.Prepare(size)));
    }

    /// <summary>Démonstration temporaire et gratuite : rien n'est gardé. « or », « fakeout », « fusion » ou rien.</summary>
    public void Demo(string? kind)
    {
        var pool = _all.SelectMany(g => g.Pins).Where(p => !p.IsSecret).ToList();   // le pin's secret ne tombe jamais : il se mérite
        if (pool.Count < PinRain.Size) return;
        var pulls = Enumerable.Range(0, kind == "x10" ? PinCollection.BigDraw : 1)
            .SelectMany(_ => PinRain.Open(new int[pool.Count], Random.Shared.NextDouble));
        var pins = pulls.Select((pull, i) =>
        {
            var (rarity, fake) = (pull.Rarity, pull.FakeOut);
            if (i == PinRain.Size - 1 && kind == "or") (rarity, fake) = (PinRarity.Gold, false);
            if (i == PinRain.Size - 1 && kind == "fakeout") (rarity, fake) = (PinRarity.Gold, true);
            var tier = rarity switch { PinRarity.Gold => PinTier.Or, PinRarity.Silver => PinTier.Argent, _ => PinTier.Bronze };
            var had = kind == "fusion" && i is 1 or 4 ? PinCollection.Points(rarity) : 0;
            return new RainPin(pool[pull.Index], tier, fake, had, PinCollection.Add(had, rarity));
        }).ToList();
        Start(pins, []);
    }

    private async Task TestDustAsync()
    {
        if (_client is null || _token() is not { } token) return;
        if ((await _client.TestDustAsync(token)).Ok) await ReloadAsync();
    }

    // ---------- la vue 3D ----------
    private PinItem? _selected;
    public PinItem? Selected { get => _selected; private set { if (Set(ref _selected, value)) { Raise(nameof(IsViewerOpen)); Raise(nameof(CanChooseTier)); } } }
    public bool IsViewerOpen => _selected is not null;
    /// <summary>Le choix de rareté n'existe qu'en mode « voir tous », et pas pour le pin's secret.</summary>
    public bool CanChooseTier => ShowAll && _selected is { IsSecret: false } && !IsRainPage;
    private PinModel? _viewerModel;
    public PinModel? ViewerModel { get => _viewerModel; private set => Set(ref _viewerModel, value); }
    public RelayCommand OpenCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand ResetCommand { get; }
    /// <summary>La visionneuse doit ramener le pin's face à l'écran.</summary>
    public event Action? ResetRequested;

    public void Open(PinItem pin)
    {
        if (!pin.Visible) return;
        ViewerModel = pin.BuildModel(pin.Tier);
        Selected = pin;
        if (pin.IsNew || pin.IsUpgraded) _ = MarkSeenAsync(pin);
    }
    /// <summary>Ouvre en 3D un pin's tombé de la pluie, dans la rareté obtenue.</summary>
    public void Open(RainPin pin) { ViewerModel = pin.Pin.BuildModel(pin.FinalTier); Selected = pin.Pin; }
    public void Close() { Selected = null; ViewerModel = null; }

    // ---------- profil : la vitrine ----------
    public IReadOnlyList<ShowcaseSlot> Showcase { get; } = [new(0), new(1), new(2)];
    private void ApplyShowcase(IReadOnlyList<PinRef?> pins)
    {
        foreach (var slot in Showcase)
        {
            var item = slot.Index < pins.Count && pins[slot.Index] is { } p ? _byRef.GetValueOrDefault((p.Card, p.Slot)) : null;
            if (item is { Owned: false }) item = null;
            slot.Show(item, item is null ? PinTier.Bronze : item.IsSecret ? PinTier.Secret : PinItem.TierOf(item.Level));
        }
    }

    private ShowcaseSlot? _picking;
    public ShowcaseSlot? Picking { get => _picking; private set { if (Set(ref _picking, value)) Raise(nameof(IsPicking)); } }
    public bool IsPicking => _picking is not null;
    private IReadOnlyList<PinItem> _choices = [];
    public IReadOnlyList<PinItem> Choices { get => _choices; private set { if (Set(ref _choices, value)) Raise(nameof(NoChoice)); } }
    public bool NoChoice => _choices.Count == 0;
    public RelayCommand PickCommand { get; }
    public RelayCommand ChooseCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand ClosePickerCommand { get; }

    private void OpenPicker(ShowcaseSlot slot)
    {
        // Les plus rares d'abord.
        Choices = _byRef.Values.Where(p => p.Owned).OrderByDescending(p => p.IsSecret).ThenByDescending(p => p.Points).ThenBy(p => p.Name).ToList();
        // La file de dessin sert d'abord le dernier demandé : on demande donc les vignettes de la dernière à la première,
        // pour que la grille se remplisse du haut vers le bas.
        for (var i = Choices.Count - 1; i >= 0; i--) _ = Choices[i].Preview;
        Picking = slot;
    }

    private async Task ChooseAsync(PinItem? pin)
    {
        if (Picking is not { } slot || _client is null || _token() is not { } token) return;
        var list = Showcase.Select(s => s.Index == slot.Index ? pin?.Ref : s.Pin?.Ref == pin?.Ref ? null : s.Pin?.Ref).ToList();
        Picking = null;
        if ((await _client.SetShowcaseAsync(token, list)).Ok) ApplyShowcase(list);
    }

    // ---------- profil des autres ----------
    /// <summary>Le compteur des secrets n'apparaît qu'une fois le premier débloqué : avant, rien ne dit qu'ils existent.</summary>
    private static IEnumerable<PinCount> SecretCount(int n) => n > 0 ? [new PinCount("Secret", "#F4E3A1", n)] : [];

    public static IReadOnlyList<PinCount> CountsOf(PinSummary s) =>
    [
        new("Bronze", PinItem.Colors(PinLevel.Bronze), s.Bronze), new("Argent", PinItem.Colors(PinLevel.Silver), s.Silver),
        new("Or", PinItem.Colors(PinLevel.Gold), s.Gold), new("Cristal", PinItem.Colors(PinLevel.Crystal), s.Crystal), .. SecretCount(s.Secret),
    ];

    public IReadOnlyList<ShowcaseSlot> ShowcaseOf(PinSummary s) => (s.Showcase ?? []).Select((p, i) =>
    {
        var slot = new ShowcaseSlot(i) { ReadOnly = true };   // vitrine d'un autre joueur
        if (p is not null && _byRef.TryGetValue((p.Card, p.Slot), out var item))
            slot.Show(item, item.IsSecret ? PinTier.Secret : PinItem.TierOf(PinCollection.Level(p.Points)));
        return slot;
    }).Where(x => !x.Empty).ToList();
}

/// <summary>L'image dans laquelle on découpe les pin's d'une carte : la version en double résolution quand elle existe.</summary>
public static class PinArt
{
    public static string? Path(KnowledgeBase kb, Card card) =>
        kb.ImagePath($"images/detail/{card.SanitizedName}.webp") is { } detail && File.Exists(detail) ? detail : kb.ImagePath(card.Image);
}
