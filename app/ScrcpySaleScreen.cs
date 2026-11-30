using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal sealed class ScrcpySaleScreen
{
    private readonly IntPtr window;
    private readonly Rectangle imageBounds;
    public Size PhoneSize { get; }
    public IntPtr Window => window;

    private ScrcpySaleScreen(IntPtr window, Rectangle imageBounds, Size phoneSize)
    {
        this.window = window;
        this.imageBounds = imageBounds;
        PhoneSize = phoneSize;
    }

    public static ScrcpySaleScreen TryBind(IntPtr window, Bitmap reference, out string reason)
    {
        reason = "không đọc được vị trí cửa sổ scrcpy";
        if (window == IntPtr.Zero || !ScrcpyWindow.TryClientBounds(window, out var client)) return null;
        var bounds = ScreenCoordinates.Fit(client.Size, reference.Size);
        reason = "khung scrcpy quá nhỏ";
        if (bounds.Width < 640 || bounds.Height < 280) return null;
        bounds.Offset(client.Location);
        reason = "khung scrcpy nằm ngoài màn hình hoặc ngang qua hai màn hình";
        if (!Screen.FromRectangle(bounds).Bounds.Contains(bounds)) return null;

        var source = new ScrcpySaleScreen(window, bounds, reference.Size);
        using (var frame = source.TryCapture(out reason))
        {
            if (frame == null) return null;
            if (ScreenCoordinates.FramesMatch(Sample(reference), Sample(frame))) return source;
            reason = "ảnh scrcpy chưa khớp với ảnh điện thoại từ ADB";
            return null;
        }
    }

    public Bitmap TryCapture(out string reason)
    {
        reason = null;
        Bitmap frame = null;
        try
        {
            reason = GetCaptureBlockReason();
            if (reason != null) return null;
            frame = new Bitmap(imageBounds.Width, imageBounds.Height, PixelFormat.Format32bppRgb);
            using (var graphics = Graphics.FromImage(frame))
                graphics.CopyFromScreen(imageBounds.Location, Point.Empty, imageBounds.Size);
            reason = GetCaptureBlockReason();
            if (reason != null) return null;
            if (IsDark(frame))
            {
                reason = "ảnh scrcpy quá tối";
                return null;
            }

            var captured = frame;
            frame = null;
            return captured;
        }
        catch (Exception error) when (error is ExternalException || error is ArgumentException)
        {
            reason = "Windows không chụp được khung scrcpy · " + error.GetType().Name;
            return null;
        }
        finally { frame?.Dispose(); }
    }

    public bool HasCurrentBounds()
    {
        if (!ScrcpyWindow.TryClientBounds(window, out var client)) return false;
        var current = ScreenCoordinates.Fit(client.Size, PhoneSize);
        current.Offset(client.Location);
        return current == imageBounds;
    }

    public bool TryClick(Point phonePoint, CancellationToken token) =>
        new Rectangle(Point.Empty, PhoneSize).Contains(phonePoint) && HasCurrentBounds() &&
        MouseDragReplay.TryClick(window, imageBounds, ScreenCoordinates.ToDesktop(phonePoint, imageBounds, PhoneSize), token);

    private string GetCaptureBlockReason() =>
        ScrcpyWindow.CaptureBlockReason(window, imageBounds) ??
        (HasCurrentBounds() ? null : "khung scrcpy đã đổi vị trí hoặc kích thước");

    private static bool IsDark(Bitmap frame)
    {
        for (var y = 1; y < 6; y++)
        for (var x = 1; x < 8; x++)
        {
            var pixel = frame.GetPixel(x * frame.Width / 8, y * frame.Height / 6);
            if (pixel.R + pixel.G + pixel.B >= 90) return false;
        }
        return true;
    }

    public static Color[] Sample(Bitmap frame)
    {
        using (var small = new Bitmap(ScreenCoordinates.FrameSampleWidth, ScreenCoordinates.FrameSampleHeight))
        {
            DrawResized(frame, small);
            var colors = new Color[small.Width * small.Height];
            for (var y = 0; y < small.Height; y++)
            for (var x = 0; x < small.Width; x++) colors[y * small.Width + x] = small.GetPixel(x, y);
            return colors;
        }
    }

    private static void DrawResized(Bitmap source, Bitmap target)
    {
        using (var graphics = Graphics.FromImage(target))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(source, new Rectangle(Point.Empty, target.Size));
        }
    }
}
