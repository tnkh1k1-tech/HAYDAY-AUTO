using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal static class FarmAutoTargets
{
    private enum Tone { Red, Blue, Silver, Gold, Wood, NotSilver, NotGold }

    private static readonly (int X, int Y, Tone Tone)[] ShopAwning = {
        (-27, -7, Tone.Red), (-17, -5, Tone.Red), (-13, 5, Tone.Red), (-5, 3, Tone.Red),
        (3, -13, Tone.Red), (3, 5, Tone.Red), (11, 9, Tone.Red), (19, 7, Tone.Red), (25, 3, Tone.Red),
        (-19, -13, Tone.Blue), (-5, -9, Tone.Blue), (1, -7, Tone.Blue), (9, -9, Tone.Blue),
        (11, 1, Tone.Blue), (15, 3, Tone.Blue), (19, -1, Tone.Blue),
        (-11, -11, Tone.Silver), (-9, -9, Tone.Silver), (9, -5, Tone.Silver), (11, -3, Tone.Silver)
    };

    // The crop timer can cover the balloons while leaving the blue chest and its badge visible.
    private static readonly (int X, int Y, Tone Tone)[] ShopChest = {
        (-10, -9, Tone.Blue), (-6, -7, Tone.Blue), (-9, -4, Tone.Blue), (-8, -1, Tone.Blue), (-7, 3, Tone.Blue),
        (10, 2, Tone.Blue), (14, 0, Tone.Blue), (18, -2, Tone.Blue), (18, 4, Tone.Blue), (12, 5, Tone.Blue),
        (-4, -10, Tone.Wood), (3, -14, Tone.Wood), (10, -12, Tone.Wood), (13, -9, Tone.Wood),
        (15, -7, Tone.Wood), (14, -4, Tone.Wood), (16, -2, Tone.Wood),
        (-2, -3, Tone.Red), (-1, -3, Tone.Red), (2, -1, Tone.Red), (0, 3, Tone.Red), (1, 3, Tone.Red),
        (0, 2, Tone.Silver), (0, -1, Tone.Silver)
    };

    private static readonly (int X, int Y, Tone Tone)[] Sickle = {
        (6, -14, Tone.Silver), (11, -12, Tone.Silver), (4, -12, Tone.Silver), (-2, -10, Tone.Silver),
        (-5, -8, Tone.Silver), (-6, -6, Tone.Silver), (-7, -4, Tone.Silver), (-6, -2, Tone.Silver),
        (-6, 0, Tone.Silver), (-4, 2, Tone.Silver), (-3, 4, Tone.Silver), (-2, 8, Tone.Silver),
        (4, -6, Tone.NotSilver), (7, -4, Tone.NotSilver), (5, 1, Tone.NotSilver),
        (7, 5, Tone.NotSilver), (9, 8, Tone.NotSilver), (-10, 3, Tone.NotSilver),
        (-4, 12, Tone.Wood), (-6, 14, Tone.Wood)
    };

    private static readonly (int X, int Y, Tone Tone)[] WheatSeed = {
        (2, -12, Tone.Gold), (2, -8, Tone.Gold), (-2, -6, Tone.Gold), (8, -6, Tone.Gold),
        (-6, -4, Tone.Gold), (0, -4, Tone.Gold), (8, -3, Tone.Gold), (-8, 0, Tone.Gold),
        (-4, 2, Tone.Gold), (0, 2, Tone.Gold), (4, 2, Tone.Gold), (-8, 6, Tone.Gold), (-4, 8, Tone.Gold),
        (-11, -12, Tone.NotGold), (10, -11, Tone.NotGold), (14, -5, Tone.NotGold),
        (-15, 1, Tone.NotGold), (11, 4, Tone.NotGold), (-12, 10, Tone.NotGold)
    };

    private static readonly double[] Scales = { 1, .9, 1.1, .8, 1.2, .7, 1.3, 1.4 };

    public static Point? FindShop(FarmFrame frame, CancellationToken token, Point? hint = null, Point? lastTap = null)
    {
        Point? FindIn(Rectangle area)
        {
            var awning = Find(frame, area, ShopAwning, 17, token);
            if (awning.HasValue && (!lastTap.HasValue || Math.Abs(awning.Value.X - lastTap.Value.X) > 8 ||
                Math.Abs(awning.Value.Y - lastTap.Value.Y) > 8))
                return awning;
            return Find(frame, area, ShopChest, 21, token) ?? awning;
        }

        if (hint.HasValue)
        {
            var point = hint.Value;
            var nearby = Rectangle.FromLTRB(point.X - 55, point.Y - 45, point.X + 56, point.Y + 46);
            var local = FindIn(Rectangle.Intersect(frame.Bounds, nearby));
            if (local.HasValue) return local;
        }

        return FindIn(Rectangle.FromLTRB(0, frame.Size.Height * 46 / 100, frame.Size.Width, frame.Size.Height));
    }

    public static Point? FindSickle(FarmFrame before, FarmFrame picker, Rectangle search, CancellationToken token)
    {
        if (before.Size != picker.Size) return null;
        var center = Find(picker, search, Sickle, 17, token, before);
        return center.HasValue ? new Point(center.Value.X - 3, center.Value.Y) : (Point?)null;
    }

    public static Point? FindWheatSeed(FarmFrame frame, Point previous, int spacing, Rectangle seedArea, CancellationToken token)
    {
        var center = new Point(previous.X + (int)Math.Round(spacing * 10.1),
            previous.Y - (int)Math.Round(spacing * 6.7));
        var radius = spacing * 2;
        var nearby = Rectangle.FromLTRB(center.X - radius, center.Y - radius, center.X + radius + 1, center.Y + radius + 1);
        return Find(frame, Rectangle.Intersect(nearby, seedArea), WheatSeed, 17, token) ??
            Find(frame, seedArea, WheatSeed, 18, token);
    }

    private static Point? Find(FarmFrame frame, Rectangle search, (int X, int Y, Tone Tone)[] shape,
        int threshold, CancellationToken token, FarmFrame before = null)
    {
        var width = frame.Size.Width;
        var results = new List<(Point Center, int Score)>();
        foreach (var scale in Scales)
        {
            var samples = shape.Select(p => (X: (int)Math.Round(p.X * scale), Y: (int)Math.Round(p.Y * scale), Tone: p.Tone)).ToArray();
            var possibleCenters = Rectangle.FromLTRB(-samples.Min(p => p.X), -samples.Min(p => p.Y),
                width - samples.Max(p => p.X), frame.Size.Height - samples.Max(p => p.Y));
            var area = Rectangle.Intersect(search, possibleCenters);
            for (var y = area.Top; y < area.Bottom; y++)
            {
                token.ThrowIfCancellationRequested();
                for (var x = area.Left; x < area.Right; x++)
                {
                    var score = 0;
                    var newSilver = 0;
                    var misses = 0;
                    foreach (var sample in samples)
                    {
                        var pixel = ((y + sample.Y) * width + x + sample.X) * 3;
                        if (Matches(frame.Pixels, pixel, sample.Tone))
                        {
                            score++;
                            if (before != null && sample.Tone == Tone.Silver && !Matches(before.Pixels, pixel, Tone.Silver))
                                newSilver++;
                        }
                        else if (++misses > samples.Length - threshold) break;
                    }
                    if (score >= threshold && (before == null || newSilver >= 5)) results.Add((new Point(x, y), score));
                }
            }
        }

        if (results.Count == 0) return null;
        var best = results.OrderByDescending(result => result.Score).First();
        return results.Any(result => result.Score >= best.Score - 1 &&
            (Math.Abs(result.Center.X - best.Center.X) > 14 || Math.Abs(result.Center.Y - best.Center.Y) > 14))
            ? (Point?)null : best.Center;
    }

    private static bool Matches(byte[] pixels, int index, Tone tone)
    {
        var r = pixels[index];
        var g = pixels[index + 1];
        var b = pixels[index + 2];
        var silver = Math.Min(r, Math.Min(g, b)) >= 127 && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 34;
        var gold = r >= 205 && g >= 140 && b <= 120 && r - b >= 100 && g - b >= 50;
        switch (tone)
        {
            case Tone.Red: return r > 115 && r >= g * 1.6 && r >= b * 1.45;
            case Tone.Blue: return b > 105 && b - g >= 13 && b - r >= 28;
            case Tone.Silver: return silver;
            case Tone.Gold: return gold;
            case Tone.NotSilver: return !silver;
            case Tone.NotGold: return !gold;
            default: return r >= 72 && r <= 186 && r - g >= 15 && g - b >= 10;
        }
    }
}
