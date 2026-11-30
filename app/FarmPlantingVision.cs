using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal sealed class FarmPlantingPlan
{
    public FarmPlantingPlan(Point start, Point[] sweep, Point[] samples)
    {
        Start = start;
        Sweep = sweep;
        Samples = samples;
    }

    public Point Start { get; }
    public Point[] Sweep { get; }
    public Point[] Samples { get; }
}

internal static class FarmPlantingVision
{
    public static FarmPlantingPlan Plan(FarmFrame ripe, FarmFrame empty, Rectangle[] harvested, CancellationToken token)
    {
        if (ripe.Size != empty.Size) return null;
        var width = empty.Size.Width;
        var height = empty.Size.Height;
        var plantingSoil = new bool[width * height];
        foreach (var area in harvested)
        {
            for (var y = area.Top; y < area.Bottom; y++)
            {
                token.ThrowIfCancellationRequested();
                for (var x = area.Left; x < area.Right; x++)
                {
                    var pixel = y * width + x;
                    plantingSoil[pixel] = FarmVision.IsGold(ripe.Pixels, 3 * pixel) && IsSoil(empty.Pixels, 3 * pixel);
                }
            }
        }

        var rows = new List<(int Y, int Left, int Right)>();
        var lowerEdge = height * 88 / 100;
        for (var y = height * 7 / 100 + 4; y < height * 95 / 100; y += 8)
        {
            token.ThrowIfCancellationRequested();
            var left = y < lowerEdge ? width * 11 / 100 : width * 22 / 100;
            var right = y < lowerEdge ? width * 87 / 100 : width * 58 / 100;
            var first = -1;
            var last = -1;
            for (var x = left; x <= right; x++)
            {
                if (x < right && Neighborhood(plantingSoil, width, x, y) >= 5)
                {
                    if (first < 0) first = x;
                    last = x;
                    continue;
                }
                if (first < 0 || (x < right && x - last < 7)) continue;
                if (last - first >= 5) rows.Add((y, first, last));
                first = -1;
            }
        }
        if (rows.Count == 0) return null;

        var corners = new List<Point>();
        var samples = new List<Point>();
        var rowNumber = 0;
        foreach (var row in rows.GroupBy(run => run.Y))
        {
            var reverse = rowNumber++ % 2 != 0;
            if (corners.Count > 0 && corners.Last().Y < lowerEdge && row.Key >= lowerEdge)
            {
                var from = corners.Last();
                corners.Add(new Point(Math.Max(width * 22 / 100, Math.Min(width * 58 / 100 - 1, from.X)), from.Y));
            }
            foreach (var run in reverse ? row.Reverse() : row)
            {
                corners.Add(new Point(reverse ? run.Right : run.Left, run.Y));
                corners.Add(new Point(reverse ? run.Left : run.Right, run.Y));
                for (var x = run.Left; x <= run.Right; x += 6)
                    if (plantingSoil[run.Y * width + x]) samples.Add(new Point(x, run.Y));
            }
        }
        if (samples.Count == 0) return null;
        var start = samples.OrderBy(point => Math.Abs(point.X - width * 66 / 100) + Math.Abs(point.Y - height / 2)).First();
        return new FarmPlantingPlan(start, corners.ToArray(), samples.ToArray());
    }

    public static bool WasPlanted(FarmFrame empty, FarmFrame current, FarmPlantingPlan plan)
    {
        if (empty.Size != current.Size) return false;
        var changed = 0;
        foreach (var point in plan.Samples)
        {
            var soil = 0;
            var sprouts = 0;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                var i = ((point.Y + dy) * empty.Size.Width + point.X + dx) * 3;
                if (!IsSoil(empty.Pixels, i)) continue;
                soil++;
                var r = current.Pixels[i];
                var g = current.Pixels[i + 1];
                var b = current.Pixels[i + 2];
                if (g >= 65 && g >= r * .91 && g - b >= 24 && !FarmVision.IsGold(current.Pixels, i)) sprouts++;
            }
            if (soil >= 4 && sprouts >= Math.Max(2, (soil + 3) / 4)) changed++;
        }
        return changed * 100 >= plan.Samples.Length * 65;
    }

    public static (Point Previous, Rectangle SeedArea, bool FirstDot, int Spacing)? FindPicker(FarmFrame frame, Point selected,
        CancellationToken token)
    {
        var area = new Rectangle(selected.X - 190, selected.Y + 12, 295, 48);
        area.Intersect(Rectangle.Inflate(frame.Bounds, -10, -10));
        var best = 0;
        (Point, Rectangle, bool, int)? match = null;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = area.Left; x < area.Right; x++)
            {
                if (!IsCream(frame, x, y - 4) && !IsCream(frame, x - 4, y) && !IsCream(frame, x + 4, y)) continue;
                for (var spacing = 8; spacing <= 14; spacing++)
                {
                    var left = x - (int)Math.Round(1.7 * spacing);
                    var right = x + 5 * spacing;
                    if (left < 6 || right >= frame.Size.Width - 6) continue;
                    if (!HasAmberButton(frame, left, y) || !HasAmberButton(frame, right, y)) continue;

                    var score = 0;
                    var filled = 0;
                    var dots = 0;
                    var firstDot = IsCream(frame, x, y);
                    var radius = (int)Math.Round(spacing * .38);
                    for (var dot = 0; dot < 4; dot++)
                    {
                        var px = x + dot * spacing;
                        if (IsCream(frame, px, y)) filled++;
                        var ring = RingScore(frame, px, y, radius);
                        if (ring < 3) break;
                        dots++;
                        score += ring;
                    }
                    if (dots != 4 || filled != 1 || score < 15 || score <= best) continue;
                    best = score;
                    var seeds = Rectangle.FromLTRB(left - 2 * spacing, y - 13 * spacing,
                        right + 5 * spacing, y - 2 * spacing);
                    match = (new Point(left, y + 2), Rectangle.Intersect(seeds, frame.Bounds), firstDot, spacing);
                }
            }
        }
        return match;
    }

    private static int Neighborhood(bool[] mask, int width, int x, int y)
    {
        var count = 0;
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
            if (mask[(y + dy) * width + x + dx]) count++;
        return count;
    }

    private static bool IsSoil(byte[] pixels, int i)
    {
        var r = pixels[i];
        var g = pixels[i + 1];
        var b = pixels[i + 2];
        return r >= 85 && r <= 228 && g >= 39 && r - g >= 26 && g - b >= 10 && r - b >= 42 && g <= r * .8 &&
            !FarmVision.IsGold(pixels, i);
    }

    private static int RingScore(FarmFrame frame, int x, int y, int radius)
    {
        var score = 0;
        var diagonal = (int)Math.Round(radius * .7);
        if (IsCream(frame, x - radius, y)) score++;
        if (IsCream(frame, x + radius, y)) score++;
        if (IsCream(frame, x, y - radius)) score++;
        if (IsCream(frame, x, y + radius)) score++;
        if (IsCream(frame, x - diagonal, y - diagonal)) score++;
        if (IsCream(frame, x + diagonal, y - diagonal)) score++;
        if (IsCream(frame, x - diagonal, y + diagonal)) score++;
        if (IsCream(frame, x + diagonal, y + diagonal)) score++;
        return score;
    }

    private static bool HasAmberButton(FarmFrame frame, int x, int y) =>
        FarmVision.IsGold(frame.Pixels, (y + 5) * frame.Size.Width * 3 + (x - 4) * 3) &&
        FarmVision.IsGold(frame.Pixels, (y + 5) * frame.Size.Width * 3 + (x + 4) * 3);

    private static bool IsCream(FarmFrame frame, int x, int y)
    {
        var i = (y * frame.Size.Width + x) * 3;
        var r = frame.Pixels[i];
        var g = frame.Pixels[i + 1];
        var b = frame.Pixels[i + 2];
        return r >= 208 && g >= 192 && b >= 152 && r - b <= 75;
    }
}
