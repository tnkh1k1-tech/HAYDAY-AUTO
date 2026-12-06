using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal sealed class FarmFrame
{
    public FarmFrame(Size size, byte[] pixels)
    {
        Size = size;
        Pixels = pixels;
    }

    public Size Size { get; }
    public byte[] Pixels { get; }
    public Rectangle Bounds => new Rectangle(Point.Empty, Size);
}

internal sealed class FarmHarvestPlan
{
    public FarmHarvestPlan(Rectangle[] areas, Point start, (int Y, int Left, int Right)[] rows, bool isCleanup)
    {
        Areas = areas;
        Start = start;
        Rows = rows;
        IsCleanup = isCleanup;
    }

    public Rectangle[] Areas { get; }
    public Point Start { get; }
    public (int Y, int Left, int Right)[] Rows { get; }
    public bool IsCleanup { get; }
}

internal static class FarmVision
{
    public const int Width = 512;
    private const int SweepStep = 8;

    public static FarmHarvestPlan PlanHarvest(FarmFrame frame, CancellationToken token, Rectangle[] checkedFields = null,
        bool combinePatches = false)
    {
        var width = frame.Size.Width;
        var height = frame.Size.Height;
        var bands = HarvestBands(frame.Size);
        var scan = bands.Aggregate(Rectangle.Union);
        var mask = new bool[width * height];
        foreach (var band in bands)
        for (var y = band.Top; y < band.Bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = band.Left; x < band.Right; x++)
                mask[y * width + x] = IsGold(frame.Pixels, 3 * (y * width + x));
        }

        var queue = new int[mask.Length];
        var patches = combinePatches ? new List<FarmHarvestPlan>() : null;
        FarmHarvestPlan largestSweep = null;
        var largestCount = 0;
        for (var y = scan.Top; y < scan.Bottom; y++)
        for (var x = scan.Left; x < scan.Right; x++)
        {
            if (!mask[y * width + x]) continue;
            var count = 0;
            AddPixel(y * width + x, mask, queue, ref count);
            var left = x;
            var right = x;
            var top = y;
            var bottom = y;
            for (var next = 0; next < count; next++)
            {
                var index = queue[next];
                var column = index % width;
                var row = index / width;
                left = Math.Min(left, column);
                right = Math.Max(right, column);
                top = Math.Min(top, row);
                bottom = Math.Max(bottom, row);
                AddPixel(index - 1, mask, queue, ref count);
                AddPixel(index + 1, mask, queue, ref count);
                AddPixel(index - width, mask, queue, ref count);
                AddPixel(index + width, mask, queue, ref count);
            }

            var box = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
            if (patches == null && count <= largestCount) continue;
            var broad = count >= width * height / 20 && box.Width >= width / 5 && box.Height >= height / 5 &&
                count >= box.Width * box.Height * .45;
            var plausibleShape = count >= 650 || (box.Width < width / 4 && box.Height < height / 3 &&
                box.Width <= box.Height * 2.9 && box.Height <= box.Width * 2.3);
            var compact = count >= 40 && box.Width >= 8 && box.Height >= 7 &&
                plausibleShape && count >= box.Width * box.Height * .50 &&
                HasFieldSurroundings(frame, box, out var tilled) &&
                (tilled || (box.Left > scan.Left && box.Top > scan.Top)) && IsDenseWheat(frame, queue, count, tilled);
            // After alignment, thin wheat strips inside a confirmed field can use a smaller component threshold.
            var cleanup = !broad && !compact && checkedFields != null &&
                count >= 18 && box.Width >= 3 && box.Height >= 3 && count >= box.Width * box.Height * .52 &&
                InCheckedField(box, checkedFields) && IsDenseWheat(frame, queue, count, tilled: false, minimumDense: 22);
            if (!broad && !compact && !cleanup) continue;
            var sweep = PlanSweep(frame, box, queue, count, broad, cleanup);
            if (sweep == null) continue;
            patches?.Add(sweep);
            if (count > largestCount)
            {
                largestSweep = sweep;
                largestCount = count;
            }
        }
        if (patches == null || largestSweep == null) return largestSweep;

        // Keep the rows of each patch together so one continuous stroke can finish it before moving on.
        var start = largestSweep.Start;
        var ordered = patches.OrderBy(patch => Math.Abs(patch.Start.X - start.X) +
            Math.Abs(patch.Start.Y - start.Y)).ToArray();
        return new FarmHarvestPlan(ordered.SelectMany(patch => patch.Areas).ToArray(), start,
            ordered.SelectMany(patch => patch.Rows).ToArray(), isCleanup: true);
    }

    private static bool InCheckedField(Rectangle crop, Rectangle[] checkedFields)
    {
        foreach (var field in checkedFields)
        {
            var nearby = field;
            nearby.Inflate(5, 5);
            if (nearby.Contains(crop)) return true;
        }
        return false;
    }

    private static FarmHarvestPlan PlanSweep(FarmFrame frame, Rectangle box, int[] component, int count, bool broad, bool cleanup)
    {
        var width = frame.Size.Width;
        var rows = new (int Left, int Right, int Count)[box.Height];
        for (var i = 0; i < count; i++)
        {
            var y = component[i] / width;
            var x = component[i] % width;
            var row = y - box.Top;
            var previous = rows[row];
            rows[row] = previous.Count == 0 ? (x, x, 1) :
                (Math.Min(previous.Left, x), Math.Max(previous.Right, x), previous.Count + 1);
        }

        var candidates = new List<(int Y, int Left, int Right)>();
        var inset = cleanup ? 1 : 2;
        var minimumSpan = broad ? 18 : cleanup ? 3 : 6;
        for (var y = box.Top + inset; y < box.Bottom - inset; y++)
        {
            var row = rows[y - box.Top];
            var span = row.Right - row.Left + 1;
            if (span >= minimumSpan && row.Count >= span * .8)
                candidates.Add((y, row.Left + inset - 1, row.Right - inset + 1));
        }
        if (candidates.Count == 0) return null;

        var rowsToSweep = new List<(int Y, int Left, int Right)> { candidates[0] };
        var step = broad ? 8 : cleanup ? 3 : 5;
        foreach (var row in candidates)
            if (row.Y - rowsToSweep.Last().Y >= step) rowsToSweep.Add(row);
        var last = candidates.Last();
        if (last.Y != rowsToSweep.Last().Y) rowsToSweep.Add(last);
        if (broad && rowsToSweep.Count < 4) return null;
        var middle = rowsToSweep[rowsToSweep.Count / 2];
        var center = (middle.Left + middle.Right) / 2;
        var startX = Enumerable.Range(middle.Left, middle.Right - middle.Left + 1)
            .Where(x => IsGold(frame.Pixels, 3 * (middle.Y * width + x)))
            .OrderBy(x => Math.Abs(x - center)).Select(x => (int?)x).FirstOrDefault();
        if (!startX.HasValue) return null;
        var start = new Point(startX.Value, middle.Y);
        return new FarmHarvestPlan(new[] { box }, start, rowsToSweep.ToArray(), cleanup);
    }

    public static Point[] BuildHarvestSweep(FarmHarvestPlan plan, Size size, Point offset)
    {
        var bands = HarvestBands(size);
        var rows = VisibleHarvestRows(plan, bands, offset).ToArray();
        if (rows.Length == 0) return Array.Empty<Point>();
        var selected = FarmViewAlignment.Move(plan.Start, offset);
        return BuildHarvestSweep(rows, bands, selected, reverse: false);
    }

    public static (Point[] Left, Point[] Right)? BuildTwoFingerHarvestSweep(FarmHarvestPlan plan, Size size, Point offset)
    {
        var bands = HarvestBands(size);
        var rows = VisibleHarvestRows(plan, bands, offset).ToArray();
        if (rows.Count(row => row.Right - row.Left >= 70) < 4) return null;

        var left = new List<(int Y, int Left, int Right)>();
        var right = new List<(int Y, int Left, int Right)>();
        foreach (var row in rows)
        {
            if (row.Right - row.Left < 12)
            {
                left.Add(row);
                continue;
            }
            var center = (row.Left + row.Right) / 2;
            // Both contacts cover the center of each row.
            left.Add((row.Y, row.Left, center + 3));
            right.Add((row.Y, center - 3, row.Right));
        }
        return (BuildHarvestSweep(left, bands, null, reverse: false),
            BuildHarvestSweep(right, bands, null, reverse: true));
    }

    private static IEnumerable<(int Y, int Left, int Right)> VisibleHarvestRows(FarmHarvestPlan plan, Rectangle[] bands, Point offset)
    {
        foreach (var row in plan.Rows)
        {
            var y = row.Y + offset.Y;
            var band = bands.FirstOrDefault(bounds => y >= bounds.Top && y < bounds.Bottom);
            if (band.IsEmpty) continue;
            var left = Math.Max(band.Left, row.Left + offset.X);
            var right = Math.Min(band.Right - 1, row.Right + offset.X);
            if (left <= right) yield return (y, left, right);
        }
    }

    private static Point[] BuildHarvestSweep(IEnumerable<(int Y, int Left, int Right)> rows,
        Rectangle[] bands, Point? selected, bool reverse)
    {
        var path = new List<Point>();
        if (selected.HasValue && bands.Any(band => band.Contains(selected.Value))) path.Add(selected.Value);
        foreach (var (y, left, right) in rows)
        {
            if (path.Count > 0)
            {
                var last = path[path.Count - 1];
                var nextX = reverse ? right : left;
                var band = bands.First(bounds => y >= bounds.Top && y < bounds.Bottom);
                var lastBand = bands.First(bounds => last.Y >= bounds.Top && last.Y < bounds.Bottom);
                if (lastBand != band)
                {
                    var jointLeft = Math.Max(lastBand.Left, band.Left);
                    var jointRight = Math.Min(lastBand.Right, band.Right) - 1;
                    var inside = Math.Max(jointLeft, Math.Min(jointRight, nextX));
                    path.Add(new Point(inside, last.Y));
                    path.Add(new Point(inside, y));
                }
            }
            path.Add(new Point(reverse ? right : left, y));
            path.Add(new Point(reverse ? left : right, y));
            reverse = !reverse;
        }
        return path.ToArray();
    }

    private static Rectangle[] HarvestBands(Size size)
    {
        var width = size.Width;
        var height = size.Height;
        // Keep the sweep away from game controls, including when the field has shifted.
        return new[] {
            Rectangle.FromLTRB(width * 11 / 100, height * 7 / 100, width * 97 / 100, height * 83 / 100),
            Rectangle.FromLTRB(width * 11 / 100, height * 83 / 100, width * 90 / 100, height * 88 / 100),
            Rectangle.FromLTRB(width * 22 / 100, height * 88 / 100, width * 69 / 100, height * 95 / 100)
        };
    }

    public static Point[] InterpolateSweep(Point tool, Point[] corners)
    {
        var path = new List<Point> { tool };
        foreach (var corner in corners)
        {
            var from = path.Last();
            var dx = corner.X - from.X;
            var dy = corner.Y - from.Y;
            var segments = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / SweepStep);
            for (var i = 1; i <= segments; i++)
                path.Add(new Point(from.X + (int)Math.Round((double)i * dx / segments),
                    from.Y + (int)Math.Round((double)i * dy / segments)));
        }
        return path.ToArray();
    }

    public static Point Center(Rectangle box) => new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);

    public static bool WasHarvested(FarmFrame before, FarmFrame after, Rectangle crop, bool cleanup = false)
    {
        if (before.Size != after.Size) return false;
        var previous = CountGold(before, crop);
        return previous >= (cleanup ? 18 : 25) && previous - CountGold(after, crop) >= Math.Min(80, (previous + 2) / 3);
    }

    public static bool SameView(FarmFrame before, FarmFrame after, Rectangle[] harvestedAreas)
    {
        if (before.Size != after.Size) return false;
        var matching = 0;
        var samples = 0;
        for (var y = before.Size.Height / 10; y < before.Size.Height * 8 / 10; y += 9)
        for (var x = before.Size.Width / 10; x < before.Size.Width * 9 / 10; x += 9)
        {
            if (harvestedAreas.Any(area => area.Contains(x, y))) continue;
            var i = (y * before.Size.Width + x) * 3;
            var difference = Math.Abs(before.Pixels[i] - after.Pixels[i]) + Math.Abs(before.Pixels[i + 1] - after.Pixels[i + 1]) +
                Math.Abs(before.Pixels[i + 2] - after.Pixels[i + 2]);
            if (difference < 70) matching++;
            samples++;
        }
        return samples >= 40 && matching * 100 >= samples * 82;
    }

    public static Point? FindTemplate(FarmFrame frame, FarmFrame template, Rectangle search, CancellationToken token)
    {
        const int sampleCount = 8;
        const double acceptance = 25;
        var reference = new byte[sampleCount * sampleCount * 3];
        for (var y = 0; y < sampleCount; y++)
        for (var x = 0; x < sampleCount; x++)
        {
            var ty = (2 * y + 1) * template.Size.Height / (2 * sampleCount);
            var tx = (2 * x + 1) * template.Size.Width / (2 * sampleCount);
            Array.Copy(template.Pixels, (ty * template.Size.Width + tx) * 3, reference, (y * sampleCount + x) * 3, 3);
        }

        if (reference.Max() - reference.Min() < 60) return null;
        var hits = new List<(Point Center, double Error)>();
        foreach (var scale in new[] { .7, .8, .9, 1, 1.1, 1.25, 1.4 })
        {
            var width = (int)Math.Round(template.Size.Width * scale);
            var height = (int)Math.Round(template.Size.Height * scale);
            var limits = Rectangle.Intersect(search, Rectangle.FromLTRB(width / 2, height / 2,
                frame.Size.Width - width / 2, frame.Size.Height - height / 2));
            for (var y = limits.Top; y < limits.Bottom; y += 2)
            {
                token.ThrowIfCancellationRequested();
                for (var x = limits.Left; x < limits.Right; x += 2)
                {
                    var error = MatchError(frame, reference, sampleCount, x - width / 2, y - height / 2, width, height);
                    if (error <= acceptance + 3) hits.Add((new Point(x, y), error));
                }
            }
        }

        if (hits.Count == 0) return null;
        var ranked = hits.OrderBy(hit => hit.Error).ToArray();
        var best = ranked[0];
        var separated = Math.Max(9, Math.Min(template.Size.Width, template.Size.Height) / 2);
        if (best.Error > acceptance || ranked.Skip(1).Any(hit => hit.Error < best.Error + 3 &&
            (Math.Abs(hit.Center.X - best.Center.X) > separated || Math.Abs(hit.Center.Y - best.Center.Y) > separated))) return null;
        return best.Center;
    }

    private static double MatchError(FarmFrame frame, byte[] reference, int samples, int left, int top, int width, int height)
    {
        var error = 0;
        var index = 0;
        for (var y = 0; y < samples; y++)
        for (var x = 0; x < samples; x++)
        {
            var row = top + (2 * y + 1) * height / (2 * samples);
            var column = left + (2 * x + 1) * width / (2 * samples);
            var position = (row * frame.Size.Width + column) * 3;
            error += Math.Abs(frame.Pixels[position] - reference[index++]);
            error += Math.Abs(frame.Pixels[position + 1] - reference[index++]);
            error += Math.Abs(frame.Pixels[position + 2] - reference[index++]);
            if (error > reference.Length * 28) return double.MaxValue;
        }
        return (double)error / reference.Length;
    }

    private static bool HasFieldSurroundings(FarmFrame frame, Rectangle crop, out bool tilled)
    {
        var fringe = crop;
        fringe.Inflate(4, 4);
        fringe.Intersect(frame.Bounds);
        var green = 0;
        var dirt = 0;
        var furrows = 0;
        var total = 0;
        for (var y = fringe.Top; y < fringe.Bottom; y++)
        for (var x = fringe.Left; x < fringe.Right; x++)
        {
            if (crop.Contains(x, y)) continue;
            total++;
            var index = 3 * (y * frame.Size.Width + x);
            var r = frame.Pixels[index];
            var g = frame.Pixels[index + 1];
            var b = frame.Pixels[index + 2];
            if (g >= 65 && g - b >= 24 && g >= r * .86 && !IsGold(frame.Pixels, index)) green++;
            if (!IsTilledColor(frame.Pixels, index)) continue;
            dirt++;
            var below = index + frame.Size.Width * 3;
            if (y + 1 >= frame.Size.Height || !IsTilledColor(frame.Pixels, below)) continue;
            var contrast = Math.Abs(r - frame.Pixels[below]);
            if (contrast >= 12 && contrast <= 39) furrows++;
        }
        tilled = dirt * 100 >= total * 25 && furrows * 100 >= total * 10;
        return tilled || green * 100 >= total * 15;
    }

    private static bool IsDenseWheat(FarmFrame frame, int[] component, int count, bool tilled, int minimumDense = 56)
    {
        var width = frame.Size.Width;
        // Cloud highlights soften the yellow. Require visible furrows before accepting that colour.
        var maxBlue = tilled && count >= 120 ? 105 : 72;
        var minimumBright = maxBlue == 72 ? 78 : 70;
        var bright = 0;
        var dense = 0;
        for (var i = 0; i < count; i++)
        {
            var index = component[i];
            if (frame.Pixels[index * 3 + 2] <= maxBlue) bright++;
            var surrounded = true;
            for (var dy = -1; dy <= 1 && surrounded; dy++)
            for (var dx = -1; dx <= 1 && surrounded; dx++)
                surrounded = IsGold(frame.Pixels, (index + dy * width + dx) * 3);
            if (surrounded) dense++;
        }
        return bright * 100 >= count * minimumBright && dense * 100 >= count * minimumDense;
    }

    internal static bool IsTilledColor(byte[] pixels, int i)
    {
        var r = pixels[i];
        var g = pixels[i + 1];
        var b = pixels[i + 2];
        return r >= 113 && r <= 210 && g >= 45 && g <= 106 && b <= 67 && g - b >= 11 && g <= r * .59;
    }

    private static int CountGold(FarmFrame frame, Rectangle area)
    {
        var pixels = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        for (var x = area.Left; x < area.Right; x++)
            if (IsGold(frame.Pixels, 3 * (y * frame.Size.Width + x))) pixels++;
        return pixels;
    }

    internal static bool IsGold(byte[] rgb, int index)
    {
        var r = rgb[index];
        var g = rgb[index + 1];
        var b = rgb[index + 2];
        return r >= 195 && g >= 126 && b <= 130 && r - b >= 90 && g - b >= 57 && g >= r * .62;
    }

    private static void AddPixel(int index, bool[] mask, int[] queue, ref int count)
    {
        if (!mask[index]) return;
        mask[index] = false;
        queue[count++] = index;
    }
}
