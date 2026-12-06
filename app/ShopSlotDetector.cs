using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal enum ShopSlotState { Empty, Wheat, Sold }

internal sealed class ShopSlot
{
    public ShopSlot(ShopSlotState state, Point center, double scale, double score)
    {
        State = state;
        Center = center;
        Scale = scale;
        Score = score;
    }

    public ShopSlotState State { get; }
    public Point Center { get; }
    public double Scale { get; }
    public double Score { get; }
}

internal static partial class ShopSlotDetector
{
    public const int ScanWidth = 480;
    public const int DetailedScanWidth = 640;

    public static ShopSlot Rescale(ShopSlot slot, Size source, Size target)
    {
        var point = ScreenCoordinates.ToDesktop(slot.Center, new Rectangle(Point.Empty, target), source);
        return new ShopSlot(slot.State, point, slot.Scale * target.Width / source.Width, slot.Score);
    }

    public static ShopSlot[] Combine(ShopSlot[] original, IEnumerable<ShopSlot> detailed)
    {
        var matches = new List<ShopSlot>(original);
        foreach (var slot in detailed)
            if (!matches.Any(existing => IsSameSlot(existing, slot))) matches.Add(slot);
        return matches.OrderBy(slot => slot.Center.Y).ThenBy(slot => slot.Center.X).ToArray();
    }

    public static bool CanTouch(ShopSlot slot, Size screen)
        => IsTouchColumn(slot.Center.X, slot.Scale, screen.Width) &&
            IsTouchRow(slot.Center.Y, slot.Scale, screen.Height);

    private static bool IsTouchColumn(int center, double scale, int width) =>
        Math.Abs(center - width / 2.0) <= Math.Min(width * .33, 162 * scale * 2.62);

    private static bool IsTouchRow(int center, double scale, int height)
    {
        var row = 177 * scale;
        return Math.Abs(Math.Abs(center - height * .52) - row / 2) <= row * .22;
    }

    public static bool HasCompleteGrid(ShopSlot[] slots, Size screen)
    {
        if (slots.Length != 10 || screen.IsEmpty || slots.Any(slot => !CanTouch(slot, screen))) return false;

        var middle = screen.Height * .52;
        var upper = slots.Where(slot => slot.Center.Y < middle).OrderBy(slot => slot.Center.X).ToArray();
        var lower = slots.Where(slot => slot.Center.Y >= middle).OrderBy(slot => slot.Center.X).ToArray();
        if (upper.Length != 5 || lower.Length != 5) return false;

        var pitch = 162 * slots.Average(slot => slot.Scale);
        for (var column = 0; column < upper.Length; column++)
        {
            if (Math.Abs(upper[column].Center.X - lower[column].Center.X) > pitch * .18) return false;
            if (column == 0) continue;
            if (Math.Abs(upper[column].Center.X - upper[column - 1].Center.X - pitch) > pitch * .2 ||
                Math.Abs(lower[column].Center.X - lower[column - 1].Center.X - pitch) > pitch * .2) return false;
        }

        // A partial column at either edge may still need a second scan.
        var limit = Math.Min(screen.Width * .33, pitch * 2.62);
        var middleX = screen.Width / 2.0;
        return Math.Max(upper[0].Center.X, lower[0].Center.X) - pitch < middleX - limit &&
            Math.Min(upper[4].Center.X, lower[4].Center.X) + pitch > middleX + limit;
    }

    public static ShopSlot[] Find(byte[] rgb, int width, int height, CancellationToken token, ShopSlot previousSlot = null) =>
        FindSlots(rgb, width, height, token, previousSlot, usePreviousGrid: false);

    public static ShopSlot[] FindInPreviousGrid(byte[] rgb, int width, int height, CancellationToken token,
        ShopSlot previousSlot) => FindSlots(rgb, width, height, token, previousSlot, usePreviousGrid: true);

    public static ShopSlot[] FindCompleteSoldGrid(byte[] rgb, Size size, CancellationToken token)
    {
        var signs = FindMatches(SoldLabel, rgb, size.Width, size.Height, Array.Empty<ShopSlot>(), token,
            independentSoldSearch: true, touchableOnly: true);
        return HasCompleteGrid(signs, size)
            ? signs.OrderBy(slot => slot.Center.Y).ThenBy(slot => slot.Center.X).ToArray() : null;
    }

    public static ShopSlot FindListing(byte[] rgb, Size size, ShopSlot previousSlot, CancellationToken token) =>
        FindAtSlot(WheatIcon, rgb, size, previousSlot, token) ??
        FindAtSlot(SoldLabel, rgb, size, previousSlot, token);

    public static ShopSlot FindSlotToReopen(byte[] rgb, Size size, ShopSlot previousSlot, CancellationToken token)
    {
        var empty = FindAtSlot(EmptyLabel, rgb, size, previousSlot, token) ??
            FindAtSlot(EmptyLabelCompact, rgb, size, previousSlot, token);
        return empty ?? (previousSlot.State == ShopSlotState.Sold
            ? FindAtSlot(SoldLabel, rgb, size, previousSlot, token) : null);
    }

    private static ShopSlot FindAtSlot(Signature shape, byte[] rgb, Size size, ShopSlot previousSlot,
        CancellationToken token) => FindMatches(shape, rgb, size.Width, size.Height, new[] { previousSlot }, token,
            usePreviousGrid: true, onlyNear: previousSlot)
            .FirstOrDefault(slot => IsSameSlot(previousSlot, slot) && CanTouch(slot, size));

    private static ShopSlot[] FindSlots(byte[] rgb, int width, int height, CancellationToken token,
        ShopSlot previousSlot, bool usePreviousGrid)
    {
        var grid = usePreviousGrid ? new[] { previousSlot } : Array.Empty<ShopSlot>();
        var empty = FindMatches(EmptyLabel, rgb, width, height, grid, token, usePreviousGrid: usePreviousGrid);
        var wheat = FindMatches(WheatIcon, rgb, width, height, grid, token, usePreviousGrid: usePreviousGrid)
            .Where(item => !empty.Any(slot => IsSameSlot(slot, item))).ToArray();
        var initial = empty.Concat(wheat).ToArray();
        var anchors = usePreviousGrid ? grid : previousSlot == null ? initial : initial.Concat(new[] { previousSlot }).ToArray();
        if (anchors.Length == 0)
            anchors = FindSoldGrid(rgb, width, height, token);
        var sold = FindMatches(SoldLabel, rgb, width, height, anchors, token)
            .Where(item => !initial.Any(slot => IsSameSlot(slot, item)));
        var known = initial.Concat(sold).ToArray();
        var additionalEmpty = FindMatches(EmptyLabelCompact, rgb, width, height, usePreviousGrid ? grid : known, token)
            .Where(item => !known.Any(slot => IsSameSlot(slot, item)));
        return known.Concat(additionalEmpty).OrderBy(item => item.Center.Y).ThenBy(item => item.Center.X).ToArray();
    }

    private static ShopSlot[] FindSoldGrid(byte[] rgb, int width, int height, CancellationToken token)
    {
        var signs = FindMatches(SoldLabel, rgb, width, height, Array.Empty<ShopSlot>(), token,
            independentSoldSearch: true);
        return signs.Where(sign => signs.Any(other => IsAdjacentSoldSign(sign, other, true)) &&
            signs.Any(other => IsAdjacentSoldSign(sign, other, false))).ToArray();
    }

    private static bool IsAdjacentSoldSign(ShopSlot a, ShopSlot b, bool inSameRow)
    {
        if (!SimilarScale(a, b.Scale)) return false;
        var x = Math.Abs(a.Center.X - b.Center.X);
        var y = Math.Abs(a.Center.Y - b.Center.Y);
        return inSameRow
            ? Math.Abs(x - 162 * a.Scale) <= 17 * a.Scale && y <= 15 * a.Scale
            : x <= 17 * a.Scale && Math.Abs(y - 177 * a.Scale) <= 17 * a.Scale;
    }

    private static ShopSlot[] FindMatches(Signature shape, byte[] rgb, int width, int height,
        ShopSlot[] anchors, CancellationToken token, bool independentSoldSearch = false, bool usePreviousGrid = false,
        ShopSlot onlyNear = null, bool touchableOnly = false)
    {
        var requireGrid = !independentSoldSearch && (usePreviousGrid ||
            shape.State == ShopSlotState.Sold || shape == EmptyLabelCompact);
        if (requireGrid && anchors.Length == 0) return Array.Empty<ShopSlot>();
        var minimumScore = independentSoldSearch ? .85 : shape.MinimumScore;

        var frame = new Rectangle(0, 0, width, height);
        var radius = onlyNear == null ? 0 : (int)Math.Ceiling(26 * onlyNear.Scale + 4);
        var maskBounds = frame;
        if (onlyNear != null)
        {
            // Include every pixel a nearby signature could sample, even at the largest compatible scale.
            var scale = onlyNear.Scale * 1.19;
            var marginX = radius + (int)Math.Ceiling((shape.Width / 2.0 + Math.Abs(shape.CenterX)) * scale) + 2;
            var marginY = radius + (int)Math.Ceiling((shape.Height / 2.0 + Math.Abs(shape.CenterY)) * scale) + 2;
            var center = onlyNear.Center;
            maskBounds = Rectangle.Intersect(frame, Rectangle.FromLTRB(center.X - marginX, center.Y - marginY,
                center.X + marginX + 1, center.Y + marginY + 1));
        }
        var masks = CreateMasks(rgb, shape, width, maskBounds);
        var matches = new List<ShopSlot>();
        var minWidth = (20 * width + ScanWidth - 1) / ScanWidth;
        var maxWidth = Math.Min(76 * width / ScanWidth, width);
        for (var w = minWidth; w <= maxWidth; w++)
        {
            token.ThrowIfCancellationRequested();
            var h = (int)Math.Round((double)w * shape.Height / shape.Width);
            var scale = (double)w / shape.Width;
            if (h > height) continue;
            var compatible = requireGrid ? anchors.Where(anchor => SimilarScale(anchor, scale)).ToArray() : null;
            if (requireGrid && compatible.Length == 0)
                continue;
            var primary = Offsets(shape.Primary, width, w, h);
            var secondary = Offsets(shape.Secondary, width, w, h);
            var minimum = (int)Math.Ceiling((minimumScore - .4) * primary.Length / .6 - .00001);
            var primaryWeight = .6 / primary.Length;
            var secondaryWeight = .4 / secondary.Length;

            var centerX = w / 2 + scale * shape.CenterX;
            var centerY = h / 2 + scale * shape.CenterY;
            var columns = SearchPositions(width - w, centerX, compatible, horizontal: true, onlyNear, radius);
            var rows = SearchPositions(height - h, centerY, compatible, horizontal: false, onlyNear, radius);
            if (touchableOnly)
            {
                columns = columns.Where(x => IsTouchColumn((int)Math.Round(x + centerX), scale, width)).ToArray();
                rows = rows.Where(y => IsTouchRow((int)Math.Round(y + centerY), scale, height)).ToArray();
            }
            foreach (var y in rows)
            foreach (var x in columns)
            {
                var pixel = y * width + x;
                var hits = CountMatches(masks.Item1, primary, pixel, minimum);
                if (hits < minimum) continue;
                var score = hits * primaryWeight + CountMatches(masks.Item2, secondary, pixel, 0) * secondaryWeight;
                if (score < minimumScore) continue;

                var center = new Point((int)Math.Round(x + centerX), (int)Math.Round(y + centerY));
                if (requireGrid && !compatible.Any(anchor => IsNearbySlotInGrid(anchor, center, scale))) continue;
                if (shape.State == ShopSlotState.Sold && !HasSoldBadge(rgb, width, height, center, scale)) continue;
                matches.Add(new ShopSlot(shape.State, center, scale, score));
            }
        }

        var distinct = new List<ShopSlot>();
        foreach (var item in matches.OrderByDescending(item => item.Score))
            if (!distinct.Any(prior => IsSameSlot(prior, item))) distinct.Add(item);
        return distinct.ToArray();
    }

    private static bool HasSoldBadge(byte[] rgb, int width, int height, Point center, double scale)
    {
        var left = center.X - (int)Math.Round(31 * scale);
        var right = center.X + (int)Math.Round(31 * scale);
        var top = center.Y - (int)Math.Round(49 * scale);
        var bottom = center.Y + (int)Math.Round(5 * scale);
        if (left < 0 || top < 0 || right > width || bottom > height) return false;

        var amber = 0;
        var pale = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var pixel = 3 * (y * width + x);
            var r = rgb[pixel];
            var g = rgb[pixel + 1];
            var b = rgb[pixel + 2];
            if (r >= 155 && r <= 237 && g >= 95 && g <= 173 && b < 85 && r - g >= 36 && g - b >= 48) amber++;
            if (r >= 240 && g >= 207 && b >= 115 && r - b >= 17) pale++;
        }
        var size = (right - left) * (bottom - top);
        return amber >= .11 * size && pale >= .25 * size;
    }

    private static int[] SearchPositions(int limit, double centerOffset, ShopSlot[] anchors, bool horizontal,
        ShopSlot onlyNear, int radius)
    {
        if (anchors == null) return Enumerable.Range(0, limit + 1).ToArray();

        var positions = new List<int>();
        var start = 0;
        if (onlyNear != null)
        {
            var center = horizontal ? onlyNear.Center.X : onlyNear.Center.Y;
            start = Math.Max(start, (int)Math.Ceiling(center - radius - centerOffset));
            limit = Math.Min(limit, (int)Math.Floor(center + radius - centerOffset));
        }
        for (var offset = start; offset <= limit; offset++)
        {
            var center = (int)Math.Round(offset + centerOffset);
            foreach (var anchor in anchors)
            {
                var distance = center - (horizontal ? anchor.Center.X : anchor.Center.Y);
                var pitch = (horizontal ? 162 : 177) * anchor.Scale;
                var tolerance = (horizontal ? 18 : 20) * anchor.Scale + 2;
                if (!NearGrid(distance, pitch, tolerance)) continue;
                positions.Add(offset);
                break;
            }
        }
        return positions.ToArray();
    }

    private static Tuple<byte[], byte[]> CreateMasks(byte[] rgb, Signature shape, int width, Rectangle bounds)
    {
        var first = new byte[rgb.Length / 3];
        var second = new byte[first.Length];
        for (var y = bounds.Top; y < bounds.Bottom; y++)
        for (var x = bounds.Left; x < bounds.Right; x++)
        {
            var index = y * width + x;
            var pixel = 3 * index;
            var r = rgb[pixel];
            var g = rgb[pixel + 1];
            var b = rgb[pixel + 2];
            if (shape.PrimaryColor.Contains(r, g, b) &&
                (shape.State != ShopSlotState.Sold || r - b < 53)) first[index] = 1;
            if (shape.SecondaryColor.Contains(r, g, b)) second[index] = 1;
        }
        return Tuple.Create(first, second);
    }

    private static int[] Offsets(byte[] samples, int stride, int width, int height)
    {
        var result = new int[samples.Length / 2];
        for (var i = 0; i < result.Length; i++)
            result[i] = (int)Math.Round(samples[2 * i] * (width - 1) / 255.0) +
                (int)Math.Round(samples[2 * i + 1] * (height - 1) / 255.0) * stride;
        return result;
    }

    private static int CountMatches(byte[] mask, int[] offsets, int pixel, int minimum)
    {
        var hits = 0;
        var remainingMisses = offsets.Length - minimum;
        for (var i = 0; i < offsets.Length; i++)
        {
            if (mask[pixel + offsets[i]] == 1) hits++;
            else if (--remainingMisses < 0) return -1;
        }
        return hits;
    }

    public static bool IsSameSlot(ShopSlot a, ShopSlot b)
    {
        var scale = Math.Max(a.Scale, b.Scale);
        return Math.Abs(a.Center.X - b.Center.X) < 70 * scale && Math.Abs(a.Center.Y - b.Center.Y) < 76 * scale;
    }

    private static bool SimilarScale(ShopSlot anchor, double scale) =>
        Math.Abs(anchor.Scale - scale) < anchor.Scale * .19;

    private static bool IsNearbySlotInGrid(ShopSlot anchor, Point center, double scale) =>
        SimilarScale(anchor, scale) &&
        NearGrid(center.X - anchor.Center.X, 162 * anchor.Scale, 18 * anchor.Scale + 2) &&
        NearGrid(center.Y - anchor.Center.Y, 177 * anchor.Scale, 20 * anchor.Scale + 2);

    private static bool NearGrid(double offset, double pitch, double tolerance) =>
        Math.Abs(offset - Math.Round(offset / pitch) * pitch) < tolerance;

    private sealed class Signature
    {
        public Signature(ShopSlotState state, int width, int height, int centerX, int centerY, double minimumScore,
            ColorRange primaryColor, ColorRange secondaryColor, byte[] primary, byte[] secondary)
        {
            State = state;
            Width = width;
            Height = height;
            CenterX = centerX;
            CenterY = centerY;
            MinimumScore = minimumScore;
            PrimaryColor = primaryColor;
            SecondaryColor = secondaryColor;
            Primary = primary;
            Secondary = secondary;
        }

        public ShopSlotState State { get; }
        public int Width { get; }
        public int Height { get; }
        public int CenterX { get; }
        public int CenterY { get; }
        public double MinimumScore { get; }
        public ColorRange PrimaryColor { get; }
        public ColorRange SecondaryColor { get; }
        public byte[] Primary { get; }
        public byte[] Secondary { get; }
    }

    private readonly struct ColorRange
    {
        private readonly int lowR, lowG, lowB, highR, highG, highB;

        public ColorRange(int lowR, int lowG, int lowB, int highR, int highG, int highB)
        {
            this.lowR = lowR;
            this.lowG = lowG;
            this.lowB = lowB;
            this.highR = highR;
            this.highG = highG;
            this.highB = highB;
        }

        public bool Contains(byte r, byte g, byte b) =>
            r >= lowR && r <= highR && g >= lowG && g <= highG && b >= lowB && b <= highB;
    }
}
