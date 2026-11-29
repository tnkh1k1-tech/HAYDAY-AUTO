using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class MouseClickCapture : IDisposable
{
    public const int RawInputMessage = 0x00FF;
    private const int LowLevelMouse = 14;
    private const int MouseMove = 0x0200;
    private const int LeftButtonDown = 0x0201;
    private const int LeftButtonUp = 0x0202;
    private const int RightButtonDown = 0x0204;
    private const int RightButtonUp = 0x0205;
    private const int PrimaryMouseButton = 0x01;
    private const int SecondaryMouseButton = 0x02;
    private const uint ReadInput = 0x10000003;
    private const uint ReceiveInBackground = 0x00000100;
    private const uint RemoveDevice = 0x00000001;
    private const uint MouseType = 0;
    private const int RawLeftDown = 0x0001;
    private const int RawLeftUp = 0x0002;
    private const int RawRightDown = 0x0004;
    private const int RawRightUp = 0x0008;
    private static readonly uint DeviceSize = (uint)Marshal.SizeOf<RawDevice>();
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<RawHeader>();
    private static readonly uint PacketSize = (uint)Marshal.SizeOf<RawPacket>();
    private readonly Control dispatcher;
    private readonly Action<RecordedStep> onGesture;
    private readonly HookProc callback;
    private readonly MouseButtonState state = new MouseButtonState();
    private readonly MouseStroke stroke = new MouseStroke(SystemInformation.DragSize);
    private readonly Timer poll;
    private readonly int button;
    private readonly bool swapped;
    private readonly bool rawRegistered;
    private bool wasDown;
    private IntPtr hook;
    private bool disposed;

    public MouseClickCapture(Control dispatcher, Action<RecordedStep> onGesture)
    {
        this.dispatcher = dispatcher;
        this.onGesture = onGesture;
        swapped = SystemInformation.MouseButtonsSwapped;
        button = swapped ? SecondaryMouseButton : PrimaryMouseButton;
        wasDown = IsButtonDown();
        rawRegistered = RegisterMouse(dispatcher.Handle, ReceiveInBackground);
        callback = HandleMouse;
        hook = SetWindowsHookEx(LowLevelMouse, callback, GetModuleHandle(null), 0);
        poll = new Timer { Interval = 12 };
        poll.Tick += (sender, args) => PollMouse();
        poll.Start();
    }

    public void ReadRawMouse(IntPtr handle)
    {
        if (!rawRegistered || disposed)
            return;

        var input = new RawPacket();
        var size = PacketSize;
        if (GetRawInputData(handle, ReadInput, ref input, ref size, HeaderSize) != PacketSize ||
            input.Header.Type != MouseType)
            return;

        var flags = input.Mouse.ButtonFlags;
        if ((flags & (swapped ? RawRightDown : RawLeftDown)) != 0)
            Begin(Cursor.Position, GetMessageTime(), MouseInputSource.Raw);
        if ((flags & (swapped ? RawRightUp : RawLeftUp)) != 0)
            End(Cursor.Position, GetMessageTime());
    }

    private IntPtr HandleMouse(int code, IntPtr message, IntPtr data)
    {
        var kind = message.ToInt32();
        var down = kind == (swapped ? RightButtonDown : LeftButtonDown);
        var up = kind == (swapped ? RightButtonUp : LeftButtonUp);
        if (code >= 0 && (down || up || (kind == MouseMove && stroke.IsDown)))
        {
            var input = Marshal.PtrToStructure<MouseInput>(data);
            var position = new Point(input.X, input.Y);
            if (down) Begin(position, input.Time, MouseInputSource.Hook);
            else if (up) End(position, input.Time);
            else stroke.Move(position, input.Time);
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private bool IsButtonDown() => GetAsyncKeyState(button) < 0;

    private void PollMouse()
    {
        var down = IsButtonDown();
        if (down)
        {
            if (!wasDown) Begin(Cursor.Position, Environment.TickCount, MouseInputSource.Poll);
            stroke.Move(Cursor.Position, Environment.TickCount);
        }
        else if (wasDown)
        {
            End(Cursor.Position, Environment.TickCount);
        }
        wasDown = down;
    }

    private void Begin(Point point, int time, MouseInputSource source)
    {
        if (!disposed && state.TryAccept(point, time, source))
            stroke.Begin(point, time);
    }

    private void End(Point point, int time)
    {
        if (disposed || !dispatcher.IsHandleCreated)
            return;
        var gesture = stroke.End(point, time);
        if (gesture == null) return;
        // Leave window lookup and coordinate conversion to the regular UI message loop.
        dispatcher.BeginInvoke(new Action(() => {
            if (!disposed) onGesture(gesture);
        }));
    }

    public void Dispose()
    {
        disposed = true;
        poll.Dispose();
        if (rawRegistered)
            RegisterMouse(IntPtr.Zero, RemoveDevice);
        if (hook != IntPtr.Zero)
            UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    private static bool RegisterMouse(IntPtr handle, uint flags)
    {
        var mouse = new RawDevice { UsagePage = 1, Usage = 2, Flags = flags, Target = handle };
        return RegisterRawInputDevices(ref mouse, 1, DeviceSize);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawHeader
    {
        public uint Type, Size;
        public IntPtr Device, Parameters;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct RawMouse
    {
        [FieldOffset(4)] public ushort ButtonFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawPacket
    {
        public RawHeader Header;
        public RawMouse Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y, MouseData, Flags, Time;
        public IntPtr ExtraInfo;
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int button);

    [DllImport("user32.dll")]
    private static extern int GetMessageTime();

    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(ref RawDevice device, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr handle, uint command, ref RawPacket data, ref uint size, uint headerSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string moduleName);
}
