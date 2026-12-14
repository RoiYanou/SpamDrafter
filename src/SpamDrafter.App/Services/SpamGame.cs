using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using SpamDrafter.Core.Overlay;

namespace SpamDrafter.App.Services;

/// <summary>Le jeu SPAM sur ce PC (Windows) : est-il ouvert, le lancer par Steam, passer devant lui.</summary>
[SupportedOSPlatform("windows")]
internal static class SpamGame
{
    private const string AppId = "2902720", ProcessName = "SPAM";

    /// <summary>Processus et fenêtre principale du jeu. Fenêtre nulle : le jeu démarre encore.</summary>
    public static (int ProcessId, IntPtr Window) Find()
    {
        var found = (ProcessId: 0, Window: IntPtr.Zero);
        foreach (var process in Process.GetProcessesByName(ProcessName))
            using (process)
                if (found.Window == IntPtr.Zero)
                    found = (process.Id, process.MainWindowHandle);
        return found;
    }

    public static bool IsInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps\" + AppId);
        return key?.GetValue("Installed") is 1;
    }

    public static bool TryLaunch()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("steam://rungameid/" + AppId) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>Icône du jeu telle que Steam l'affiche, lue dans le cache de Steam du joueur ; null si elle n'y est pas.</summary>
    public static string? IconPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is not string steam) return null;
            var cache = Path.Combine(steam, "appcache", "librarycache", AppId);
            // L'icône est le seul fichier .jpg nommé par son empreinte (40 caractères).
            return Directory.Exists(cache)
                ? Directory.EnumerateFiles(cache, "*.jpg").FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Length == 40)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool IsForeground(IntPtr window) => window != IntPtr.Zero && GetForegroundWindow() == window;

    /// <summary>Met une fenêtre devant les autres (après un clic ou un raccourci du joueur).</summary>
    public static void BringToFront(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        if (IsIconic(window)) ShowWindow(window, 9 /* SW_RESTORE */);
        SetForegroundWindow(window);
    }

    /// <summary>Intérieur de la fenêtre du jeu, en pixels ; null si elle est réduite ou invisible.</summary>
    public static ScreenRect? ClientArea(IntPtr window)
    {
        if (!IsWindowVisible(window) || IsIconic(window) || !GetClientRect(window, out var r)) return null;
        var origin = new Point();
        if (!ClientToScreen(window, ref origin) || r.Right <= r.Left || r.Bottom <= r.Top) return null;
        return new ScreenRect(origin.X, origin.Y, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>
    /// Une autre application passe-t-elle devant le jeu à l'endroit <paramref name="spot"/> ? Les fenêtres « toujours devant »
    /// (barre des tâches, superpositions), invisibles ou traversées par la souris ne comptent pas.
    /// </summary>
    public static bool IsCovered(IntPtr window, int gameProcessId, ScreenRect spot)
    {
        var above = GetWindow(window, 3 /* GW_HWNDPREV */);
        for (var i = 0; above != IntPtr.Zero && i < 500; i++, above = GetWindow(above, 3))
        {
            if (!IsWindowVisible(above) || IsIconic(above)) continue;
            var style = GetWindowLongPtr(above, -20 /* GWL_EXSTYLE */).ToInt64();
            if ((style & (0x8 /* TOPMOST */ | 0x20 /* TRANSPARENT */)) != 0) continue;
            GetWindowThreadProcessId(above, out var pid);
            if (pid == gameProcessId) continue;
            if (DwmGetWindowAttribute(above, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (!GetWindowRect(above, out var r)) continue;
            if (r.Left < spot.X + spot.Width && r.Right > spot.X && r.Top < spot.Y + spot.Height && r.Bottom > spot.Y) return true;
        }
        return false;
    }

    /// <summary>
    /// La fenêtre active, si ce n'est pas le jeu, occupe-t-elle l'endroit <paramref name="spot"/> ? Vrai dès le changement
    /// d'application, avant même que Windows ait fini de ranger les fenêtres. Null : Windows est entre deux fenêtres.
    /// </summary>
    public static bool? ForegroundCovers(int gameProcessId, ScreenRect spot)
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return null;
        GetWindowThreadProcessId(front, out var pid);
        if (pid == gameProcessId) return false;
        // Le bureau s'étend sur tous les écrans sans rien recouvrir.
        var name = new System.Text.StringBuilder(32);
        GetClassName(front, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" || !GetWindowRect(front, out var r)) return false;
        return r.Left < spot.X + spot.Width && r.Right > spot.X && r.Top < spot.Y + spot.Height && r.Bottom > spot.Y;
    }

    public static (int X, int Y) Cursor()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    /// <summary>La fenêtre ne prend jamais le clavier et n'apparaît pas dans Alt+Tab : le jeu reste actif pendant qu'on déplace le logo.</summary>
    public static void MakeFloating(IntPtr window)
    {
        var style = GetWindowLongPtr(window, -20).ToInt64();
        SetWindowLongPtr(window, -20, new IntPtr(style | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */));
    }

    /// <summary>Comme <see cref="MakeFloating"/>, et la fenêtre laisse passer tous les clics à ce qui est dessous.</summary>
    public static void MakeClickThrough(IntPtr window)
    {
        var style = GetWindowLongPtr(window, -20).ToInt64();
        SetWindowLongPtr(window, -20, new IntPtr(style | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */ | 0x20 /* TRANSPARENT */ | 0x80000 /* LAYERED */));
    }

    /// <summary>
    /// Perce la fenêtre (de <paramref name="width"/> × <paramref name="height"/> pixels) aux pixels où <paramref name="holes"/> vaut 1 :
    /// le jeu s'y voit et reçoit les clics. Sans aucun trou, la fenêtre redevient entière.
    /// </summary>
    public static void SetHoles(IntPtr window, int width, int height, byte[] holes, bool any)
    {
        if (!any) { SetWindowRgn(window, IntPtr.Zero, true); return; }
        var shape = CreateRectRgn(0, 0, width, height);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (holes[y * width + x] == 0) continue;
                var from = x;
                while (x + 1 < width && holes[y * width + x + 1] != 0) x++;
                var run = CreateRectRgn(from, y, x + 1, y + 1);
                CombineRgn(shape, shape, run, 4 /* RGN_DIFF */);
                DeleteObject(run);
            }
        if (SetWindowRgn(window, shape, true) == 0) DeleteObject(shape);
    }

    /// <summary>La fenêtre apparaît et disparaît d'un coup, sans le fondu de Windows.</summary>
    public static void DisableTransitions(IntPtr window)
    {
        var on = 1;
        DwmSetWindowAttribute(window, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, ref on, sizeof(int));
    }

    /// <summary>Découpe une fenêtre carrée : seuls les pixels pour lesquels <paramref name="solid"/> est vrai existent encore.</summary>
    public static void SetShape(IntPtr window, int side, Func<int, int, bool> solid)
    {
        var shape = CreateRectRgn(0, 0, 0, 0);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                if (!solid(x, y)) continue;
                var from = x;
                while (x + 1 < side && solid(x + 1, y)) x++;
                var run = CreateRectRgn(from, y, x + 1, y + 1);
                CombineRgn(shape, shape, run, 2 /* RGN_OR */);
                DeleteObject(run);
            }
        if (SetWindowRgn(window, shape, true) == 0) DeleteObject(shape);   // sinon Windows garde la forme
    }

    public delegate void WinEvent(IntPtr hook, uint type, IntPtr window, int idObject, int idChild, uint thread, uint time);

    /// <summary>Appelle <paramref name="changed"/> dès qu'une autre fenêtre passe devant. Le délégué doit être gardé par l'appelant.</summary>
    public static IntPtr WatchForeground(WinEvent changed) =>
        SetWinEventHook(3 /* EVENT_SYSTEM_FOREGROUND */, 3, IntPtr.Zero, changed, 0, 0, 0 /* OUTOFCONTEXT */);

    public const uint MoveStart = 0x000A, MoveEnd = 0x000B, MinimizeStart = 0x0016;

    /// <summary>Appelle <paramref name="changed"/> dès qu'une fenêtre commence à se réduire.</summary>
    public static IntPtr WatchMinimize(WinEvent changed) =>
        SetWinEventHook(MinimizeStart, MinimizeStart, IntPtr.Zero, changed, 0, 0, 0 /* OUTOFCONTEXT */);

    /// <summary>Appelle <paramref name="changed"/> quand une fenêtre est saisie pour être déplacée ou étirée, puis quand elle est lâchée.</summary>
    public static IntPtr WatchMoves(WinEvent changed) => SetWinEventHook(MoveStart, MoveEnd, IntPtr.Zero, changed, 0, 0, 0 /* OUTOFCONTEXT */);

    public static void Unwatch(IntPtr hook) => UnhookWinEvent(hook);

    public static bool Register(IntPtr window, int id, HotKey key) =>
        RegisterHotKey(window, id, (key.Alt ? 1u : 0) | (key.Ctrl ? 2u : 0) | (key.Shift ? 4u : 0) | 0x4000 /* NOREPEAT */, (uint)key.VirtualKey);

    public static void Unregister(IntPtr window, int id) => UnregisterHotKey(window, id);

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr result, IntPtr first, IntPtr second, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
