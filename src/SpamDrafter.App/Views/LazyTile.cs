using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SpamDrafter.App.ViewModels;

namespace SpamDrafter.App.Views;

/// <summary>
/// Vignette de la grille de cartes, pensée pour un défilement fluide.
/// <list type="bullet">
/// <item>La carte vivante (cadre, ombres, textes : ≈ 30 contrôles) n'est construite que lorsque la vignette est visible ou proche.</item>
/// <item><b>Cache d'image</b> : une fois la carte affichée et stable, elle est photographiée dans une image (à la taille réellement affichée) et
/// la carte vivante est retirée : la vignette n'est plus qu'une image, très légère à faire défiler (≈ 2 fois plus fluide, 4 fois moins de processeur).</item>
/// <item>Au survol, la carte vivante revient (agrandissement, inclinaison, reflet), puis l'image reprend la place.</item>
/// <item>L'image est refaite si la taille, le style du cadre, le thème ou la carte (skin, illustration) changent.</item>
/// <item>Quand la liste ne bouge plus, les cartes pas encore vues sont photographiées en arrière-plan, une à la fois.</item>
/// </list>
/// </summary>
public sealed class LazyTile : Decorator, Avalonia.Rendering.ICustomHitTest
{
    /// <summary>La case sent la souris sur toute sa place, même quand la carte inclinée s'en écarte (sinon elle clignote au bord).</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    public static readonly StyledProperty<object?> ItemProperty = AvaloniaProperty.Register<LazyTile, object?>(nameof(Item));
    public static readonly StyledProperty<IDataTemplate?> ContentTemplateProperty = AvaloniaProperty.Register<LazyTile, IDataTemplate?>(nameof(ContentTemplate));
    /// <summary>La carte à afficher.</summary>
    public object? Item { get => GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    /// <summary>Modèle de la carte vivante.</summary>
    public IDataTemplate? ContentTemplate { get => GetValue(ContentTemplateProperty); set => SetValue(ContentTemplateProperty, value); }

    // ---- état de cette vignette
    private bool _near;          // visible ou proche de l'écran
    private bool _queued;
    private bool _warm;          // construite hors écran pour être photographiée
    private bool _hover, _exitPending;
    private long _exitAt, _liveSince;
    private Control? _live;      // carte vivante (null si on montre l'image)
    private Image? _image;
    private Bitmap? _snap;
    private (int W, int H, double S, CardFrameMode Mode, uint Accent) _snapKey;
    private CardItem? _watched;

    // ---- ensemble des vignettes (pour photographier en arrière-plan)
    private const long ScrollQuietMs = 200;
    private const int MaxWarm = 10;   // cartes préparées en même temps hors écran
    private static readonly List<WeakReference<LazyTile>> All = new();
    private static readonly DispatcherTimer Pump = StartPump();

    private static DispatcherTimer StartPump()
    {
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        t.Tick += (_, _) => PumpStep();
        t.Start();
        return t;
    }

    public LazyTile()
    {
        EffectiveViewportChanged += OnViewport;
        // Pendant un défilement, une carte survolée reste une image mais s'anime quand même (agrandissement, inclinaison) : reconstruire
        // chaque carte croisée par la souris freinait tout le défilement. La carte vivante (reflets du cadre) revient dès que la liste s'arrête.
        PointerEntered += (_, _) => { _hover = true; _exitPending = false; if (Quiet) Update(); else ImageHover(true); };
        PointerExited += (_, _) =>
        {
            _exitPending = true; _exitAt = Environment.TickCount64;
            ImageHover(false);
            if (_live is not null && ReferenceEquals(Child, _live)) (_live as CardFace ?? _live.FindDescendantOfType<CardFace>())?.SimulateExit();
        };
        PointerMoved += (_, e) => TiltImage(e);
        lock (All) All.Add(new WeakReference<LazyTile>(this));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DropSnapshot();   // l'écran n'est plus là : on rend la mémoire
        _near = false; _warm = false; _hover = false; _exitPending = false;
        Update();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty)
        {
            if (_watched is not null) _watched.PropertyChanged -= OnItemChanged;
            _watched = Item as CardItem;
            if (_watched is not null) _watched.PropertyChanged += OnItemChanged;
            DropSnapshot(); _live = null;   // la vignette est réutilisée pour une autre carte
            Update();
        }
        else if (change.Property == ContentTemplateProperty) { DropSnapshot(); _live = null; Update(); }
    }

    /// <summary>La carte change (skin, illustration nette qui arrive…) : la photo n'est plus bonne, on la refera.</summary>
    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_snap is null) return;
        DropSnapshot();
        Update();
    }

    private void OnViewport(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var vp = e.EffectiveViewport;
        var h = Bounds.Height;
        if (double.IsInfinity(vp.Height) || double.IsNaN(vp.Height)) { SetNear(true); return; }   // pas de zone de défilement : on construit
        if (vp.Height <= 0 && vp.Width <= 0) return;                                              // mesure pas encore faite : on attend
        // Écart vertical entre la vignette (0..h) et la zone visible : négatif ou nul = visible.
        var gap = Math.Max(vp.Top - h, -vp.Bottom);
        var screen = Math.Max(vp.Height, 200);
        if (gap <= 0) SetNear(true);
        else if (gap < screen) { if (!_near && !_queued) { _queued = true; Dispatcher.UIThread.Post(() => { _queued = false; if (IsEffectivelyVisible) SetNear(true); }, DispatcherPriority.Background); } }
        else if (gap > screen * 3) SetNear(false);
    }

    private void SetNear(bool near) { if (_near == near) return; _near = near; Update(); }

    // ---------------------------------------------------------------- ce qui est affiché

    private (int W, int H, double S, CardFrameMode Mode, uint Accent)? CurrentKey()
    {
        if (TopLevel.GetTopLevel(this) is not { } top || Bounds.Width < 2 || Bounds.Height < 2) return null;
        var s = OverlayMenu.ScaleOf(this) * top.RenderScaling;
        var a = ThemeManager.Accent;
        return ((int)Math.Ceiling(Bounds.Width * s), (int)Math.Ceiling(Bounds.Height * s), Math.Round(s, 2), CardFrameStyle.Mode, (uint)(a.A << 24 | a.R << 16 | a.G << 8 | a.B));
    }

    private static bool Quiet => ElementSheen.MsSinceScroll > ScrollQuietMs;

    private bool SnapshotValid => _snap is not null && CurrentKey() is { } k && k.Equals(_snapKey);

    private void Update()
    {
        var wantLive = (_hover && (Quiet || _live is not null && ReferenceEquals(Child, _live))) || !SnapshotValid;
        Control? want;
        if (wantLive)
        {
            if (_near || _warm || _hover)
            {
                if (_live is null && ContentTemplate is { } t && Item is not null) { _live = t.Build(Item); _liveSince = Environment.TickCount64; }
                want = _live;
            }
            else { _live = null; want = null; }
        }
        else { _live = null; want = _image; }
        if (ReferenceEquals(Child, want)) { if (want is not null && want == _image) ImageHover(_hover && !_exitPending); return; }
        var wasImage = Child is not null && ReferenceEquals(Child, _image);
        var (scale, ax, ay) = (_imgNow, _imgTilt?.AngleX ?? 0, _imgTilt?.AngleY ?? 0);
        if (wasImage) ResetImageZoom();
        Child = want;
        if (want is not null && want == _image) { ImageHover(_hover && !_exitPending); return; }
        // La souris est déjà sur la carte : elle réagit tout de suite (sinon il faudrait attendre qu'elle bouge), en reprenant
        // l'agrandissement et l'inclinaison de l'image là où ils en étaient (pas de saut).
        if (_hover && !_exitPending && want is not null && want == _live)
        {
            if (_live is CardFace face) face.SimulateEnter(wasImage ? scale : 1, ax, ay);
            else Dispatcher.UIThread.Post(() => { if (_hover && !_exitPending && _live?.FindDescendantOfType<CardFace>() is { } f) f.SimulateEnter(); }, DispatcherPriority.Loaded);
        }
    }

    // ---------------------------------------------------------------- survol de l'image (mêmes mouvements que la carte vivante)

    private ScaleTransform? _imgScale;
    private Rotate3DTransform? _imgTilt;
    private DispatcherTimer? _imgAnim;
    private double _imgNow = 1;
    private bool _imgHover;
    private static int ImageHovers;   // compteur pour le banc de défilement
    private bool _zoomAllowed = true;   // la carte vivante de ce modèle s'agrandit-elle au survol ?
    private bool ZoomAllowed => _zoomAllowed && !Motion.Reduce && !CardFace.SuppressZoom;

    private void ImageHover(bool on)
    {
        if (_image is null || !ReferenceEquals(Child, _image) || on == _imgHover) return;
        _imgHover = on;
        if (on) ImageHovers++;
        if (!ZoomAllowed) { ResetImageZoom(); return; }
        if (on) AnimateImage(false, (CardFace.HoverPeak, 200, false), (CardFace.HoverRest, 140, true));
        else if (_imgScale is not null) AnimateImage(true, (CardFace.ExitDip, 110, false), (1.0, 90, true));
    }

    private void TiltImage(Avalonia.Input.PointerEventArgs e)
    {
        if (!_imgHover || _image is null || !ReferenceEquals(Child, _image) || !ZoomAllowed || Bounds.Width < 1 || Bounds.Height < 1) return;
        EnsureImageTransform();
        var q = e.GetPosition(this);
        _imgTilt!.AngleY = Math.Clamp(q.X / Bounds.Width - 0.5, -0.5, 0.5) * 18;
        _imgTilt.AngleX = -Math.Clamp(q.Y / Bounds.Height - 0.5, -0.5, 0.5) * 18;
    }

    private void EnsureImageTransform()
    {
        if (_imgScale is not null || _image is null) return;
        _imgScale = new ScaleTransform(_imgNow, _imgNow);
        _imgTilt = new Rotate3DTransform { Depth = 700 };
        var g = new TransformGroup();
        g.Children.Add(_imgScale); g.Children.Add(_imgTilt);
        _image.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        _image.RenderTransform = g;
    }

    private void ResetImageZoom()
    {
        _imgAnim?.Stop();
        _imgHover = false; _imgNow = 1; _imgScale = null; _imgTilt = null;
        if (_image is not null) _image.RenderTransform = null;
    }

    private void AnimateImage(bool relaxTilt, params (double To, double Ms, bool Soft)[] stages)
    {
        EnsureImageTransform();
        _imgAnim?.Stop();
        var from = _imgNow;
        var tx = _imgTilt!.AngleX; var ty = _imgTilt.AngleY;
        var start = DateTime.UtcNow;
        var total = stages.Sum(x => x.Ms);
        var timer = _imgAnim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += (_, _) =>
        {
            if (_imgScale is null || _imgTilt is null) { timer.Stop(); return; }
            var ms = (DateTime.UtcNow - start).TotalMilliseconds;
            if (ms >= total)
            {
                timer.Stop();
                SetImageScale(stages[^1].To);
                if (relaxTilt) { _imgTilt.AngleX = 0; _imgTilt.AngleY = 0; }
                if (!_imgHover && Math.Abs(_imgNow - 1) < 0.0005) ResetImageZoom();
                return;
            }
            double acc = 0, prev = from;
            foreach (var st in stages)
            {
                if (ms < acc + st.Ms)
                {
                    var t = (ms - acc) / st.Ms;
                    var k = st.Soft ? t * t * (3 - 2 * t) : 1 - Math.Pow(1 - t, 3);
                    SetImageScale(prev + (st.To - prev) * k);
                    break;
                }
                acc += st.Ms; prev = st.To;
            }
            if (relaxTilt) { var r = Math.Max(0, 1 - ms / stages[0].Ms); _imgTilt.AngleX = tx * r; _imgTilt.AngleY = ty * r; }
        };
        timer.Start();
    }

    private void SetImageScale(double k)
    {
        _imgNow = k;
        if (_imgScale is not null) { _imgScale.ScaleX = k; _imgScale.ScaleY = k; }
    }

    /// <summary>Un fond transparent rend toute la vignette sensible à la souris, même quand elle n'affiche que l'image.</summary>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
    }

    // ---------------------------------------------------------------- la photo

    private bool ReadyToShoot()
    {
        // Tests du moins cher au plus cher : la pompe passe sur toutes les vignettes plusieurs fois par seconde.
        if (_snap is not null || _hover || _exitPending || _live is null || !ReferenceEquals(Child, _live)) return false;
        if (!IsEffectivelyVisible) return false;
        var age = Environment.TickCount64 - _liveSince;
        if (age < 400) return false;
        var face = _live.FindDescendantOfType<CardFace>();
        if (face is null) return age > 400;
        return face.ImagesReady || (age > 4000 && face.HasThumbnail);
    }

    private void TakeSnapshot()
    {
        if (CurrentKey() is not { } key) return;
        try
        {
            var w = Bounds.Width; var h = Bounds.Height;
            var dpi = new Vector(96.0 * key.W / w, 96.0 * key.H / h);
            var rtb = new RenderTargetBitmap(new PixelSize(key.W, key.H), dpi);
            rtb.Render(this);
            var shot = ToRaster(rtb);
            _zoomAllowed = (_live as CardFace ?? _live?.FindDescendantOfType<CardFace>())?.HoverZoom ?? false;
            rtb.Dispose();
            DropSnapshot();
            _snap = shot; _snapKey = key;
            _image = new Image { Source = shot, Stretch = Stretch.Fill, IsHitTestVisible = false };
            // La photo a exactement la taille affichée : pas besoin d'un filtrage coûteux à chaque image de l'écran.
            RenderOptions.SetBitmapInterpolationMode(_image, Avalonia.Media.Imaging.BitmapInterpolationMode.LowQuality);
        }
        catch { DropSnapshot(); }
    }

    /// <summary>
    /// Copie la photo dans une image ordinaire (en mémoire) : une surface de rendu se redessine plus lentement qu'une image simple
    /// à chaque image de l'écran.
    /// </summary>
    private static Bitmap ToRaster(RenderTargetBitmap rtb)
    {
        var size = rtb.PixelSize;
        var stride = size.Width * 4;
        var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(stride * size.Height);
        try
        {
            rtb.CopyPixels(new PixelRect(size), buffer, stride * size.Height, stride);
            // Déclarée à 96 points par pouce : sa taille égale ses pixels, et l’image la montre en entier. Avec le réglage de l’écran,
            // seul le coin en haut à gauche était affiché (cartes grossies et rognées à 125 %).
            return new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul, buffer, size, new Vector(96, 96), stride);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Nombre de vignettes photographiées et vivantes (outil de mesure).</summary>
    public static string Stats()
    {
        int snaps = 0, live = 0, total = 0;
        lock (All) foreach (var r in All) if (r.TryGetTarget(out var t) && TopLevel.GetTopLevel(t) is not null) { total++; if (t._snap is not null) snaps++; if (t._live is not null) live++; }
        return $"vignettes={total} photos={snaps} vivantes={live} survols_image={ImageHovers}";
    }

    private void DropSnapshot()
    {
        ResetImageZoom();
        if (_image is not null) { if (ReferenceEquals(Child, _image)) Child = null; _image.Source = null; _image = null; }
        _snap?.Dispose(); _snap = null;
    }

    // ---------------------------------------------------------------- pompe : photos et préparation en arrière-plan

    private static void PumpStep()
    {
        var idle = ElementSheen.MsSinceScroll > 600;
        var shots = idle ? 4 : 1;
        var candidates = new List<LazyTile>(); var warmBusy = 0;
        lock (All)
        {
            for (var i = All.Count - 1; i >= 0; i--)
                if (!All[i].TryGetTarget(out _)) All.RemoveAt(i);
            foreach (var r in All)
            {
                if (!r.TryGetTarget(out var t) || TopLevel.GetTopLevel(t) is null) continue;
                if (t._exitPending && Environment.TickCount64 - t._exitAt > 350) { t._exitPending = false; t._hover = false; t.Update(); }
                else if (t._hover && !t._exitPending && t._live is null && Quiet) t.Update();
                // Taille, thème ou cadre changés : vérifié seulement au repos (pendant un défilement, rien de tout cela ne change).
                else if (idle && t._snap is not null && !t.SnapshotValid) { t.DropSnapshot(); t.Update(); }
                if (shots > 0 && t.ReadyToShoot()) { t.TakeSnapshot(); t._warm = false; t.Update(); shots--; continue; }
                if (t._warm) warmBusy++;
                else if (candidates.Count < MaxWarm && idle && !t._near && t._snap is null && t.IsEffectivelyVisible && t.Bounds.Width > 2 && t.Item is not null) candidates.Add(t);
            }
        }
        // Quelques cartes à la fois sont préparées hors écran, seulement quand la liste est au repos.
        if (!idle) return;
        foreach (var c in candidates.Take(Math.Max(0, MaxWarm - warmBusy))) { c._warm = true; c.Update(); }
    }
}
