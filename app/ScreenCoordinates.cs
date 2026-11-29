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
}
