using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

/// <summary>
/// Fiche détaillée d'une carte. La grande carte de la fiche « vitrine » s'incline selon la souris (±14°) et se retourne en 700 ms
/// quand on passe de la carte de base au skin. « Désactiver les animations » (<see cref="Motion.Reduce"/>) coupe les deux.
/// </summary>
public partial class CardDetailView : UserControl
{
    private readonly Rotate3DTransform _rotation = new() { Depth = 700 };
    private readonly DispatcherTimer _flip = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private DateTime _flipStart;
    private LibraryViewModel? _vm;

    /// <summary>Titre d'un talent cliqué : son menu se ferme, puis le talent s'ouvre dans la Bibliothèque.</summary>
    private void TalentLink_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: TalentLine line } link) return;
        if (Avalonia.LogicalTree.LogicalExtensions.FindLogicalAncestorOfType<Collapse>(link) is { } menu) menu.IsOpen = false;
        line.Open?.Execute(null);
    }

    public CardDetailView()
    {
        InitializeComponent();
        var heroGroup = new TransformGroup();
        heroGroup.Children.Add(_heroScale); heroGroup.Children.Add(_rotation);
        Hero.RenderTransform = heroGroup;
        var sheetGroup = new TransformGroup();
        sheetGroup.Children.Add(_sheetScale); sheetGroup.Children.Add(_sheetMove);
        Sheet.RenderTransform = sheetGroup;
        Sheet.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        _open.Tick += (_, _) => OpenTick();
        // Un clic sur le fond assombri (en dehors de la fiche) ferme la fiche.
        Backdrop.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, Backdrop)) { _vm?.CloseOverlayCommand.Execute(null); e.Handled = true; }
        };
        Backdrop.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) { CardFace.SuppressZoom = Backdrop.IsVisible; if (Backdrop.IsVisible) { CardFace.DismissAllZooms(); PlayOpen(); Sounds.Play(SoundKind.Open); } else Sounds.Play(SoundKind.Close); } };
        // Clic sur la grande carte : un bruitage métallique, tiré au hasard parmi trois.
        Hero.PointerPressed += (_, e) => { if (e.GetCurrentPoint(Hero).Properties.IsLeftButtonPressed) Sounds.PlayAnyMetal(); };
        HeroZone.PointerMoved += (_, e) =>
        {
            if (Motion.Reduce || _flip.IsEnabled || _open.IsEnabled) return;
            var p = e.GetPosition(HeroZone);
            _rotation.AngleY = (p.X / Hero.Bounds.Width - 0.5) * 28;
            _rotation.AngleX = -(p.Y / Hero.Bounds.Height - 0.5) * 28;
        };
        HeroZone.PointerExited += (_, _) => { if (!_flip.IsEnabled && !_open.IsEnabled) { _rotation.AngleX = 0; _rotation.AngleY = 0; } };
        _flip.Tick += (_, _) =>
        {
            var t = (DateTime.UtcNow - _flipStart).TotalMilliseconds / 700;
            if (t >= 1) { _flip.Stop(); _rotation.AngleY = 0; _rotation.AngleX = 0; return; }
            var ease = 1 - Math.Pow(1 - t, 3);            // départ rapide, arrivée douce
            _rotation.AngleY = -90 * (1 - ease);
        };
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.SkinFlipped -= Flip;
            _vm = DataContext as LibraryViewModel;
            if (_vm is not null) _vm.SkinFlipped += Flip;
        };
    }

    // ---------------------------------------------------------------- animation d'ouverture
    // Le fond s'assombrit en fondu, la fiche surgit (légèrement agrandie depuis 94 %, en montant), puis la grande carte entre en pivotant
    // avec un petit rebond et un éclat de lumière la traverse. 0,9 s en tout ; coupée par « Désactiver les animations ».

    private readonly ScaleTransform _heroScale = new(1, 1);
    private readonly ScaleTransform _sheetScale = new(1, 1);
    private readonly TranslateTransform _sheetMove = new();
    private readonly DispatcherTimer _open = new() { Interval = TimeSpan.FromMilliseconds(8) };
    private DateTime _openStart;
    private LinearGradientBrush? _sweepBrush;
    private const double OpenMs = 900;

    private void PlayOpen()
    {
        _flip.Stop();
        if (Motion.Reduce) { SetOpen(OpenMs); return; }
        _openStart = DateTime.UtcNow;
        SetOpen(0);
        _open.Start();
    }

    private void OpenTick()
    {
        var ms = (DateTime.UtcNow - _openStart).TotalMilliseconds;
        if (ms >= OpenMs || !Backdrop.IsVisible) { _open.Stop(); SetOpen(OpenMs); return; }
        SetOpen(ms);
    }

    private static double Clamp01(double v) => Math.Clamp(v, 0, 1);
    private static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);
    /// <summary>Arrivée qui dépasse un peu sa cible puis revient (effet « ressort »).</summary>
    private static double EaseOutBack(double t, double k = 1.6) => 1 + (k + 1) * Math.Pow(t - 1, 3) + k * Math.Pow(t - 1, 2);

    private void SetOpen(double ms)
    {
        // Fond assombri : 0 → 200 ms.
        Backdrop.Opacity = EaseOut(Clamp01(ms / 200));
        // Fiche : 0 → 340 ms, de 94 % à 100 %, en montant de 26 px.
        var s = Clamp01(ms / 340);
        var k = 0.94 + 0.06 * EaseOutBack(s, 1.2);
        _sheetScale.ScaleX = k; _sheetScale.ScaleY = k;
        _sheetMove.Y = 26 * (1 - EaseOut(s));
        Sheet.Opacity = EaseOut(Clamp01(ms / 220));
        // Grande carte : 90 → 680 ms, pivote de 80° à 0 (léger dépassement), grandit de 80 % à 100 %.
        var h = Clamp01((ms - 90) / 590);
        var e = EaseOutBack(h, 1.4);
        _rotation.AngleY = 80 * (1 - e);
        _rotation.AngleX = 12 * (1 - EaseOut(h));
        var hs = 0.8 + 0.2 * EaseOut(h);
        _heroScale.ScaleX = hs; _heroScale.ScaleY = hs;
        Hero.Opacity = EaseOut(Clamp01((ms - 90) / 180));
        // Éclat de lumière : 480 → 900 ms, une bande claire en diagonale qui traverse la carte.
        var w = (ms - 480) / 420;
        if (w <= 0 || w >= 1) { Sweep.Opacity = 0; return; }
        _sweepBrush ??= new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(185, 255, 250, 225), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Colors.Transparent, 1) },
        };
        Sweep.Background = _sweepBrush;
        Sweep.Height = Math.Max(0, HeroFace.Bounds.Height - HeroFace.BodyReserve.Top - HeroFace.BodyReserve.Bottom - 6);   // pas plus haut que la carte
        var c = -0.2 + 1.4 * EaseOut(w);   // centre de la bande, de -0,2 à 1,2 le long de la diagonale
        var st = _sweepBrush.GradientStops;
        st[1].Offset = Clamp01(c - 0.14); st[2].Offset = Clamp01(c); st[3].Offset = Clamp01(c + 0.14);
        Sweep.Opacity = Math.Sin(Math.PI * w);
    }

    private void Flip()
    {
        if (Motion.Reduce || _open.IsEnabled) return;
        Sounds.Play(SoundKind.Page);   // glissando de harpe : la carte se retourne
        _flipStart = DateTime.UtcNow;
        _flip.Start();
    }
}
