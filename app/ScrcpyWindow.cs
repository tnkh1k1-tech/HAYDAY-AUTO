using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

internal static class ScrcpyWindow
{
    public const int HotKeyMessage = 0x0312;
    public const int MarkF6 = 100;
    public const int MarkAlternate = 101;
    public const int ToggleRecording = 102;
    private const uint Alt = 0x0001;
    private const uint NoRepeat = 0x4000;
    private const uint Control = 0x0002;
    private const uint Shift = 0x0004;
    private const uint KeyF6 = 0x75;
    private const uint KeyM = 0x4D;
    private const uint KeyR = 0x52;
    private const uint RootWindow = 2;
    private const uint PreviousWindow = 3;

    public static void EnableDpiAwareness()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
    }

    public static bool StartMarkHotKey(IntPtr owner, int id) =>
        id == MarkF6 ? RegisterHotKey(owner, id, NoRepeat, KeyF6)
            : RegisterHotKey(owner, id, NoRepeat | Control | Shift, KeyM);

    public static bool StartRecordingHotKey(IntPtr owner) =>
        RegisterHotKey(owner, ToggleRecording, NoRepeat | Control | Alt, KeyR);

    public static void StopHotKey(IntPtr owner, int id) => UnregisterHotKey(owner, id);

    public static bool IsScrcpyActive() => IsScrcpy(GetForegroundWindow());

    public static bool TryReadPoint(Point desktopPoint, out IntPtr window, out Point clientPoint, out Size clientSize)
    {
        var cursor = new NativePoint { X = desktopPoint.X, Y = desktopPoint.Y };
        window = GetAncestor(WindowFromPoint(cursor), RootWindow);
        clientPoint = Point.Empty;
        clientSize = Size.Empty;
        if (!IsScrcpy(window))
        {
            window = GetForegroundWindow();
            if (!IsScrcpy(window))
                return false;
        }

        if (!TryClientBounds(window, out var bounds))
            return false;

        clientSize = bounds.Size;
        clientPoint = new Point(cursor.X - bounds.X, cursor.Y - bounds.Y);
        return bounds.Contains(desktopPoint);
    }

    public static bool TryClientBounds(IntPtr window, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        var origin = new NativePoint();
        if (!GetClientRect(window, out var rect) || !ClientToScreen(window, ref origin))
            return false;
        bounds = new Rectangle(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return bounds.Width > 0 && bounds.Height > 0;
    }

    public static IntPtr FocusForReplay(IntPtr recordedWindow)
    {
        var window = GetForegroundWindow();
        if (IsScrcpy(window)) return window;
        window = IsScrcpy(recordedWindow) && IsWindowVisible(recordedWindow) ? recordedWindow : FindWindowForReplay();
        if (IsIconic(window)) ShowWindow(window, 9);
        if (GetForegroundWindow() != window && !SetForegroundWindow(window))
            throw new InvalidOperationException("Windows chưa đưa được scrcpy ra trước để chạy bước kéo.");
        return window;
    }

    private static IntPtr FindWindowForReplay()
    {
        var window = FindSingleVisibleWindow();
        if (window == IntPtr.Zero)
            throw new InvalidOperationException("Hãy mở một cửa sổ scrcpy để phát lại thao tác kéo.");
        return window;
    }

    public static IntPtr FindSaleWindow()
    {
        var window = FindSingleVisibleWindow();
        return window != IntPtr.Zero && !IsIconic(window) ? window : IntPtr.Zero;
    }

    public static bool TryFocusWindow(IntPtr window) => IsScrcpy(window) && !IsIconic(window) &&
        (GetForegroundWindow() == window || SetForegroundWindow(window));

    public static string CaptureBlockReason(IntPtr window, Rectangle imageBounds)
    {
        if (!IsWindowVisible(window) || IsIconic(window)) return "scrcpy đang ẩn hoặc thu nhỏ";
        if (DwmGetWindowAttribute(window, 14, out var hidden, sizeof(int)) == 0 && hidden != 0)
            return "scrcpy đang ở màn hình nền khác hoặc bị Windows ẩn";
        if (!TryClientBounds(window, out var client) || !client.Contains(imageBounds))
            return "khung scrcpy đã đổi vị trí hoặc kích thước";

        // Reading requires unobstructed pixels. Only mouse input requires foreground focus.
        for (var above = GetWindow(window, PreviousWindow); above != IntPtr.Zero; above = GetWindow(above, PreviousWindow))
        {
            if (!IsWindowVisible(above) || IsIconic(above) || !GetWindowRect(above, out var bounds)) continue;
            if (!imageBounds.IntersectsWith(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom))) continue;
            if (DwmGetWindowAttribute(above, 14, out var cloaked, sizeof(int)) != 0 || cloaked == 0)
                return "scrcpy đang bị cửa sổ khác che";
        }
        return null;
    }

    private static IntPtr FindSingleVisibleWindow()
    {
        var candidates = new List<IntPtr>();
        foreach (var process in Process.GetProcessesByName("scrcpy"))
        {
            using (process)
            {
                var window = process.MainWindowHandle;
                if (window != IntPtr.Zero && IsWindowVisible(window))
                    candidates.Add(window);
            }
        }
        return candidates.Count == 1 ? candidates[0] : IntPtr.Zero;
    }

    public static bool CanSendMouse(IntPtr window, Rectangle client, Point target)
    {
        var point = new NativePoint { X = target.X, Y = target.Y };
        return GetForegroundWindow() == window && TryClientBounds(window, out var current) &&
            current == client && client.Contains(target) && GetAncestor(WindowFromPoint(point), RootWindow) == window;
    }

    private static bool IsScrcpy(IntPtr window)
    {
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var processId) == 0)
            return false;
        try
        {
            using (var process = Process.GetProcessById((int)processId))
                return process.ProcessName.Equals("scrcpy", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
}
