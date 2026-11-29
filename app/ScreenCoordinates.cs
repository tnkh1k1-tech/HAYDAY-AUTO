using System;
using System.Drawing;

internal static class ScreenCoordinates
{
    public static Rectangle Fit(Size viewport, Size image)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0 || image.Width <= 0 || image.Height <= 0)
            return Rectangle.Empty;
        var scale = Math.Min((double)viewport.Width / image.Width, (double)viewport.Height / image.Height);
        var width = Math.Max(1, (int)Math.Floor(image.Width * scale));
        var height = Math.Max(1, (int)Math.Floor(image.Height * scale));
        return new Rectangle((viewport.Width - width) / 2, (viewport.Height - height) / 2, width, height);
    }

    public static Point? FromScrcpy(Point cursor, Size window, Size image)
    {
        if ((window.Width > window.Height) != (image.Width > image.Height))
            return null;
        return ToPhone(cursor, Fit(window, image), image);
    }

    public static Point? ToPhone(Point cursor, Rectangle imageBounds, Size image)
    {
        if (imageBounds.IsEmpty || !imageBounds.Contains(cursor))
            return null;
        return new Point((int)((long)(cursor.X - imageBounds.X) * image.Width / imageBounds.Width),
                         (int)((long)(cursor.Y - imageBounds.Y) * image.Height / imageBounds.Height));
    }

    public static Point ToDesktop(Point point, Rectangle imageBounds, Size image) =>
        new Point(imageBounds.Left + (int)((2L * point.X + 1) * imageBounds.Width / (2L * image.Width)),
                  imageBounds.Top + (int)((2L * point.Y + 1) * imageBounds.Height / (2L * image.Height)));

    public static bool FramesMatch(Color[] reference, Color[] window)
    {
        if (reference.Length == 0 || reference.Length != window.Length) return false;
        var distance = 0;
        var similar = 0;
        var min = 765;
        var max = 0;
        for (var i = 0; i < reference.Length; i++)
        {
            var a = reference[i];
            var b = window[i];
            var difference = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
            distance += difference;
            if (difference <= 78) similar++;
            var brightness = a.R + a.G + a.B;
            min = Math.Min(min, brightness);
            max = Math.Max(max, brightness);
        }
        return max - min >= 150 && similar * 100 >= reference.Length * 86 && distance <= reference.Length * 42;
    }
}
