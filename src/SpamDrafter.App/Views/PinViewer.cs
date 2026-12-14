using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SpamDrafter.App.Views;

/// <summary>
/// Visionneuse 3D d'un pin's : on le fait tourner à la souris (glisser), il continue un instant sur sa lancée,
/// la molette rapproche ou éloigne, un double-clic le remet face à soi.
/// </summary>
public sealed class PinViewer : Control
{
    public static readonly StyledProperty<PinModel?> ModelProperty = AvaloniaProperty.Register<PinViewer, PinModel?>(nameof(Model));
    public PinModel? Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }

    static PinViewer()
    {
        AffectsRender<PinViewer>(ModelProperty);
        ModelProperty.Changed.AddClassHandler<PinViewer>((v, e) =>
        {
            // Même pin's dans une autre rareté : on garde l'angle de vue ; nouveau pin's : tour d'accueil.
            if (e.OldValue is PinModel a && e.NewValue is PinModel b && ReferenceEquals(a.Face, b.Face)) v.Wake();
            else v.Replay();
        });
    }

    public PinViewer()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.SizeAll);
        ClipToBounds = true;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => Tick();
    }

    private readonly DispatcherTimer _timer;
    private PinPose _pose = Rest();
    private WriteableBitmap? _bmp;
    private int[] _buf = Array.Empty<int>();
    private float _zoom = 1f;
    private bool _dragging;
    private Point _last;
    private long _lastTick, _lastMove;
    private Vector2 _vel;                // rad/s : x = autour de l'axe vertical, y = autour de l'axe horizontal
    private float _intro = 1f;           // 1 → 0 : le pin's arrive en tournant sur lui-même
    private int _introKind;              // 0 = tour complet, 1 = retour face (depuis la pose actuelle)
    private PinPose _introFrom;
    private bool _dirty = true;

    /// <summary>Pose de départ : un peu de biais pour qu'on voie tout de suite l'épaisseur.</summary>
    private static PinPose Rest()
    {
        var p = PinPose.Rest;
        p.Rotate(Vector3.UnitY, -0.42f);
        p.Rotate(Vector3.UnitX, 0.18f);
        return p;
    }

    /// <summary>Le pin's refait un tour d'accueil et s'arrête dans sa pose de départ.</summary>
    public void Replay()
    {
        _pose = Rest(); _vel = default; _zoom = 1f;
        _intro = 1f; _introKind = 0;
        Wake();
    }

    /// <summary>Le pin's revient doucement bien en face.</summary>
    public void ResetPose()
    {
        _vel = default; _introFrom = Effective(); _pose = PinPose.Rest; _intro = 1f; _introKind = 1; _zoom = 1f;
        Wake();
    }

    private void Wake() { _dirty = true; _lastTick = Environment.TickCount64; if (!_timer.IsEnabled) _timer.Start(); }

    private void Tick()
    {
        long now = Environment.TickCount64;
        float dt = Math.Clamp((now - _lastTick) / 1000f, 0.001f, 0.06f);
        _lastTick = now;
        bool moving = false;

        if (_intro > 0f)
        {
            _intro = MathF.Max(0f, _intro - dt / (_introKind == 0 ? 1.25f : 0.6f));
            moving = true; _dirty = true;
        }
        if (!_dragging && _vel.LengthSquared() > 0.0025f)
        {
            _pose.Rotate(Vector3.UnitY, _vel.X * dt); _pose.Rotate(Vector3.UnitX, _vel.Y * dt);
            _vel *= MathF.Exp(-dt * 2.6f);               // la lancée s'éteint doucement
            moving = true; _dirty = true;
        }
        else if (!_dragging) _vel = default;

        if (_dirty) { _dirty = false; Draw(); InvalidateVisual(); }
        if (!moving && !_dragging) _timer.Stop();
    }

    /// <summary>Pose utilisée pour le dessin : la pose de l'utilisateur, plus le tour d'accueil ou le retour en cours.</summary>
    private PinPose Effective()
    {
        if (_intro <= 0f) return _pose;
        float e = 1 - _intro; e = 1 - (1 - e) * (1 - e) * (1 - e);   // ralentit à l'arrivée
        if (_introKind == 0)
        {
            var p = _pose;
            p.Rotate(Vector3.UnitY, (1 - e) * MathF.PI * 2f);
            return p;
        }
        // Retour : on tourne de la pose actuelle vers la pose de départ en suivant le plus court chemin.
        var target = _pose;
        var from = _introFrom;
        // Rotation qui amène 'from' sur 'target' : q = target · from⁻¹ (matrices dont les colonnes sont les axes).
        var q = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(ToQuat(from), ToQuat(target), e));
        return new PinPose { X = new Vector3(q.M11, q.M12, q.M13), Y = new Vector3(q.M21, q.M22, q.M23), Z = new Vector3(q.M31, q.M32, q.M33) };
    }

    private static Quaternion ToQuat(PinPose p)
    {
        var m = new Matrix4x4(p.X.X, p.X.Y, p.X.Z, 0, p.Y.X, p.Y.Y, p.Y.Z, 0, p.Z.X, p.Z.Y, p.Z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    private void Draw()
    {
        if (Model is null) return;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int size = (int)Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) * scale, 160, 840);
        if (_bmp is null || _bmp.PixelSize.Width != size)
        {
            _bmp?.Dispose();
            _bmp = new WriteableBitmap(new PixelSize(size, size), new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _buf = new int[size * size];
        }
        PinRenderer.Render(Model, Effective(), _zoom, size, size, _buf);
        using var fb = _bmp.Lock();
        System.Runtime.InteropServices.Marshal.Copy(_buf, 0, fb.Address, _buf.Length);   // lignes contiguës : le bitmap est carré, 4 octets par pixel
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); _dirty = true; if (Model is not null) Wake(); }

    public override void Render(DrawingContext ctx)
    {
        ctx.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));   // zone cliquable même là où le pin's n'est pas dessiné
        if (_bmp is null) { if (Model is not null) { Draw(); } if (_bmp is null) return; }
        double side = Math.Min(Bounds.Width, Bounds.Height);
        var dest = new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
        ctx.DrawImage(_bmp, new Rect(0, 0, _bmp.PixelSize.Width, _bmp.PixelSize.Height), dest);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pt = e.GetCurrentPoint(this);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) { ResetPose(); return; }
        _dragging = true; _last = pt.Position; _vel = default; _lastMove = Environment.TickCount64;
        if (_intro > 0f) { _pose = Effective(); _intro = 0f; }   // on attrape le pin's en plein tour d'accueil
        e.Pointer.Capture(this);
        Cursor = new Cursor(StandardCursorType.SizeAll);
        Wake();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        var p = e.GetPosition(this);
        long now = Environment.TickCount64;
        float dt = Math.Max((now - _lastMove) / 1000f, 0.004f);
        // Le pin's suit le doigt : 1 pixel ≈ 0,0125 radian (un peu plus de 4 tours pour traverser l'écran).
        const float k = 0.0125f;
        float ax = (float)(p.X - _last.X) * k, ay = (float)(p.Y - _last.Y) * k;
        _pose.Rotate(Vector3.UnitY, ax); _pose.Rotate(Vector3.UnitX, ay);
        _pose.Orthonormalize();
        var v = new Vector2(ax / dt, ay / dt);
        _vel = Vector2.Lerp(_vel, v, 0.5f);            // vitesse lissée, reprise au lâcher
        _last = p; _lastMove = now; _dirty = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        if (Environment.TickCount64 - _lastMove > 90) _vel = default;   // on s'est arrêté avant de lâcher : pas de lancée
        _vel = Vector2.Clamp(_vel, new Vector2(-14), new Vector2(14));
        Wake();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _zoom = Math.Clamp(_zoom * MathF.Pow(1.12f, (float)e.Delta.Y), 0.7f, 2.2f);
        Wake();
        e.Handled = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
