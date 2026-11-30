using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal static class FarmViewAlignment
{
    public static Point? FindOffset(FarmFrame before, FarmFrame after, Rectangle[] field, CancellationToken token,
        bool wideSearch = false)
    {
        if (before.Size != after.Size) return null;
        var width = before.Size.Width;
        var height = before.Size.Height;
        var area = Rectangle.FromLTRB(width * 13 / 100, height * 8 / 100,
            Math.Min(width - 2, width * 89 / 100), Math.Min(height - 2, height * 88 / 100));
        var landmarks = new List<Point>();
        for (var y = area.Top; y < area.Bottom; y += 3)
        for (var x = area.Left; x < area.Right; x += 3)
        {
            if (field.Any(box => box.Contains(x, y))) continue;
            var pixel = (y * width + x) * 3;
            var r = before.Pixels[pixel];
            var g = before.Pixels[pixel + 1];
            var b = before.Pixels[pixel + 2];
            var tractorRed = r > 120 && r > g * 1.65 && r > b * 1.5;
            if (!tractorRed && !FarmVision.IsGold(before.Pixels, pixel)) continue;
            if (Difference(before.Pixels, pixel, before.Pixels, pixel + 6) >= 28 ||
                Difference(before.Pixels, pixel, before.Pixels, pixel + width * 6) >= 28)
                landmarks.Add(new Point(x, y));
        }
        if (landmarks.Count < 30)
            return FarmVision.SameView(before, after, field) ? Point.Empty : (Point?)null;

        var maxX = wideSearch ? 96 : 64;
        var maxY = wideSearch ? 96 : 36;
        var pixels = landmarks.ToArray();
        var margin = Math.Max(4, pixels.Length / 18);
        var scores = new int[2 * maxY + 1, 2 * maxX + 1];
        var best = Point.Empty;
        var bestScore = CountMatches(0, 0, 0);
        scores[maxY, maxX] = bestScore;

        int CountMatches(int dx, int dy, int cutoff)
        {
            var matches = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                // A rejected candidate cannot beat the best score or make the result ambiguous.
                if (matches + pixels.Length - i < cutoff) return -1;
                var point = pixels[i];
                var x = point.X + dx;
                var y = point.Y + dy;
                if (x < 0 || x >= width || y < 0 || y >= height) continue;
                var origin = (point.Y * width + point.X) * 3;
                var target = (y * width + x) * 3;
                if (Difference(before.Pixels, origin, after.Pixels, target) < 78) matches++;
            }
            return matches;
        }

        for (var dy = -maxY; dy <= maxY; dy++)
        {
            token.ThrowIfCancellationRequested();
            for (var dx = -maxX; dx <= maxX; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var matches = CountMatches(dx, dy, bestScore - margin + 1);
                scores[dy + maxY, dx + maxX] = matches;
                if (matches < bestScore || (matches == bestScore && Math.Abs(dx) + Math.Abs(dy) >= Math.Abs(best.X) + Math.Abs(best.Y)))
                    continue;
                bestScore = matches;
                best = new Point(dx, dy);
            }
        }

        if (bestScore * 100 < pixels.Length * 52) return null;
        for (var dy = -maxY; dy <= maxY; dy++)
        for (var dx = -maxX; dx <= maxX; dx++)
        {
            if (Math.Abs(dx - best.X) <= 3 && Math.Abs(dy - best.Y) <= 3) continue;
            if (bestScore - scores[dy + maxY, dx + maxX] < margin) return null;
        }
        return best;
    }

    public static Point Move(Point point, Point offset) => new Point(point.X + offset.X, point.Y + offset.Y);

    public static Rectangle VisibleInReference(Rectangle bounds, Point offset)
    {
        var visible = bounds;
        visible.Offset(-offset.X, -offset.Y);
        return Rectangle.Intersect(bounds, visible);
    }

    public static Rectangle[] MoveAreas(Rectangle[] areas, Point offset, Rectangle bounds)
    {
        return areas.Select(area =>
        {
            area.Offset(offset);
            return Rectangle.Intersect(bounds, area);
        }).Where(area => area.Width > 0 && area.Height > 0).ToArray();
    }

    public static FarmFrame MoveFrame(FarmFrame frame, Point offset)
    {
        if (offset.IsEmpty) return frame;
        var shifted = frame.Bounds;
        shifted.Offset(offset);
        var copyArea = Rectangle.Intersect(frame.Bounds, shifted);
        var result = new byte[frame.Pixels.Length];
        var stride = frame.Size.Width * 3;
        for (var y = copyArea.Top; y < copyArea.Bottom; y++)
            Buffer.BlockCopy(frame.Pixels, (y - offset.Y) * stride + (copyArea.Left - offset.X) * 3,
                result, y * stride + copyArea.Left * 3, copyArea.Width * 3);
        return new FarmFrame(frame.Size, result);
    }

    private static int Difference(byte[] first, int a, byte[] second, int b) =>
        Math.Abs(first[a] - second[b]) + Math.Abs(first[a + 1] - second[b + 1]) + Math.Abs(first[a + 2] - second[b + 2]);
}
