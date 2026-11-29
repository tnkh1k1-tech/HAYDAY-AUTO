using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ShopSweep
{
    public static async Task<ShopSnapshot> Run(Func<CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSnapshot, bool, CancellationToken, Task<ShopSnapshot>> move,
        Func<ShopSnapshot, CancellationToken, Task<ShopSnapshot>> fillView, CancellationToken token)
    {
        var current = await scan(token);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var previous = await move(current, false, token);
            if (previous == null) break;
            current = previous;
        }
        return await ProcessViews(current, move, fillView, revealRight: true, token);
    }

    public static Task<ShopSnapshot> RunBackwards(ShopSnapshot start,
        Func<ShopSnapshot, bool, CancellationToken, Task<ShopSnapshot>> move,
        Func<ShopSnapshot, CancellationToken, Task<ShopSnapshot>> fillView, CancellationToken token) =>
        ProcessViews(start, move, fillView, revealRight: false, token);

    private static async Task<ShopSnapshot> ProcessViews(ShopSnapshot current,
        Func<ShopSnapshot, bool, CancellationToken, Task<ShopSnapshot>> move,
        Func<ShopSnapshot, CancellationToken, Task<ShopSnapshot>> fillView, bool revealRight, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            current = await fillView(current, token);
            var next = await move(current, revealRight, token);
            if (next == null) return current;
            current = next;
        }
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

    public static bool ViewChanged(ShopSnapshot before, ShopSnapshot after, Rectangle comparison, bool revealRight)
    {
        if (before.PhoneSize != after.PhoneSize || before.ScanSize != after.ScanSize)
            throw new InvalidOperationException("Màn hình điện thoại đã đổi kích thước khi kéo quầy.");

        var aligned = Difference(before, after, comparison, 0);
        if (aligned < .12) return false;

        var direction = revealRight ? 1 : -1;
        for (var shift = 2; shift <= comparison.Width / 2; shift += 2)
        {
            var offset = shift * direction;
            var overlap = Rectangle.FromLTRB(
                comparison.Left + Math.Max(0, -offset), comparison.Top,
                comparison.Right - Math.Max(0, offset), comparison.Bottom);
            var moved = Difference(before, after, overlap, offset);
            var unmoved = Difference(before, after, overlap, 0);
            if (moved + .07 <= unmoved && moved <= .72 * unmoved) return true;
        }
        return false;
    }

    private static double Difference(ShopSnapshot before, ShopSnapshot after, Rectangle area, int offset)
    {
        var width = before.ScanSize.Width;
        var changes = 0;
        var sampled = 0;
        for (var y = area.Top; y < area.Bottom; y += 2)
        for (var x = area.Left; x < area.Right; x += 2)
        {
            var p = (y * width + x) * 3;
            var previous = p + 3 * offset;
            var difference = Math.Abs(before.Pixels[previous] - after.Pixels[p]) +
                Math.Abs(before.Pixels[previous + 1] - after.Pixels[p + 1]) +
                Math.Abs(before.Pixels[previous + 2] - after.Pixels[p + 2]);
            if (difference >= 69) changes++;
            sampled++;
        }
        return (double)changes / sampled;
    }
}
