using System;
using System.ComponentModel;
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

    private ScrcpySaleScreen(IntPtr window, Rectangle imageBounds, Size phoneSize)
    {
        this.window = window;
        this.imageBounds = imageBounds;
        PhoneSize = phoneSize;
    }

    public static ScrcpySaleScreen TryBind(IntPtr window, Bitmap reference)
    {
        if (window == IntPtr.Zero || !ScrcpyWindow.TryClientBounds(window, out var client)) return null;
        var bounds = ScreenCoordinates.Fit(client.Size, reference.Size);
        if (bounds.Width < 640 || bounds.Height < 280) return null;
        bounds.Offset(client.Location);
        if (!Screen.FromRectangle(bounds).Bounds.Contains(bounds)) return null;

        var source = new ScrcpySaleScreen(window, bounds, reference.Size);
        using (var frame = source.TryCapture())
            return frame != null && ScreenCoordinates.FramesMatch(Sample(reference), Sample(frame)) ? source : null;
    }

    public Bitmap TryCapture()
    {
        try
        {
            if (!StillVisible()) return null;
            using (var pixels = new Bitmap(imageBounds.Width, imageBounds.Height, PixelFormat.Format32bppRgb))
            {
                using (var graphics = Graphics.FromImage(pixels))
                    graphics.CopyFromScreen(imageBounds.Location, Point.Empty, imageBounds.Size);
                if (!StillVisible() || IsDark(pixels)) return null;

                var frame = new Bitmap(PhoneSize.Width, PhoneSize.Height, PixelFormat.Format32bppArgb);
                try
                {
                    DrawResized(pixels, frame);
                    return frame;
                }
                catch
                {
                    frame.Dispose();
                    throw;
                }
            }
        }
        catch (Win32Exception) { return null; }
        catch (ExternalException) { return null; }
        catch (ArgumentException) { return null; }
    }

    public bool TryClick(Point phonePoint, Size expectedSize, CancellationToken token) =>
        expectedSize == PhoneSize && new Rectangle(Point.Empty, PhoneSize).Contains(phonePoint) && StillVisible() &&
        MouseDragReplay.TryClick(window, ScreenCoordinates.ToDesktop(phonePoint, imageBounds, PhoneSize), token);

    private bool StillVisible()
    {
        if (!ScrcpyWindow.TryClientBounds(window, out var client)) return false;
        var current = ScreenCoordinates.Fit(client.Size, PhoneSize);
        current.Offset(client.Location);
        return current == imageBounds && ScrcpyWindow.IsUncovered(window, imageBounds);
    }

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

    private static Color[] Sample(Bitmap frame)
    {
        using (var small = new Bitmap(24, 14))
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
