using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed class ShopMove
{
    public ShopMove(ShopSnapshot snapshot, int offset)
    {
        Snapshot = snapshot;
        Offset = offset;
    }

    public ShopSnapshot Snapshot { get; }
    public int Offset { get; }
}

internal sealed class ShopListingHistory
{
    private readonly List<ShopSlot> listed = new List<ShopSlot>();

    public bool CanProcess(ShopSlot slot, int offset)
    {
        var position = InShopCoordinates(slot, offset);
        return !listed.Any(item => ShopSlotDetector.IsSameSlot(item, position));
    }

    public void Add(ShopSlot slot, int offset) => listed.Add(InShopCoordinates(slot, offset));

    private static ShopSlot InShopCoordinates(ShopSlot slot, int offset) =>
        new ShopSlot(slot.State, new Point(slot.Center.X + offset, slot.Center.Y), slot.Scale, slot.Score);
}

internal static class ShopSweep
{
    public static async Task<ShopSnapshot> Run(Func<CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSnapshot, bool, CancellationToken, Task<ShopMove>> move,
        Func<ShopSnapshot, int, CancellationToken, Task<ShopSnapshot>> fillView, CancellationToken token,
        Func<ShopSnapshot, bool> shouldStop = null, bool rightFirst = false)
    {
        var offset = 0;
        var current = await fillView(await scan(token), offset, token);
        foreach (var right in new[] { rightFirst, !rightFirst })
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (shouldStop?.Invoke(current) == true) return current;
                var next = await move(current, right, token);
                if (next == null) break;
                offset += next.Offset;
                current = await fillView(next.Snapshot, offset, token);
            }
        }
        return current;
    }

    public static bool TryGetSwipe(ShopSnapshot snapshot, bool revealRight, bool retry,
        out Point from, out Point to, out Rectangle comparison)
    {
        from = to = Point.Empty;
        comparison = Rectangle.Empty;
        var screen = snapshot.ScanSize;
        if (snapshot.Slots.Length == 0 || screen.IsEmpty) return false;

        var scales = snapshot.Slots.Select(slot => slot.Scale).OrderBy(scale => scale).ToArray();
        var scale = scales[scales.Length / 2];
        var column = 162 * scale;
        var row = 177 * scale;
        var topY = snapshot.Slots.Min(slot => slot.Center.Y);
        if (topY > .55 * screen.Height) topY -= (int)Math.Round(row);

        var middle = screen.Width / 2;
        var halfDistance = (int)Math.Round(column * (retry ? 1.02 : .82));
        var y = topY + (int)Math.Round(row * .19);
        var direction = revealRight ? 1 : -1;
        from = new Point(middle + direction * halfDistance, y);
        to = new Point(middle - direction * halfDistance, y);

        comparison = Rectangle.Intersect(new Rectangle(Point.Empty, screen), Rectangle.FromLTRB(
            (int)Math.Round(middle - 2.12 * column), (int)Math.Round(topY - .40 * row),
            (int)Math.Round(middle + 2.12 * column), (int)Math.Round(topY + 1.40 * row)));
        return !comparison.IsEmpty && comparison.Contains(from) && comparison.Contains(to) && from != to;
    }

    public static int MeasureShift(ShopSnapshot before, ShopSnapshot after, Rectangle comparison, bool revealRight,
        int swipeDistance)
    {
        if (before.PhoneSize != after.PhoneSize || before.ScanSize != after.ScanSize)
            throw new InvalidOperationException("Màn hình điện thoại đã đổi kích thước khi kéo quầy.");

        var aligned = Difference(before.Pixels, after.Pixels, before.ScanSize.Width, comparison, 0);
        if (aligned < .12) return 0;

        var direction = revealRight ? 1 : -1;
        var bestShift = 0;
        var bestScore = double.MaxValue;
        for (var shift = 2; shift <= comparison.Width / 2; shift++)
        {
            var offset = shift * direction;
            var overlap = Rectangle.FromLTRB(
                comparison.Left + Math.Max(0, -offset), comparison.Top,
                comparison.Right - Math.Max(0, offset), comparison.Bottom);
            var moved = Difference(before.Pixels, after.Pixels, before.ScanSize.Width, overlap, offset);
            var unmoved = Difference(before.Pixels, after.Pixels, before.ScanSize.Width, overlap, 0);
            if (moved + .07 > unmoved || moved > .72 * unmoved) continue;
            var score = moved + .001 * Math.Abs(swipeDistance - shift);
            if (score >= bestScore) continue;
            bestScore = score;
            bestShift = offset;
        }
        return bestShift;
    }

    public static bool HasSettled(byte[] before, byte[] after, int width, Rectangle area)
    {
        if (area.Width <= 0 || area.Height <= 0) return false;
        var samples = ((area.Width + 1) / 2) * ((area.Height + 1) / 2);
        var allowedChanges = samples / 50;
        var changes = 0;
        for (var y = area.Top; y < area.Bottom; y += 2)
        for (var x = area.Left; x < area.Right; x += 2)
        {
            var pixel = (y * width + x) * 3;
            if (PixelDifference(before, after, pixel, pixel) >= 46 && ++changes > allowedChanges) return false;
        }
        return true;
    }

    private static double Difference(byte[] before, byte[] after, int width, Rectangle area, int offset)
    {
        var changes = 0;
        var sampled = 0;
        for (var y = area.Top; y < area.Bottom; y += 2)
        for (var x = area.Left; x < area.Right; x += 2)
        {
            var p = (y * width + x) * 3;
            var previous = p + 3 * offset;
            if (PixelDifference(before, after, previous, p) >= 69) changes++;
            sampled++;
        }
        return (double)changes / sampled;
    }

    private static int PixelDifference(byte[] before, byte[] after, int previous, int current) =>
        Math.Abs(before[previous] - after[current]) + Math.Abs(before[previous + 1] - after[current + 1]) +
        Math.Abs(before[previous + 2] - after[current + 2]);
}
