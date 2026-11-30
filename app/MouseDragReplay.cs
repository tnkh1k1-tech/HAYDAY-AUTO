using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class MouseDragReplay
{
    private const uint Move = 0x0001;
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint VirtualDesktop = 0x4000;
    private const uint Absolute = 0x8000;
    private static readonly int InputSize = Marshal.SizeOf<Input>();

    public static bool TryClick(IntPtr window, Rectangle image, Point point, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var desktop = SystemInformation.VirtualScreen;
        if ((Control.MouseButtons & MouseButtons.Left) != 0 || !image.Contains(point) || !desktop.Contains(point) ||
            !ScrcpyWindow.TryClientBounds(window, out var client) || !client.Contains(image) ||
            !ScrcpyWindow.CanSendMouse(window, client, point))
            return false;

        var packet = new[] {
            new Input { Mouse = MoveTo(point, desktop) },
            new Input { Mouse = new MouseInput { Flags = LeftDown } },
            new Input { Mouse = new MouseInput { Flags = LeftUp } }
        };
        var sent = SendInputBatch((uint)packet.Length, packet, InputSize);
        if (sent == 0) return false;
        if (sent == packet.Length) return true;
        if (sent == 2) Send(new MouseInput { Flags = LeftUp });
        throw new InvalidOperationException("Windows chỉ gửi được một phần cú bấm. Hãy kiểm tra quầy trong scrcpy.");
    }

    public static async Task Play(IntPtr window, Size phoneSize, RecordedStep step, CancellationToken token)
    {
        if (!ScrcpyWindow.TryClientBounds(window, out var client) ||
            (client.Width > client.Height) != (phoneSize.Width > phoneSize.Height))
            throw new InvalidOperationException("Hãy giữ cửa sổ scrcpy cùng hướng với lúc ghi.");

        var image = ScreenCoordinates.Fit(client.Size, phoneSize);
        image.Offset(client.Location);
        var desktop = SystemInformation.VirtualScreen;
        var start = ScreenCoordinates.ToDesktop(step.Start, image, phoneSize);
        var pause = Math.Max(12, step.DurationMilliseconds / (step.Path.Length - 1));
        var mouseHeld = false;
        try
        {
            token.ThrowIfCancellationRequested();
            CheckTarget(window, client, desktop, start);
            Send(MoveTo(start, desktop));
            CheckTarget(window, client, desktop, start);
            Send(new MouseInput { Flags = LeftDown });
            mouseHeld = true;

            for (var i = 1; i < step.Path.Length; i++)
            {
                await Task.Delay(pause, token);
                var point = ScreenCoordinates.ToDesktop(step.Path[i], image, phoneSize);
                CheckTarget(window, client, desktop, point);
                Send(MoveTo(point, desktop));
            }
        }
        finally
        {
            if (mouseHeld) Send(new MouseInput { Flags = LeftUp });
        }
    }

    private static void CheckTarget(IntPtr window, Rectangle client, Rectangle desktop, Point point)
    {
        if (!desktop.Contains(point) || !ScrcpyWindow.CanSendMouse(window, client, point))
            throw new InvalidOperationException("Đã dừng kéo vì cửa sổ scrcpy bị che, mất tiêu điểm hoặc đổi kích thước.");
    }

    private static MouseInput MoveTo(Point point, Rectangle desktop) => new MouseInput {
        X = (int)((2L * (point.X - desktop.Left) + 1) * 65536 / (2L * desktop.Width)),
        Y = (int)((2L * (point.Y - desktop.Top) + 1) * 65536 / (2L * desktop.Height)),
        Flags = Move | VirtualDesktop | Absolute
    };

    private static void Send(MouseInput input)
    {
        var packet = new Input { Mouse = input };
        if (SendInput(1, ref packet, InputSize) != 1)
            throw new InvalidOperationException("Windows chưa gửi được thao tác chuột tới scrcpy.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, ref Input inputs, int size);

    [DllImport("user32.dll", EntryPoint = "SendInput")]
    private static extern uint SendInputBatch(uint count, [In] Input[] inputs, int size);
}
