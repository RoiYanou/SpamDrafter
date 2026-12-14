using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SpamDrafter.App.Services;
using SpamDrafter.Core.Overlay;

namespace SpamDrafter.App.Views;

/// <summary>
/// Le logo de SpamDrafter posé sur le jeu : à moitié transparent (plein au survol), un clic ouvre SpamDrafter,
/// on le déplace en le tirant, on l'étire par ses bords (sans le déformer) et un clic droit propose de le remettre par défaut.
/// La fenêtre est découpée à la forme du logo : seul le dessin répond à la souris, le reste laisse passer les clics au jeu.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class OverlayWindow : Window
{
    private readonly Image _logo;
    // Carré utile du fichier du logo (le reste est une marge vide) et transparence de chacun de ses pixels.
    private const int CropX = 53, CropY = 64, CropSide = 383;
    private readonly byte[] _pixels = new byte[CropSide * CropSide * 4];
    private int _shapeSide;
    private Window? _menu;
    private bool _pressed, _moved;
    private int _edgeX, _edgeY;
    private (int X, int Y) _from;
    private ScreenRect _start;

    /// <summary>Clic simple sur le logo.</summary>
    public event Action? Clicked;
    /// <summary>Le joueur a fini de déplacer ou d'étirer le logo.</summary>
    public event Action<ScreenRect>? Moved;
    /// <summary>Le joueur demande la place et la taille par défaut (clic droit).</summary>
    public event Action? ResetRequested;

    public bool IsBusy => _pressed;
    /// <summary>Fenêtre du jeu : le logo ne peut pas en sortir.</summary>
    public ScreenRect Game { get; set; }

    public OverlayWindow()
    {
        Title = "SpamDrafter (logo)";
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        Width = Height = 118;
        var image = new Bitmap(AssetLoader.Open(new Uri("avares://SpamDrafter/Assets/logo.png")));
        var pin = GCHandle.Alloc(_pixels, GCHandleType.Pinned);
        try { image.CopyPixels(new PixelRect(CropX, CropY, CropSide, CropSide), pin.AddrOfPinnedObject(), _pixels.Length, CropSide * 4); }
        finally { pin.Free(); }
        _logo = new Image { Source = new CroppedBitmap(image, new PixelRect(CropX, CropY, CropSide, CropSide)), Opacity = 0.5 };
        Content = new Border { Background = Brushes.Transparent, Child = _logo };
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle()?.Handle is not { } handle) return;
            SpamGame.MakeFloating(handle);
            SpamGame.DisableTransitions(handle);
            _shapeSide = 0;
            ApplyShape();
        };
        PointerEntered += (_, _) => Highlight(true);
        PointerExited += (_, _) => { if (!_pressed) Highlight(false); };
        Closed += (_, _) => CloseMenu();
    }

    private void Highlight(bool on) => _logo.Opacity = on ? 1 : 0.5;

    private void ApplyShape()
    {
        var side = (int)Math.Round(Width * RenderScaling);
        if (side == _shapeSide || side <= 0 || TryGetPlatformHandle()?.Handle is not { } handle) return;
        _shapeSide = side;
        SpamGame.SetShape(handle, side, (x, y) => Solid(x, y, side));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible) CloseMenu();
    }

    private void CloseMenu()
    {
        var menu = _menu;
        _menu = null;
        menu?.Close();
    }

    // Une petite fenêtre à part : un menu ordinaire ne se fermerait pas, puisque le logo ne prend jamais le clavier au jeu.
    private void ShowMenu()
    {
        CloseMenu();
        var button = new Button { Content = "Remettre à la place et à la taille par défaut", FontSize = 13, Padding = new Thickness(12, 8) };
        var menu = new Window
        {
            Title = "SpamDrafter (menu du logo)", WindowDecorations = WindowDecorations.None, SizeToContent = SizeToContent.WidthAndHeight,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent], Background = Brushes.Transparent,
            Topmost = true, ShowActivated = false, ShowInTaskbar = false, CanResize = false, Content = button,
        };
        button.Click += (_, _) => { CloseMenu(); ResetRequested?.Invoke(); };
        menu.Opened += (_, _) =>
        {
            if (menu.TryGetPlatformHandle()?.Handle is { } handle) SpamGame.MakeFloating(handle);
            // Au-dessus du logo (en dessous s'il n'y a pas la place), sans sortir du jeu.
            int w = (int)Math.Ceiling(menu.Bounds.Width * menu.RenderScaling), h = (int)Math.Ceiling(menu.Bounds.Height * menu.RenderScaling);
            var size = (int)Math.Round(Width * RenderScaling);
            var x = Math.Clamp(Position.X + (size - w) / 2, Game.X, Math.Max(Game.X, Game.X + Game.Width - w));
            var y = Position.Y - h - 4 >= Game.Y ? Position.Y - h - 4 : Position.Y + size + 4;
            menu.Position = new PixelPoint(x, y);
        };
        _menu = menu;
        menu.Show();
        // Il se referme tout seul s'il n'est pas utilisé.
        DispatcherTimer.RunOnce(() => { if (_menu == menu) CloseMenu(); }, TimeSpan.FromSeconds(5));
    }

    /// <summary>Pose la fenêtre à la place donnée (pixels d'écran).</summary>
    public void MoveTo(ScreenRect spot)
    {
        Position = new PixelPoint(spot.X, spot.Y);
        var size = spot.Width / RenderScaling;
        if (Math.Abs(Width - size) > 0.01) Width = Height = size;
        ApplyShape();
    }

    /// <summary>Le pixel (x, y) d'un logo de <paramref name="side"/> pixels de côté fait-il partie du dessin ?</summary>
    private bool Solid(int x, int y, int side) => _pixels[(y * CropSide / side * CropSide + x * CropSide / side) * 4 + 3] > 40;

    // Les bords à étirer suivent le contour du dessin, pas le carré invisible qui l'entoure.
    private (int X, int Y) EdgeAt(Point p)
    {
        var side = (int)Math.Round(Width * RenderScaling);
        if (side <= 0) return (0, 0);
        int x = Math.Clamp((int)(p.X * RenderScaling), 0, side - 1), y = Math.Clamp((int)(p.Y * RenderScaling), 0, side - 1);
        var edge = Math.Max(8, side * 0.12);
        return (Near(x, i => Solid(i, y, side)), Near(y, i => Solid(x, i, side)));

        // -1 ou 1 si la position est près du début ou de la fin du dessin sur cette ligne (ou colonne), sinon 0.
        int Near(int at, Func<int, bool> solid)
        {
            int first = 0, last = side - 1;
            while (first < last && !solid(first)) first++;
            while (last > first && !solid(last)) last--;
            int before = at - first, after = last - at;
            return Math.Min(before, after) >= edge ? 0 : before <= after ? -1 : 1;
        }
    }

    private static StandardCursorType CursorFor(int x, int y) => (x, y) switch
    {
        (0, 0) => StandardCursorType.Hand,
        (_, 0) => StandardCursorType.SizeWestEast,
        (0, _) => StandardCursorType.SizeNorthSouth,
        _ => x == y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner,
    };

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed) { if (!_pressed) ShowMenu(); return; }
        if (!buttons.IsLeftButtonPressed) return;
        CloseMenu();
        (_edgeX, _edgeY) = EdgeAt(e.GetPosition(this));
        _pressed = true; _moved = false;
        _from = SpamGame.Cursor();
        _start = new ScreenRect(Position.X, Position.Y, (int)Math.Round(Width * RenderScaling), (int)Math.Round(Height * RenderScaling));
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pressed)
        {
            var (x, y) = EdgeAt(e.GetPosition(this));
            Cursor = new Cursor(CursorFor(x, y));
            return;
        }
        var (cx, cy) = SpamGame.Cursor();
        int dx = cx - _from.X, dy = cy - _from.Y;
        if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;   // un clic qui tremble reste un clic
        _moved = true;
        if (_edgeX != 0 || _edgeY != 0)
            MoveTo(OverlayMath.Resize(_start, _edgeX, _edgeY, dx, dy,
                OverlayMath.Size(Game, OverlayMath.MinScale), OverlayMath.Size(Game, OverlayMath.MaxScale)));
        else
        {
            var (fx, fy) = OverlayMath.Fraction(Game, _start.Width, _start.X + dx, _start.Y + dy);
            MoveTo(OverlayMath.Place(Game, _start.Width, fx, fy));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed) return;
        _pressed = false;
        e.Pointer.Capture(null);
        Highlight(IsPointerOver);
        if (_moved)
            Moved?.Invoke(new ScreenRect(Position.X, Position.Y, (int)Math.Round(Width * RenderScaling), (int)Math.Round(Height * RenderScaling)));
        else if (_edgeX == 0 && _edgeY == 0)
            Clicked?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pressed = false;
    }
}
