using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

internal static class ScrcpyWindow
{
    public const int HotKeyMessage = 0x0312;
    public const int MarkF6 = 100;
    public const int MarkAlternate = 101;
    private const uint NoRepeat = 0x4000;
    private const uint Control = 0x0002;
    private const uint Shift = 0x0004;
    private const uint KeyF6 = 0x75;
    private const uint KeyM = 0x4D;
    private const uint RootWindow = 2;

    public static void EnableDpiAwareness()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
    }

    public static bool StartMarkHotKey(IntPtr owner, int id) =>
        id == MarkF6 ? RegisterHotKey(owner, id, NoRepeat, KeyF6)
            : RegisterHotKey(owner, id, NoRepeat | Control | Shift, KeyM);

    public static void StopMarkHotKey(IntPtr owner, int id) => UnregisterHotKey(owner, id);

    public static bool TryReadCursor(out IntPtr window, out Point clientPoint, out Size clientSize, out string error)
    {
        window = GetForegroundWindow();
        clientPoint = Point.Empty;
        clientSize = Size.Empty;
        error = "Chọn cửa sổ scrcpy rồi bấm lại phím ghi.";
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var processId) == 0)
            return false;

        try
        {
            using (var process = Process.GetProcessById((int)processId))
            {
                if (!process.ProcessName.Equals("scrcpy", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }

        error = "Đặt chuột trong hình game rồi bấm lại phím ghi.";
        if (!GetCursorPos(out var cursor) || GetAncestor(WindowFromPoint(cursor), RootWindow) != window ||
            !GetClientRect(window, out var rect))
            return false;
        var origin = new NativePoint();
        if (!ClientToScreen(window, ref origin))
            return false;

        clientSize = new Size(rect.Right - rect.Left, rect.Bottom - rect.Top);
        clientPoint = new Point(cursor.X - origin.X, cursor.Y - origin.Y);
        return new Rectangle(Point.Empty, clientSize).Contains(clientPoint);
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
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
}
