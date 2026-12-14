using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SpamDrafter.App.ViewModels;
using SpamDrafter.Core.Settings;

namespace SpamDrafter.App.Views;

/// <summary>
/// Mode présentation d'un deck : les cartes mises en scène (fond, décor, disposition, affichage des cartes, textes, format), puis
/// enregistrées en image PNG à partager. Rien du jeu n'est ajouté à l'image : ce sont les illustrations que l'application affiche déjà.
/// Chaque carte est d'abord dessinée à plat (atelier « Bake ») puis transformée en image avant d'être inclinée : incliner directement
/// une carte rognée faisait des cartes noires et des illustrations déplacées dans l'image enregistrée.
/// </summary>
public partial class PresentationWindow : Window
{
    private sealed record Choice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly Choice[] Backgrounds =
    {
        new("elements", "Couleurs du deck"), new("night", "Nuit violette"), new("aurora", "Aurore boréale"), new("sunset", "Coucher de soleil"),
        new("ocean", "Abysses"), new("forest", "Forêt"), new("gold", "Salle des trophées"), new("black", "Noir pur"),
        new("art", "Illustration d'une carte"), new("image", "Mon image"),
    };
    private static readonly Choice[] Decors =
        { new("none", "Aucun"), new("stars", "Étoiles"), new("rays", "Rayons de lumière"), new("confetti", "Confettis"), new("bubbles", "Bulles") };
    private static readonly Choice[] Layouts =
        { new("fan", "Éventail"), new("line", "Côte à côte"), new("star", "Vedette au centre"), new("grid", "Carré 2 × 2"), new("stairs", "Escalier"), new("scattered", "Posées sur la table") };
    private static readonly Choice[] Styles =
        { new("full", "Complet"), new("abilities", "Avec les capacités"), new("simple", "Épuré (nom seul)"), new("art", "Illustration seule") };
    private static readonly Choice[] Formats =
        { new("landscape", "Paysage 16:9 (écran)"), new("square", "Carré (réseaux)"), new("portrait", "Portrait (téléphone)") };

    private const double CardW = 600, CardH = 860;
    private readonly PresentationSettings _look = new();
    private readonly Action? _save;
    private readonly List<DeckChip> _chips = new();
    private readonly List<Image> _cards = new();
    private Bitmap? _picture;
    private int _featured = -1;
    private int _artIndex;
    private bool _loading = true;
    private int _bakeRun;

    public PresentationWindow() => InitializeComponent();

    public PresentationWindow(string title, IReadOnlyList<DeckChip> chips, PresentationSettings look, Action save) : this()
    {
        _look = look;
        _save = save;
        _chips.AddRange(chips.Where(c => c.HasCard));
        TitleBox.Text = title;
        Fill(BackgroundBox, Backgrounds, look.Background);
        Fill(DecorBox, Decors, look.Decor);
        Fill(LayoutBox, Layouts, look.Layout);
        Fill(StyleBox, Styles, look.CardStyle);
        Fill(FormatBox, Formats, look.Format);
        BlurBox.IsChecked = look.Blur; TalentsBox.IsChecked = look.Talents; StatsBox.IsChecked = look.Stats; GlowBox.IsChecked = look.Glow;
        ScaleSlider.Value = look.Scale;
        LoadPicture(look.ImagePath);

        foreach (var box in new[] { BackgroundBox, DecorBox, LayoutBox, FormatBox })
            box.SelectionChanged += (_, _) => Changed(false);
        StyleBox.SelectionChanged += (_, _) => Changed(true);
        TalentsBox.IsCheckedChanged += (_, _) => Changed(true);
        foreach (var box in new[] { BlurBox, StatsBox, GlowBox })
            box.IsCheckedChanged += (_, _) => Changed(false);
        ScaleSlider.ValueChanged += (_, _) => Changed(false);
        TitleBox.TextChanged += (_, _) => Texts();
        MottoBox.TextChanged += (_, _) => Texts();

        Opened += (_, _) => { _loading = false; Refresh(); Bake_(); };
        Closed += (_, _) => _save?.Invoke();
    }

    private static void Fill(ComboBox box, Choice[] choices, string selected)
    {
        box.ItemsSource = choices;
        box.SelectedItem = choices.FirstOrDefault(c => c.Id == selected) ?? choices[0];
    }
    private static string Id(ComboBox box) => (box.SelectedItem as Choice)?.Id ?? "";

    private void Changed(bool redrawCards)
    {
        if (_loading) return;
        _look.Background = Id(BackgroundBox); _look.Decor = Id(DecorBox); _look.Layout = Id(LayoutBox);
        _look.CardStyle = Id(StyleBox); _look.Format = Id(FormatBox); _look.Scale = ScaleSlider.Value;
        _look.Blur = BlurBox.IsChecked == true; _look.Talents = TalentsBox.IsChecked == true;
        _look.Stats = StatsBox.IsChecked == true; _look.Glow = GlowBox.IsChecked == true;
        Refresh();
        if (redrawCards) Bake_(); else Place();
    }

    /// <summary>Tout ce qui n'est pas les cartes : taille de la scène, fond, textes et résumé.</summary>
    private void Refresh()
    {
        (Stage.Width, Stage.Height) = _look.Format switch { "square" => (1000.0, 1000.0), "portrait" => (720.0, 1280.0), _ => (1280.0, 720.0) };
        ImageButton.IsVisible = _look.Background == "image";
        BlurBox.IsVisible = _look.Background is "image" or "art";
        DrawBackdrop();
        Texts();
        Stats();
    }

    private void Texts()
    {
        TitleText.Text = TitleBox.Text;
        TitleText.FontSize = Stage.Width < 900 ? 38 : 46;
        TitleText.MaxWidth = MottoText.MaxWidth = Stage.Width - 60;
        MottoText.Text = MottoBox.Text;
        MottoText.IsVisible = !string.IsNullOrWhiteSpace(MottoBox.Text);
    }

    private void Stats()
    {
        StatsBar.IsVisible = _look.Stats && _chips.Count > 0;
        StatsRow.Children.Clear();
        var elements = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var chip in _chips)
            elements.Children.Add(new Image { Source = chip.Card!.ElementBadge, Width = 28, Height = 28 });
        StatsRow.Children.Add(elements);
        TextBlock Line(string text, string color) => new() { Text = text, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse(color)), VerticalAlignment = VerticalAlignment.Center };
        // PV en vert (la couleur du cœur sur les cartes), Spamtons en or, avec leur icône.
        StatsRow.Children.Add(Line($"♥ {_chips.Sum(c => c.Card!.Card.Hp)} PV", "#5FD86B"));
        var spamtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (_chips.Count > 0) spamtons.Children.Add(new Image { Source = _chips[0].Card!.SpamtonBadge, Width = 24, Height = 24 });
        spamtons.Children.Add(Line($"{_chips.Sum(c => c.Card!.Card.GoldIncome)} Spamtons", "#FFD24A"));
        StatsRow.Children.Add(spamtons);
    }

    private void DrawBackdrop()
    {
        Backdrop.Children.Clear();
        var kind = _look.Background;
        var picture = kind == "image" ? _picture : kind == "art" && _chips.Count > 0 ? _chips[_artIndex % _chips.Count].Card!.LoadFullImage() as Bitmap : null;
        var colors = kind switch
        {
            "night" => new[] { "#1A0B2E", "#3B1D6E", "#12081F" },
            "aurora" => new[] { "#04141F", "#0F6E63", "#3A2A7A" },
            "sunset" => new[] { "#2B1055", "#C0456B", "#F2A65A" },
            "ocean" => new[] { "#0B4A6F", "#07213F", "#02060F" },
            "forest" => new[] { "#1F4D2B", "#0F2A1B", "#07140D" },
            "gold" => new[] { "#4A3208", "#1C1206", "#5C4310" },
            "black" => new[] { "#000000", "#000000" },
            "elements" => ElementColors(),
            _ => new[] { "#140A24", "#140A24" },
        };
        var gradient = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative) };
        for (var i = 0; i < colors.Length; i++)
            gradient.GradientStops.Add(new GradientStop(Color.Parse(colors[i]), i / (double)(colors.Length - 1)));
        Backdrop.Children.Add(new Border { Background = gradient });
        if (picture is not null)
        {
            // Flou : l'image est réduite à 40 points de large puis étirée (un effet de flou ne passe pas toujours dans l'image enregistrée).
            var source = _look.Blur
                ? picture.CreateScaledBitmap(new PixelSize(40, Math.Max(1, 40 * picture.PixelSize.Height / picture.PixelSize.Width)))
                : picture;
            var image = new Image { Source = source, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            Backdrop.Children.Add(image);
            Backdrop.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x80, 0x0A, 0x05, 0x14)) });
        }
        if (_look.Decor != "none") Backdrop.Children.Add(new PresentationDecor(_look.Decor));
    }

    /// <summary>Un dégradé assombri aux couleurs des éléments des cartes du deck.</summary>
    private string[] ElementColors()
    {
        var colors = _chips.Select(c => (ViewModels.AbilityRichText.ElementBrush(c.Card!.Card.Element) as ISolidColorBrush)?.Color ?? Color.Parse("#7A4FD0"))
            .Distinct().Select(c => $"#{(int)(c.R * 0.42):X2}{(int)(c.G * 0.42):X2}{(int)(c.B * 0.42):X2}").ToList();
        if (colors.Count == 0) colors.Add("#3B1D6E");
        if (colors.Count == 1) colors.Add("#12081F");
        return colors.ToArray();
    }

    /// <summary>Redessine les cartes à plat puis les transforme en images.</summary>
    private void Bake_()
    {
        var run = ++_bakeRun;
        Bake.Children.Clear();
        var style = _look.CardStyle;
        var boxes = _chips.Select(chip =>
        {
            // « Nom · Talent 1 : Boule de feu » → « Boule de feu »
            var talent = _look.Talents && chip.HasTalent && style != "art";
            var face = new CardFace
            {
                Width = 300, Height = 430, Item = chip.Card, ImageOverride = chip.Card!.LoadFullImage(), HoverZoom = false, Holo = false,
                ShowName = style != "art", ShowRarity = style != "art", ShowElement = style is "full" or "abilities",
                ShowIncome = style is "full" or "abilities", ShowAbilities = style == "abilities",
                // Avec les capacités, le bas de la carte est pris : le talent reste une petite étiquette en haut à droite.
                TalentAtBottom = style != "abilities",
                TalentTag = talent ? chip.TalentTag : null,
                TalentName = talent && style != "abilities" ? chip.TalentName.Split(" : ", 2).Last() : null,
            };
            // La carte est dessinée en 300 × 430 puis agrandie ×2 (traits et textes compris) dans une boîte de 600 × 860.
            var box = new Viewbox { Width = CardW, Height = CardH, Stretch = Stretch.Uniform, Child = face };
            Bake.Children.Add(box);
            Canvas.SetLeft(box, -5000);
            return box;
        }).ToList();

        Dispatcher.UIThread.Post(() =>
        {
            if (run != _bakeRun) return;   // un autre réglage a changé entre-temps
            var pictures = boxes.Select(box =>
            {
                box.Measure(new Size(CardW, CardH)); box.Arrange(new Rect(0, 0, CardW, CardH));
                var bmp = new RenderTargetBitmap(new PixelSize((int)CardW, (int)CardH), new Vector(96, 96));
                bmp.Render(box);
                return bmp;
            }).ToList();
            Bake.Children.Clear();
            if (_cards.Count != pictures.Count)
            {
                Fan.Children.Clear(); _cards.Clear();
                for (var i = 0; i < pictures.Count; i++) AddCard(i);
            }
            for (var i = 0; i < pictures.Count; i++) _cards[i].Source = pictures[i];
            Place();
            // Essai automatique (variable d'environnement SPAMDRAFTER_PRESENTATION_PNG) : enregistre l'image sans fenêtre de choix.
            if (Environment.GetEnvironmentVariable("SPAMDRAFTER_PRESENTATION_PNG") is { Length: > 0 } auto)
                DispatcherTimer.RunOnce(() => { using var fs = File.Create(auto); RenderStage(fs); }, TimeSpan.FromSeconds(1.5));
        }, DispatcherPriority.Background);
    }

    private void AddCard(int index)
    {
        var image = new Image { Stretch = Stretch.Uniform, RenderTransformOrigin = RelativePoint.Center, Cursor = new Cursor(StandardCursorType.Hand) };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        if (!Motion.Reduce)
        {
            var time = TimeSpan.FromMilliseconds(350);
            image.Transitions = new Transitions
            {
                new DoubleTransition { Property = Canvas.LeftProperty, Duration = time }, new DoubleTransition { Property = Canvas.TopProperty, Duration = time },
                new DoubleTransition { Property = WidthProperty, Duration = time }, new DoubleTransition { Property = HeightProperty, Duration = time },
            };
        }
        image.PointerPressed += (_, _) =>
        {
            _featured = _featured == index ? -1 : index;
            _artIndex = index;
            if (_look.Background == "art") DrawBackdrop();
            Place();
            Sounds.Play(SoundKind.Select);
        };
        _cards.Add(image);
        Fan.Children.Add(image);
    }

    /// <summary>
    /// Dispose les cartes : chaque disposition donne des places en « largeurs de carte », puis l'ensemble est mis à la plus grande
    /// taille qui tient entre le titre et le bas de l'image.
    /// </summary>
    private void Place()
    {
        var n = _cards.Count;
        if (n == 0) return;
        const double ratio = CardH / CardW;
        var star = _featured >= 0 ? _featured : 0;
        var spots = new (double X, double Y, double Angle, double Scale, int Z)[n];
        var others = 0;
        for (var i = 0; i < n; i++)
        {
            var k = i - (n - 1) / 2.0;
            spots[i] = _look.Layout switch
            {
                "line" => (k * 1.07, 0, 0, 1, i),
                "grid" => (n == 3 && i == 2 ? 0 : (i % 2 - 0.5) * 1.07, (i / 2) * (ratio + 0.07), 0, 1, i),
                "stairs" => (k * 0.86, -k * 0.3, 0, 1, i),
                "scattered" => (k * 0.9, i % 2 == 0 ? -0.1 : 0.14, (i % 2 == 0 ? -1 : 1) * (5 + i), 1, i),
                "star" when i == star => (0, 0, 0, 1.3, n),
                "star" => Side(others++, n - 1),
                _ => (k * 0.7, k * k * 0.06, k * 8, 1, i),
            };
            if (i == _featured && _look.Layout != "star") spots[i] = (spots[i].X, spots[i].Y - 0.08, spots[i].Angle, 1.12, n);
        }

        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var s in spots)
        {
            var a = s.Angle * Math.PI / 180;
            var halfW = (Math.Abs(Math.Cos(a)) + ratio * Math.Abs(Math.Sin(a))) * s.Scale / 2;
            var halfH = (Math.Abs(Math.Sin(a)) + ratio * Math.Abs(Math.Cos(a))) * s.Scale / 2;
            left = Math.Min(left, s.X - halfW); right = Math.Max(right, s.X + halfW);
            top = Math.Min(top, s.Y - halfH); bottom = Math.Max(bottom, s.Y + halfH);
        }
        var head = MottoText.IsVisible ? 135.0 : 108.0;
        var foot = _look.Stats ? 82.0 : 34.0;
        double areaW = Stage.Width - 60, areaH = Stage.Height - head - foot;
        var unit = Math.Min(areaW / (right - left), areaH / (bottom - top)) * _look.Scale;
        var cx = Stage.Width / 2 - (left + right) / 2 * unit;
        var cy = head + areaH / 2 - (top + bottom) / 2 * unit;

        for (var i = 0; i < n; i++)
        {
            var s = spots[i];
            var image = _cards[i];
            double w = unit * s.Scale, h = w * ratio;
            image.Width = w; image.Height = h;
            Canvas.SetLeft(image, cx + s.X * unit - w / 2);
            Canvas.SetTop(image, cy + s.Y * unit - h / 2);
            image.RenderTransform = new RotateTransform(s.Angle);
            image.ZIndex = s.Z;
            var halo = (_chips[i].Card!.RarityBrush as ISolidColorBrush)?.Color ?? Colors.White;
            image.Effect = _look.Glow ? new DropShadowEffect { BlurRadius = 36, OffsetX = 0, OffsetY = 0, Color = halo, Opacity = 0.9 } : null;
        }

        static (double, double, double, double, int) Side(int j, int count)
        {
            // Les autres cartes alternent à gauche puis à droite de la vedette, de plus en plus en retrait.
            var side = j % 2 == 0 ? -1 : 1;
            var rank = j / 2;
            return (side * (1.12 + rank * 0.78), 0.1 + rank * 0.06, side * (5 + rank * 4), 0.86 - rank * 0.07, count - j);
        }
    }

    private void LoadPicture(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { using var stream = File.OpenRead(path); _picture = Bitmap.DecodeToWidth(stream, 1920); }
        catch (Exception) { _picture = null; Message.Text = "Image de fond illisible."; }   // fichier déplacé, supprimé ou non reconnu
    }

    private async void PickImage_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choisir une image de fond",
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        Message.Text = "";
        _look.ImagePath = path;
        LoadPicture(path);
        DrawBackdrop();
    }

    private void Random_Click(object? sender, RoutedEventArgs e)
    {
        var rnd = Random.Shared;
        _loading = true;
        BackgroundBox.SelectedItem = Backgrounds[rnd.Next(Backgrounds.Length - 1)];   // « Mon image » n'est pas tirée au sort
        DecorBox.SelectedItem = Decors[rnd.Next(Decors.Length)];
        LayoutBox.SelectedItem = Layouts[rnd.Next(Layouts.Length)];
        _artIndex = rnd.Next(4);
        _loading = false;
        Changed(false);
        Sounds.Play(SoundKind.Pop);
    }

    private void RenderStage(Stream stream)
    {
        var size = new PixelSize((int)(Stage.Width * 1.5), (int)(Stage.Height * 1.5));
        using var bitmap = new RenderTargetBitmap(size, new Vector(144, 144));
        bitmap.Render(Stage);
        bitmap.Save(stream);
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var name = TitleBox.Text ?? "";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer l'image du deck",
            SuggestedFileName = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : '_')).Trim() + ".png",
            DefaultExtension = "png",
            FileTypeChoices = [new FilePickerFileType("Image PNG") { Patterns = ["*.png"] }],
        });
        if (file is null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            RenderStage(stream);
            Message.Text = "Image enregistrée.";
            Sounds.Play(SoundKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message.Text = "Impossible d'enregistrer l'image : " + ex.Message;
            Sounds.Play(SoundKind.Error);
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

/// <summary>Décor fixe posé sur le fond de la présentation (le même à chaque fois : l'image enregistrée ne change pas au hasard).</summary>
public sealed class PresentationDecor : Control
{
    private readonly string _kind;
    public PresentationDecor() : this("stars") { }
    public PresentationDecor(string kind) { _kind = kind; IsHitTestVisible = false; }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        var rnd = new Random(1730);
        SolidColorBrush Ink(uint rgb, double a) => new(Color.FromArgb((byte)(a * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        if (_kind == "rays")
        {
            var origin = new Point(w / 2, h * 0.55);
            var reach = w + h;
            for (var i = 0; i < 18; i++)
            {
                double a = i * Math.PI / 9, b = a + Math.PI / 22;
                var ray = new StreamGeometry();
                using (var g = ray.Open())
                {
                    g.BeginFigure(origin, true);
                    g.LineTo(new Point(origin.X + Math.Cos(a) * reach, origin.Y + Math.Sin(a) * reach));
                    g.LineTo(new Point(origin.X + Math.Cos(b) * reach, origin.Y + Math.Sin(b) * reach));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(Ink(0xFFF2C4, 0.07), null, ray);
            }
            return;
        }
        var party = new uint[] { 0xFFD24A, 0xFF6FA5, 0x6FD3FF, 0x9CF27A, 0xC49BFF };
        for (var i = 0; i < (_kind == "bubbles" ? 60 : 130); i++)
        {
            var p = new Point(rnd.NextDouble() * w, rnd.NextDouble() * h);
            var size = rnd.NextDouble();
            switch (_kind)
            {
                case "confetti":
                    using (ctx.PushTransform(Matrix.CreateRotation(rnd.NextDouble() * 6.3) * Matrix.CreateTranslation(p.X, p.Y)))
                        ctx.DrawRectangle(Ink(party[i % party.Length], 0.8), null, new Rect(-6, -2.5, 8 + size * 8, 5));
                    break;
                case "bubbles":
                    var r = 4 + size * size * 30;
                    ctx.DrawEllipse(Ink(0xBFEFFF, 0.08), new Pen(Ink(0xBFEFFF, 0.35), 1.2), p, r, r);
                    ctx.DrawEllipse(Ink(0xFFFFFF, 0.5), null, new Point(p.X - r * 0.35, p.Y - r * 0.35), r * 0.14, r * 0.14);
                    break;
                default:
                    ctx.DrawEllipse(Ink(0xFFF4C2, 0.35 + size * 0.5), null, p, 0.8 + size * 1.8, 0.8 + size * 1.8);
                    if (i % 11 == 0)
                    {
                        var pen = new Pen(Ink(0xFFF4C2, 0.7), 1);
                        ctx.DrawLine(pen, new Point(p.X - 8, p.Y), new Point(p.X + 8, p.Y));
                        ctx.DrawLine(pen, new Point(p.X, p.Y - 8), new Point(p.X, p.Y + 8));
                    }
                    break;
            }
        }
    }
}
