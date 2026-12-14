using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SpamDrafter.App.Views;

/// <summary>
/// Les curseurs de l'application (« Carte » : violet, bord jaune, une seconde carte rose derrière, comme le logo). Ils sont dessinés ici,
/// puis remplacent partout le curseur de Windows de même forme : le reste de l'application continue d'écrire <c>Cursor="Hand"</c>.
/// Le tour de la fenêtre et sa barre de titre, dessinés par Windows, gardent le curseur habituel.
/// </summary>
public static class AppCursors
{
    private const string Arrow = "M7 3 V25 L12.5 20 L16 29 L21.5 26.8 L18 18.5 H25.5 Z";
    private const string Hand = "M12.5 3 C14.2 3 15.2 4.2 15.2 5.8 V14 C15.8 12.2 19.5 12.4 19.7 14.6 C20.7 13.1 23.7 13.6 23.8 15.6 "
        + "C25.2 14.6 27 15.6 27 17.6 V22 C27 26.5 24 29 20 29 H17 C14 29 12.2 27.5 10.5 25 L6 19 C4.8 16.8 7.5 15.2 9.2 17 L9.8 17.7 V5.8 C9.8 4.2 10.8 3 12.5 3 Z";
    private const string Text = "M9 4 H14.5 L16 5.2 L17.5 4 H23 V8 H18.5 V24 H23 V28 H17.5 L16 26.8 L14.5 28 H9 V24 H13.5 V8 H9 Z";
    private const string Stretch = "M2.5 16 L10 9 V13.5 H22 V9 L29.5 16 L22 23 V18.5 H10 V23 Z";
    private const string Move = "M16 2 L21.5 8 H18 V14 H24 V10.5 L30 16 L24 21.5 V18 H18 V24 H21.5 L16 30 L10.5 24 H14 V18 H8 V21.5 L2 16 L8 10.5 V14 H14 V8 H10.5 Z";
    private const string Wait = "M8 3 H24 V7 H22 C22 11 20.5 13.5 18 16 C20.5 18.5 22 21 22 25 H24 V29 H8 V25 H10 C10 21 11.5 18.5 14 16 C11.5 13.5 10 11 10 7 H8 Z";
    private const string Forbidden = "M16 3 A13 13 0 1 0 16 29 A13 13 0 1 0 16 3 Z M16 8 C17.6 8 19 8.4 20.3 9.2 L9.2 20.3 C8.4 19 8 17.6 8 16 C8 11.6 11.6 8 16 8 Z "
        + "M22.8 11.7 C23.6 13 24 14.4 24 16 C24 20.4 20.4 24 16 24 C14.4 24 13 23.6 11.7 22.8 Z";

    private static readonly Dictionary<string, Cursor> Made = new();
    private static double _scale = 1;

    /// <summary>À appeler une fois, avant la première fenêtre.</summary>
    public static void Register()
    {
        // Un curseur de Windows posé quelque part (par l'application ou par le thème) est remplacé par le nôtre.
        InputElement.CursorProperty.Changed.AddClassHandler<InputElement>((element, change) =>
        {
            if (change.GetNewValue<Cursor?>() is { } asked && For(asked.ToString()) is { } ours) element.SetCurrentValue(InputElement.CursorProperty, ours);
        });
        // La flèche de chaque fenêtre, menu flottant compris : les contrôles sans curseur propre l'héritent.
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<TopLevel>((top, _) =>
        {
            if (top.Cursor is not null) return;
            if (Made.Count == 0) _scale = Math.Clamp(top.RenderScaling, 1, 3);   // taille réglée sur l'écran de la première fenêtre
            if (For(nameof(StandardCursorType.Arrow)) is { } arrow) top.SetCurrentValue(InputElement.CursorProperty, arrow);
        });
    }

    private static Cursor? For(string? kind)
    {
        if (kind is null) return null;
        if (Made.TryGetValue(kind, out var known)) return known;
        var centre = new Point(16, 16);
        Cursor? made = kind switch
        {
            "Arrow" or "Help" or "UpArrow" => Draw(new Point(7, 3), (Arrow, 0)),
            "Hand" => Draw(new Point(12.5, 3), (Hand, 0)),
            "Ibeam" or "IBeam" => Draw(centre, (Text, 0)),
            "SizeWestEast" or "LeftSide" or "RightSide" => Draw(centre, (Stretch, 0)),
            "SizeNorthSouth" or "TopSide" or "BottomSide" => Draw(centre, (Stretch, 90)),
            "TopLeftCorner" or "BottomRightCorner" => Draw(centre, (Stretch, 45)),
            "TopRightCorner" or "BottomLeftCorner" => Draw(centre, (Stretch, -45)),
            "SizeAll" or "Cross" or "DragMove" or "DragCopy" or "DragLink" => Draw(centre, (Move, 0)),
            "Wait" or "AppStarting" => Draw(centre, (Wait, 0)),
            "No" => Draw(centre, (Forbidden, 0)),
            _ => null,   // « aucun curseur » reste tel quel
        };
        if (made is not null) Made[kind] = made;
        return made;
    }

    private static Cursor Draw(Point hotSpot, (string Path, double Angle) shape)
    {
        var size = (int)Math.Round(32 * _scale);
        return new Cursor(Picture(shape, size), new PixelPoint((int)Math.Round(hotSpot.X * size / 34.0), (int)Math.Round(hotSpot.Y * size / 34.0)));
    }

    private static RenderTargetBitmap Picture((string Path, double Angle) shape, int size)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        var geometry = Geometry.Parse(shape.Path);
        var turn = About(shape.Angle, 0, 0);
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(size / 34.0, size / 34.0)))
        {
            // La carte rose, un peu décalée et penchée derrière.
            using (context.PushTransform(turn * About(-5, 2.6, 1.4)))
                context.DrawGeometry(new SolidColorBrush(Color.Parse("#E86FC0")), null, geometry);
            using (context.PushTransform(turn))
                context.DrawGeometry(new SolidColorBrush(Color.Parse("#2B1B52")),
                    new Pen(new SolidColorBrush(Color.Parse("#FFC93C")), 2, lineJoin: PenLineJoin.Round), geometry);
        }
        return bitmap;
    }

    /// <summary>Rotation autour du milieu du dessin, puis décalage.</summary>
    private static Matrix About(double degrees, double dx, double dy) =>
        Matrix.CreateTranslation(-16, -16) * Matrix.CreateRotation(degrees * Math.PI / 180) * Matrix.CreateTranslation(16 + dx, 16 + dy);
}
