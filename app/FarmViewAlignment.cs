using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal static class FarmViewAlignment
{
    public static bool IsAtAnchor(Point? offset) =>
        offset.HasValue && Math.Abs(offset.Value.X) <= 2 && Math.Abs(offset.Value.Y) <= 2;

    public static bool TryGetRestoreSwipe(FarmFrame frame, Point offset, out Point start, out Point end)
    {
        start = end = Point.Empty;
        if (IsAtAnchor(offset)) return false;
        var width = frame.Size.Width;
        var height = frame.Size.Height;
        var drag = new Point(Math.Max(-72, Math.Min(72, -offset.X)), Math.Max(-56, Math.Min(56, -offset.Y)));
        var swipeArea = Rectangle.FromLTRB(width * 15 / 100, height * 13 / 100, width * 88 / 100, height * 83 / 100);
        var startingArea = Rectangle.FromLTRB(swipeArea.Left + 8, swipeArea.Top + 8, width * 47 / 100, height * 78 / 100);
        Point? grassStart = null;
        for (var y = startingArea.Top; y < startingArea.Bottom; y += 8)
        for (var x = startingArea.Left; x < startingArea.Right; x += 8)
        {
            var point = new Point(x, y);
            if (!swipeArea.Contains(Move(point, drag))) continue;
            if (HasMatchingGround(frame, point, water: true))
            {
                start = point;
                end = Move(start, drag);
                return true;
            }
            if (!grassStart.HasValue && HasMatchingGround(frame, point, water: false))
                grassStart = point;
        }
        if (!grassStart.HasValue) return false;
        start = grassStart.Value;
        end = Move(start, drag);
        return true;
    }

    private static bool HasMatchingGround(FarmFrame frame, Point center, bool water)
    {
        var width = frame.Size.Width;
        for (var y = center.Y - 8; y <= center.Y + 8; y += 4)
        for (var x = center.X - 8; x <= center.X + 8; x += 4)
        {
            var index = (y * width + x) * 3;
            var r = frame.Pixels[index];
            var g = frame.Pixels[index + 1];
            var b = frame.Pixels[index + 2];
            if (water ? (g < 55 || g - r < 20 || b - g < 8 || b > 228) :
                (g < 110 || g - r < 14 || g - b < 53)) return false;
        }
        return true;
    }

    public static Point? FindOffset(FarmFrame before, FarmFrame after, Rectangle[] field, CancellationToken token,
        bool wideSearch = false, bool tractorsOnly = false)
    {
        if (before.Size != after.Size) return null;
        var width = before.Size.Width;
        var height = before.Size.Height;
        var area = Rectangle.FromLTRB(width * 13 / 100, height * 8 / 100,
            Math.Min(width - 2, width * (tractorsOnly ? 70 : 89) / 100),
            Math.Min(height - 2, height * (tractorsOnly ? 62 : 88) / 100));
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
            if (!tractorRed && (tractorsOnly || !FarmVision.IsGold(before.Pixels, pixel))) continue;
            if (Difference(before.Pixels, pixel, before.Pixels, pixel + 6) >= 28 ||
                Difference(before.Pixels, pixel, before.Pixels, pixel + width * 6) >= 28)
                landmarks.Add(new Point(x, y));
        }
        if (landmarks.Count < 30)
            return !tractorsOnly && FarmVision.SameView(before, after, field) ? Point.Empty : (Point?)null;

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

    public static Point? FindBackgroundOffset(FarmFrame before, FarmFrame after, Rectangle[] excluded,
        CancellationToken token)
    {
        if (before.Size != after.Size) return null;
        var width = before.Size.Width;
        var height = before.Size.Height;
        if (width < 32 || height < 40) return null;
        var left = width * 12 / 100;
        var right = Math.Min(width - 5, width * 91 / 100);
        var top = height * 6 / 100;
        var bottom = Math.Min(height - 5, height * 88 / 100);
        var hudX = width * 77 / 100;
        var hudY = height * 25 / 100;
        var stride = width * 3;
        var reference = BlurBackground(before, token);
        var target = BlurBackground(after, token);
        var landmarks = new List<Point>();
        for (var y = top; y < bottom; y += 7)
        {
            token.ThrowIfCancellationRequested();
            for (var x = left; x < right; x += 7)
            {
                if ((x >= hudX && y < hudY) || excluded.Any(box => box.Contains(x, y))) continue;
                var pixel = y * stride + x * 3;
                if (Difference(reference, pixel, reference, pixel + 12) >= 48 ||
                    Difference(reference, pixel, reference, pixel + 4 * stride) >= 48)
                    landmarks.Add(new Point(x, y));
            }
        }
        if (landmarks.Count < 32) return null;

        var samples = landmarks.Select(point => (point.X, point.Y, Pixel: point.Y * stride + point.X * 3)).ToArray();
        // Judge what is still visible, while requiring enough matching details to disambiguate repeated scenery.
        int Score(Point offset, bool precise)
        {
            var seen = 0;
            var matches = 0;
            var matchLeft = right;
            var matchRight = left;
            var matchTop = bottom;
            var matchBottom = top;
            var maxError = precise ? 132 : 200;
            foreach (var sample in samples)
            {
                var x = sample.X + offset.X;
                var y = sample.Y + offset.Y;
                if (x < left || x >= right || y < top || y >= bottom || (x >= hudX && y < hudY)) continue;
                seen++;
                var p = sample.Pixel;
                var q = y * stride + x * 3;
                var error = Difference(reference, p, target, q) +
                    Difference(reference, p + 12, target, q + 12) +
                    Difference(reference, p + 4 * stride, target, q + 4 * stride);
                if (error >= maxError) continue;
                matches++;
                if (precise)
                {
                    matchLeft = Math.Min(matchLeft, x);
                    matchRight = Math.Max(matchRight, x);
                    matchTop = Math.Min(matchTop, y);
                    matchBottom = Math.Max(matchBottom, y);
                }
            }
            if (precise && (matchRight - matchLeft < 42 || matchBottom - matchTop < 21)) return 0;
            var minimumMatches = precise ? Math.Max(24, samples.Length / 12) : Math.Max(15, samples.Length / 20);
            var minimumAgreement = precise ? 54 : 42;
            return matches >= minimumMatches && matches * 100 >= seen * minimumAgreement ? matches * 100 - seen * 40 : 0;
        }

        var candidates = new List<(int Score, Point Offset)>();
        var maxX = Math.Min(width / 4, 128) & ~1;
        var maxY = Math.Min(height * 3 / 5, 158) & ~1;
        for (var y = -maxY; y <= maxY; y += 2)
        {
            token.ThrowIfCancellationRequested();
            for (var x = -maxX; x <= maxX; x += 2)
            {
                var offset = new Point(x, y);
                var score = Score(offset, precise: false);
                if (score > 0) candidates.Add((score, offset));
            }
        }
        if (candidates.Count == 0) return null;

        var refined = new Dictionary<Point, int>();
        foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Score).Take(24))
        for (var y = candidate.Offset.Y - 1; y <= candidate.Offset.Y + 1; y++)
        for (var x = candidate.Offset.X - 1; x <= candidate.Offset.X + 1; x++)
        {
            var offset = new Point(x, y);
            if (!refined.ContainsKey(offset)) refined.Add(offset, Score(offset, precise: true));
        }
        var ranked = refined.OrderByDescending(candidate => candidate.Value).ToArray();
        var best = ranked[0];
        if (best.Value == 0) return null;
        var margin = Math.Max(320, samples.Length * 2);
        if (ranked.Any(candidate => candidate.Value > 0 && best.Value - candidate.Value < margin &&
            (Math.Abs(candidate.Key.X - best.Key.X) > 3 || Math.Abs(candidate.Key.Y - best.Key.Y) > 3)))
            return null;
        return best.Key;
    }

    private static byte[] BlurBackground(FarmFrame frame, CancellationToken token)
    {
        var stride = frame.Size.Width * 3;
        var result = new byte[frame.Pixels.Length];
        for (var y = 1; y < frame.Size.Height - 1; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var i = y * stride + 3; i < (y + 1) * stride - 3; i++)
                result[i] = (byte)((2 * frame.Pixels[i] + frame.Pixels[i - 3] + frame.Pixels[i + 3] +
                    frame.Pixels[i - stride] + frame.Pixels[i + stride]) / 6);
        }
        return result;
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
