using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal sealed class FarmPlantingPlan
{
    public FarmPlantingPlan(Point[] starts, Point[] sweep, Rectangle[] areas, bool[] soil)
    {
        Starts = starts;
        Sweep = sweep;
        Areas = areas;
        Soil = soil;
    }

    public Point[] Starts { get; }
    public Point[] Sweep { get; }
    public Rectangle[] Areas { get; }
    public bool[] Soil { get; }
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

        return PlanRows(empty.Size, plantingSoil, harvested, token);
    }

    public static FarmPlantingPlan PlanBareField(FarmFrame frame, CancellationToken token)
    {
        var width = frame.Size.Width;
        var height = frame.Size.Height;
        var search = Rectangle.FromLTRB(width * 11 / 100, height * 7 / 100, width * 93 / 100, height * 94 / 100);
        var soil = new bool[width * height];
        for (var y = search.Top; y < search.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = search.Left; x < search.Right; x++)
                soil[y * width + x] = IsSoil(frame.Pixels, (y * width + x) * 3);
        }

        var dense = new bool[soil.Length];
        for (var y = search.Top; y < search.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = search.Left; x < search.Right; x++)
                dense[y * width + x] = Neighborhood(soil, width, x, y, radius: 2) >= 16;
        }

        var queue = new int[soil.Length];
        var bestCount = width * height * 9 / 100;
        FarmPlantingPlan bestPlan = null;
        var tail = 0;
        void Add(int pixel)
        {
            if (!dense[pixel]) return;
            dense[pixel] = false;
            queue[tail++] = pixel;
        }

        for (var y = search.Top; y < search.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = search.Left; x < search.Right; x++)
            {
                var pixel = y * width + x;
                if (!dense[pixel]) continue;
                tail = 0;
                Add(pixel);
                var area = new Rectangle(x, y, 1, 1);
                for (var head = 0; head < tail; head++)
                {
                    var cell = queue[head];
                    area = Rectangle.Union(area, new Rectangle(cell % width, cell / width, 1, 1));
                    Add(cell - 1);
                    Add(cell + 1);
                    Add(cell - width);
                    Add(cell + width);
                }
                // A broad, compact patch distinguishes tilled fields from dirt roads.
                if (tail <= bestCount || area.Width < width / 4 || area.Height < height / 4 ||
                    tail < area.Width * area.Height * .46) continue;

                var fieldMask = new bool[soil.Length];
                for (var i = 0; i < tail; i++) fieldMask[queue[i]] = soil[queue[i]];
                var plan = PlanRows(frame.Size, fieldMask, new[] { area }, token);
                if (plan == null) continue;
                bestCount = tail;
                bestPlan = plan;
            }
        }
        return Combine(frame.Size, bestPlan, PlanTilledStrips(frame, token), token);
    }

    private static FarmPlantingPlan PlanTilledStrips(FarmFrame frame, CancellationToken token)
    {
        var width = frame.Size.Width;
        var height = frame.Size.Height;
        var search = Rectangle.FromLTRB(width * 11 / 100, height * 7 / 100, width * 90 / 100, height * 86 / 100);
        var soil = new bool[width * height];
        var ridges = new bool[soil.Length];
        for (var y = search.Top; y < search.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = search.Left; x < search.Right; x++)
            {
                var i = (y * width + x) * 3;
                soil[i / 3] = FarmVision.IsTilledColor(frame.Pixels, i);
                if (!soil[i / 3] || !FarmVision.IsTilledColor(frame.Pixels, i + width * 3)) continue;
                var contrast = Math.Abs(frame.Pixels[i] - frame.Pixels[i + width * 3]);
                ridges[i / 3] = contrast >= 12 && contrast <= 39;
            }
        }
        var mask = new bool[soil.Length];
        for (var y = search.Top; y < search.Bottom; y++)
        for (var x = search.Left; x < search.Right; x++)
            mask[y * width + x] = Neighborhood(soil, width, x, y, 2) >= 16 && Neighborhood(ridges, width, x, y, 2) >= 7;
        return PlanPatches(frame.Size, mask, minimumPixels: 85, token: token);
    }

    public static FarmPlantingPlan Combine(Size size, FarmPlantingPlan first, FarmPlantingPlan second, CancellationToken token)
    {
        if (first == null || second == null) return first ?? second;
        var soil = new bool[first.Soil.Length];
        for (var i = 0; i < soil.Length; i++) soil[i] = first.Soil[i] || second.Soil[i];
        var extra = PlanRemainingMask(size, second.Soil, first.Soil, token);
        if (extra == null) return first;
        return new FarmPlantingPlan(first.Starts.Concat(extra.Starts).Distinct().ToArray(),
            first.Sweep.Concat(extra.Sweep).ToArray(), first.Areas.Concat(extra.Areas).ToArray(), soil);
    }

    public static FarmPlantingPlan PlanRemaining(FarmFrame current, FarmPlantingPlan original, CancellationToken token)
    {
        var soil = new bool[original.Soil.Length];
        for (var i = 0; i < soil.Length; i++) soil[i] = original.Soil[i] && IsSoil(current.Pixels, i * 3);
        return PlanRemainingMask(current.Size, soil, null, token);
    }

    public static bool HasHiddenSoil(Size size, FarmPlantingPlan plan, Rectangle visible, CancellationToken token)
    {
        if (plan.Areas.All(area => visible.Contains(area))) return false;
        var hidden = new bool[plan.Soil.Length];
        for (var y = 0; y < size.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < size.Width; x++)
            {
                var i = y * size.Width + x;
                hidden[i] = plan.Soil[i] && !visible.Contains(x, y);
            }
        }
        return PlanRemainingMask(size, hidden, null, token) != null;
    }

    private static FarmPlantingPlan PlanRemainingMask(Size size, bool[] soil, bool[] covered, CancellationToken token)
    {
        var width = size.Width;
        var dense = new bool[soil.Length];
        for (var y = 3; y < size.Height - 3; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 3; x < width - 3; x++)
            {
                var i = y * width + x;
                dense[i] = soil[i] && (covered == null || !covered[i]) && Neighborhood(soil, width, x, y) >= 7;
            }
        }
        return PlanPatches(size, dense, minimumPixels: 12, token: token);
    }

    public static FarmPlantingPlan MovePlan(FarmPlantingPlan plan, Size size, Point offset)
    {
        if (offset.IsEmpty) return plan;
        var bounds = new Rectangle(Point.Empty, size);
        var touchable = Rectangle.Inflate(bounds, -4, -4);
        var soil = new bool[plan.Soil.Length];
        var footprint = bounds;
        footprint.Offset(offset);
        var copied = Rectangle.Intersect(bounds, footprint);
        for (var y = copied.Top; y < copied.Bottom; y++)
            Array.Copy(plan.Soil, (y - offset.Y) * size.Width + copied.Left - offset.X,
                soil, y * size.Width + copied.Left, copied.Width);
        var starts = plan.Starts.Select(point => FarmViewAlignment.Move(point, offset)).Where(touchable.Contains).ToArray();
        var sweep = plan.Sweep.Select(point => FarmViewAlignment.Move(point, offset)).Select(point =>
            new Point(Math.Max(touchable.Left, Math.Min(touchable.Right - 1, point.X)),
                Math.Max(touchable.Top, Math.Min(touchable.Bottom - 1, point.Y)))).ToArray();
        return new FarmPlantingPlan(starts, sweep, FarmViewAlignment.MoveAreas(plan.Areas, offset, bounds), soil);
    }

    public static Point[] PlanVisibleSweep(FarmPlantingPlan plan, Size size, Point offset, CancellationToken token)
    {
        var bounds = new Rectangle(Point.Empty, size);
        var touchable = Rectangle.Inflate(bounds, -4, -4);
        var shifted = plan.Sweep.Select(point => FarmViewAlignment.Move(point, offset)).ToArray();
        if (shifted.All(touchable.Contains)) return shifted;

        // Rebuild only this stroke. The caller keeps the full soil mask for verification after re-centering.
        var movedBounds = bounds;
        movedBounds.Offset(offset);
        var visible = Rectangle.Intersect(touchable, movedBounds);
        var soil = new bool[plan.Soil.Length];
        for (var y = visible.Top; y < visible.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            Array.Copy(plan.Soil, (y - offset.Y) * size.Width + visible.Left - offset.X,
                soil, y * size.Width + visible.Left, visible.Width);
        }
        return PlanRemainingMask(size, soil, null, token)?.Sweep ?? Array.Empty<Point>();
    }

    private static FarmPlantingPlan PlanPatches(Size size, bool[] mask, int minimumPixels, CancellationToken token)
    {
        var width = size.Width;
        var pending = (bool[])mask.Clone();
        var eligible = new bool[mask.Length];
        var queue = new int[mask.Length];
        var areas = new List<Rectangle>();
        var targets = new List<Point>();
        var tail = 0;
        void Add(int i)
        {
            if (!pending[i]) return;
            pending[i] = false;
            queue[tail++] = i;
        }
        for (var y = 3; y < size.Height - 3; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 3; x < width - 3; x++)
            {
                if (!pending[y * width + x]) continue;
                tail = 0;
                Add(y * width + x);
                var left = x;
                var top = y;
                var right = x;
                var bottom = y;
                for (var head = 0; head < tail; head++)
                {
                    var i = queue[head];
                    left = Math.Min(left, i % width);
                    right = Math.Max(right, i % width);
                    top = Math.Min(top, i / width);
                    bottom = Math.Max(bottom, i / width);
                    Add(i - 1);
                    Add(i + 1);
                    Add(i - width);
                    Add(i + width);
                }
                if (tail < minimumPixels || right - left < 3 || bottom - top < 3) continue;
                var box = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
                var center = FarmVision.Center(box);
                var distance = int.MaxValue;
                var strength = 0;
                var target = center;
                for (var n = 0; n < tail; n++)
                {
                    var i = queue[n];
                    eligible[i] = true;
                    var point = new Point(i % width, i / width);
                    var away = Math.Abs(point.X - center.X) + Math.Abs(point.Y - center.Y);
                    var density = Neighborhood(mask, width, point.X, point.Y, radius: 2);
                    if (density < strength || (density == strength && away >= distance)) continue;
                    distance = away;
                    strength = density;
                    target = point;
                }
                areas.Add(box);
                targets.Add(target);
            }
        }
        return areas.Count == 0 ? null : PlanRows(size, eligible, areas.ToArray(), token, targets);
    }

    private static FarmPlantingPlan PlanRows(Size size, bool[] plantingSoil, Rectangle[] areas, CancellationToken token,
        List<Point> patchTargets = null)
    {
        var width = size.Width;
        var height = size.Height;
        var rows = new List<(int Y, int Left, int Right)>();
        var lowerEdge = height * 88 / 100;
        var spacing = patchTargets == null ? 8 : 4;
        for (var y = height * 7 / 100 + 3; y < height * 95 / 100; y += spacing)
        {
            token.ThrowIfCancellationRequested();
            var left = y < lowerEdge ? width * 11 / 100 : width * 22 / 100;
            var right = y < height * 83 / 100 ? width * 97 / 100 : y < lowerEdge ? width * 90 / 100 : width * 69 / 100;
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
        var corners = new List<Point>();
        var samples = new List<Point>();
        var rowNumber = 0;
        foreach (var row in rows.GroupBy(run => run.Y))
        {
            var reverse = rowNumber++ % 2 != 0;
            if (corners.Count > 0 && corners.Last().Y < lowerEdge && row.Key >= lowerEdge)
            {
                var from = corners.Last();
                corners.Add(new Point(Math.Max(width * 22 / 100, Math.Min(width * 69 / 100 - 1, from.X)), from.Y));
            }
            foreach (var run in reverse ? row.Reverse() : row)
            {
                corners.Add(new Point(reverse ? run.Right : run.Left, run.Y));
                corners.Add(new Point(reverse ? run.Left : run.Right, run.Y));
                for (var x = run.Left; x <= run.Right; x += 6)
                    if (plantingSoil[run.Y * width + x]) samples.Add(new Point(x, run.Y));
            }
        }
        if (patchTargets != null)
        {
            foreach (var point in patchTargets)
            {
                if (samples.Any(sample => Math.Abs(sample.X - point.X) <= 4 && Math.Abs(sample.Y - point.Y) <= 3)) continue;
                corners.Add(point);
                samples.Add(point);
            }
        }
        if (samples.Count == 0) return null;
        var field = areas.Aggregate(Rectangle.Union);
        // The marked plot is near the left edge beside the red tractors in the reference view.
        var marker = new Point(field.Left + field.Width / 8, field.Top + field.Height * 5 / 8);
        var anchors = new[] { new Point(width / 2, height / 2), marker, FarmVision.Center(field) };
        var starts = new List<Point>();
        foreach (var anchor in anchors)
        {
            var next = samples.Where(point => Neighborhood(plantingSoil, width, point.X, point.Y, radius: 2) >= 17 &&
                    starts.All(existing => Math.Abs(existing.X - point.X) + Math.Abs(existing.Y - point.Y) >= 22))
                .OrderBy(point => Math.Abs(point.X - anchor.X) + Math.Abs(point.Y - anchor.Y))
                .Select(point => (Point?)point).FirstOrDefault();
            if (next.HasValue) starts.Add(next.Value);
        }
        if (starts.Count == 0)
            starts.Add(samples.OrderBy(point => Math.Abs(point.X - marker.X) + Math.Abs(point.Y - marker.Y)).First());
        return new FarmPlantingPlan(starts.ToArray(), corners.ToArray(), areas, plantingSoil);
    }

    public static bool IsPlantingTarget(FarmFrame frame, Point point)
    {
        if (!Rectangle.Inflate(frame.Bounds, -3, -3).Contains(point)) return false;
        var soil = 0;
        for (var dy = -2; dy <= 2; dy++)
        for (var dx = -2; dx <= 2; dx++)
        {
            if (IsSoil(frame.Pixels, ((point.Y + dy) * frame.Size.Width + point.X + dx) * 3)) soil++;
        }
        return soil >= 14;
    }

    public static Point[] PlantingStarts(FarmFrame frame, FarmPlantingPlan plan, bool preferMarkedPlot)
    {
        if (!preferMarkedPlot) return plan.Starts;

        // Center of the marked diamond, scaled from the reference game viewport.
        var marked = new Point((int)Math.Round(frame.Size.Width * 633.0 / 1031),
            (int)Math.Round(frame.Size.Height * 292.0 / 472));
        if (!plan.Areas.Any(area => area.Contains(marked)) || !IsPlantingTarget(frame, marked))
            return plan.Starts;

        return new[] { marked }.Concat(plan.Starts.Where(point => point != marked)).ToArray();
    }

    public static Point[] BuildPlantingPath(Point seed, Point selectedPlot, Point[] sweep)
    {
        // The first motion drops the seed on the plot that opened the picker. Repeat the point to hold it for one extra interval.
        return new[] { seed, selectedPlot }.Concat(FarmVision.InterpolateSweep(selectedPlot, sweep)).ToArray();
    }

    public static Point? FindSelectedPlot(FarmFrame frame, Point expected)
    {
        var search = Rectangle.Intersect(new Rectangle(expected.X - 14, expected.Y - 9, 29, 19),
            Rectangle.Inflate(frame.Bounds, -24, -15));
        var bestScore = 0;
        var bestDistance = int.MaxValue;
        Point? best = null;
        for (var y = search.Top; y < search.Bottom; y++)
        for (var x = search.Left; x < search.Right; x++)
        for (var halfWidth = 12; halfWidth <= 23; halfWidth++)
        {
            var halfHeight = (int)Math.Round(halfWidth * .56);
            var edges = 0;
            var score = 0;
            for (var sx = -1; sx <= 1; sx += 2)
            for (var sy = -1; sy <= 1; sy += 2)
            {
                var hits = 0;
                for (var step = 1; step <= 3; step++)
                {
                    var px = x + sx * (int)Math.Round(halfWidth * step / 4.0);
                    var py = y + sy * (int)Math.Round(halfHeight * (4 - step) / 4.0);
                    if (HasCreamNear(frame, px, py)) hits++;
                }
                score += hits;
                if (hits >= 2) edges++;
            }
            var distance = Math.Abs(x - expected.X) + Math.Abs(y - expected.Y);
            if (edges != 4 || score < 10 || score < bestScore || (score == bestScore && distance >= bestDistance)) continue;
            bestScore = score;
            bestDistance = distance;
            best = new Point(x, y);
        }
        return best;
    }

    private static bool HasCreamNear(FarmFrame frame, int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
            if (IsCream(frame, x + dx, y + dy)) return true;
        return false;
    }

    public static bool IsSprouted(FarmFrame empty, FarmFrame current, Point point)
    {
        if (empty.Size != current.Size || !Rectangle.Inflate(empty.Bounds, -2, -2).Contains(point)) return false;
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
        return soil >= 4 && sprouts >= Math.Max(2, (soil + 3) / 4);
    }

    public static (Point Previous, Rectangle SeedArea, bool FirstDot, int Spacing)? FindPicker(FarmFrame frame, Point selected,
        CancellationToken token)
    {
        var area = new Rectangle(selected.X - 190, selected.Y + 12, 380, 68);
        return FindPicker(frame, area, 15, token) ??
            FindPicker(frame, new Rectangle(selected.X - 190, selected.Y - 65, 380, 160), 22, token);
    }

    private static (Point Previous, Rectangle SeedArea, bool FirstDot, int Spacing)? FindPicker(FarmFrame frame, Rectangle area,
        int minimumScore, CancellationToken token)
    {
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
                    if (dots != 4 || filled != 1 || score < minimumScore || score <= best) continue;
                    best = score;
                    var seeds = Rectangle.FromLTRB(left - 2 * spacing, y - 13 * spacing,
                        right + 5 * spacing, y - 2 * spacing);
                    match = (new Point(left, y + 2), Rectangle.Intersect(seeds, frame.Bounds), firstDot, spacing);
                }
            }
        }
        return match;
    }

    private static int Neighborhood(bool[] mask, int width, int x, int y, int radius = 1)
    {
        var count = 0;
        for (var dy = -radius; dy <= radius; dy++)
        for (var dx = -radius; dx <= radius; dx++)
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
