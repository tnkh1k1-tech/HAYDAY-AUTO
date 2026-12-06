using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

internal sealed class WheatSalePanel
{
    internal WheatSaleDetector.Transform Layout { get; set; }
    public Point Publish { get; set; }
    public Point QuantityPlus { get; set; }
    public Point PriceMinus { get; set; }
    public Point LowerPrice { get; set; }
    public Point? WheatItem { get; set; }
    public bool HasBatchStock { get; set; }
    public bool WheatSelected { get; set; }
    public bool QuantityTen { get; set; }
    public bool PriceOne { get; set; }
    public bool CanIncreaseQuantity { get; set; }
    public bool CanDecreasePrice { get; set; }
    public bool CanLowerPrice { get; set; }
    public bool PublishEnabled { get; set; }
    public bool HasReadableQuantity => QuantityTen || CanIncreaseQuantity;
    public bool CanPublishTenWheat => PublishEnabled && WheatSelected && QuantityTen && !CanIncreaseQuantity;
    public bool CanPublish => CanPublishTenWheat && PriceOne;
    public bool IsNewListing => !WheatSelected && !PublishEnabled && WheatItem.HasValue;
    public bool CanContinueAfterSelectingWheat => WheatSelected &&
        ((!QuantityTen && CanIncreaseQuantity) || (CanPublishTenWheat && (PriceOne || CanLowerPrice || CanDecreasePrice)));
}

internal sealed class WheatSalePanelReadCache
{
    private byte[] lastPixels;
    private Size lastSize;
    private WheatSaleDetector.Transform? lastLayout;
    private bool lastKnownLayoutOnly;
    private WheatSalePanel lastPanel;

    public int ReusedReads { get; private set; }

    public WheatSalePanel Read(byte[] pixels, Size size, WheatSalePanel previous, bool knownLayoutOnly,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        WheatSaleDetector.Transform? layout = previous?.Layout;
        if (lastPixels != null && lastSize == size && lastKnownLayoutOnly == knownLayoutOnly &&
            Nullable.Equals(lastLayout, layout) && SamePixels(lastPixels, pixels))
        {
            ReusedReads++;
            return lastPanel;
        }

        lastPanel = WheatSaleDetector.Find(pixels, size.Width, size.Height, token, previous, knownLayoutOnly);
        lastPixels = pixels;
        lastSize = size;
        lastLayout = layout;
        lastKnownLayoutOnly = knownLayoutOnly;
        return lastPanel;
    }

    private static bool SamePixels(byte[] before, byte[] current)
    {
        if (before.Length != current.Length) return false;
        for (var i = 0; i < before.Length; i++)
            if (before[i] != current[i]) return false;
        return true;
    }
}

internal static partial class WheatSaleDetector
{
    public const int ScanWidth = 960;
    private const double CloseX = 699.5;
    private const double CloseY = 48.5;

    public static WheatSalePanel Find(byte[] rgb, int width, int height, CancellationToken token,
        WheatSalePanel previous = null, bool knownLayoutOnly = false)
    {
        token.ThrowIfCancellationRequested();
        var bounds = new Rectangle(0, 0, width, height);
        var hasKnownCloseButton = previous != null && HasCloseButton(rgb, bounds, previous.Layout);
        if (knownLayoutOnly && !hasKnownCloseButton) return null;

        var frame = new SaleFrame(rgb, bounds);
        if (hasKnownCloseButton && frame.HasPublishButton(previous.Layout) &&
            frame.Match(previous.Layout, Publish, 0, 0, out _, minimumScore: .89) > .89)
            return ReadPanel(frame, previous.Layout);
        if (knownLayoutOnly) return null;

        Transform? best = null;
        var bestScore = .89;
        foreach (var box in CloseButtonCandidates(rgb, width, height, token))
        {
            var initialScale = (box.Width + box.Height) / 62.0;
            var x = box.Left + (box.Width - 1) / 2.0;
            var y = box.Top + (box.Height - 1) / 2.0;
            for (var n = -12; n <= 12; n++)
            {
                var map = new Transform(x, y, initialScale * (1 + .012 * n));
                if (!frame.HasPublishButton(map)) continue;
                var value = frame.Match(map, Publish, 0, 0, out var shiftY, minimumScore: bestScore);
                if (value <= bestScore) continue;
                bestScore = value;
                best = new Transform(x, y, map.Scale * (402 + shiftY) / 402);
            }
        }
        return best.HasValue ? ReadPanel(frame, best.Value) : null;
    }

    public static Rectangle SelectedPanelBounds(Transform layout, Size size)
    {
        var topLeft = layout.At(488, 37);
        var bottomRight = layout.At(708, 468);
        var region = Rectangle.FromLTRB(topLeft.X - 2, topLeft.Y - 2, bottomRight.X + 3, bottomRight.Y + 3);
        return Rectangle.Intersect(new Rectangle(Point.Empty, size), region);
    }

    public static WheatSalePanel FindSelectedPanel(byte[] rgb, Rectangle bounds, Transform layout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!HasCloseButton(rgb, bounds, layout)) return null;
        var frame = new SaleFrame(rgb, bounds);
        return frame.HasPublishButton(layout) && frame.Match(layout, Publish, 0, 0, out _, minimumScore: .89) > .89
            ? ReadPanel(frame, layout, selectedOnly: true) : null;
    }

    public static WheatSalePanel FindReusableListing(byte[] rgb, Size size, WheatSalePanel verified, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!verified.IsNewListing || !verified.HasBatchStock) return null;
        var layout = verified.Layout;
        var bounds = new Rectangle(Point.Empty, size);
        if (!HasCloseButton(rgb, bounds, layout)) return null;

        // The label on the disabled button can blur in scrcpy. Check the same control, item and stock instead.
        var frame = new SaleFrame(rgb, bounds);
        if (!frame.HasDisabledPublishButton(layout) ||
            frame.Match(layout, WheatTitle, 0, 0, out _, minimumScore: .80) >= .80) return null;
        var listing = ReadPanel(frame, layout);
        return listing.IsNewListing && listing.HasBatchStock && listing.WheatItem == verified.WheatItem ? listing : null;
    }

    private static WheatSalePanel ReadPanel(SaleFrame frame, Transform layout, bool selectedOnly = false)
    {
        var samples = layout.WithCachedCoordinates();
        var selected = frame.Match(samples, WheatTitle, 0, 0, out _, minimumScore: .88) >= .88;
        if (selectedOnly && !selected) return null;
        var wheat = selected ? null : FindWheatItem(frame, samples);
        return new WheatSalePanel {
            Layout = layout,
            Publish = layout.At(581, 449),
            QuantityPlus = layout.At(661, 137),
            PriceMinus = layout.At(506, 212),
            LowerPrice = layout.At(547, 257),
            WheatSelected = selected,
            QuantityTen = selected && frame.Match(samples, QuantityTen, 0, 0, out _,
                new Rectangle(527, 124, 7, 22), new Rectangle(583, 123, 6, 19), minimumScore: .92) >= .92,
            PriceOne = selected && frame.IsPriceOne(samples),
            CanIncreaseQuantity = frame.IsGoldButton(samples, 661, 137),
            CanDecreasePrice = frame.IsGoldButton(samples, 506, 212),
            CanLowerPrice = frame.IsGoldButton(samples, 547, 257),
            PublishEnabled = frame.IsGoldButton(samples, 581, 450),
            WheatItem = wheat.HasValue ? layout.At(190 + wheat.Value.X, 129 + wheat.Value.Y) : (Point?)null,
            HasBatchStock = wheat.HasValue && frame.HasThreeStockDigits(samples, wheat.Value)
        };
    }

    private static Point? FindWheatItem(SaleFrame frame, Transform layout)
    {
        var matches = new List<(Point Offset, double Score)>();
        foreach (var y in new[] { 0, 80, 161, 243, 320 })
        foreach (var x in new[] { 0, 100, 202 })
        {
            var score = frame.Match(layout, WheatItem, x, y, out _, minimumScore: .85);
            if (score >= .85) matches.Add((new Point(x, y), score));
        }
        var best = matches.OrderByDescending(match => match.Score).Take(2).ToArray();
        return best.Length == 0 || (best.Length == 2 && best[0].Score - best[1].Score < .05)
            ? (Point?)null : best[0].Offset;
    }

    private static IEnumerable<Rectangle> CloseButtonCandidates(byte[] rgb, int width, int height, CancellationToken token)
    {
        var mask = new bool[width * height];
        for (var i = 0; i < mask.Length; i++)
        {
            var pixel = 3 * i;
            mask[i] = IsCloseRed(rgb, pixel);
        }
        var queue = new int[mask.Length];
        for (var i = 0; i < mask.Length; i++)
        {
            if (i % width == 0) token.ThrowIfCancellationRequested();
            if (!mask[i]) continue;
            var count = 0;
            AddPixel(i, mask, queue, ref count);
            var left = width;
            var right = 0;
            var top = height;
            var bottom = 0;
            for (var start = 0; start < count; start++)
            {
                var current = queue[start];
                var x = current % width;
                var y = current / width;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                if (x > 0) AddPixel(current - 1, mask, queue, ref count);
                if (x < width - 1) AddPixel(current + 1, mask, queue, ref count);
                if (y > 0) AddPixel(current - width, mask, queue, ref count);
                if (y < height - 1) AddPixel(current + width, mask, queue, ref count);
            }
            var w = right - left + 1;
            var h = bottom - top + 1;
            if (w >= 8 && w <= 85 && h >= 8 && h <= 85 && w >= .75 * h && w <= 1.35 * h &&
                count >= .32 * w * h && count <= .77 * w * h)
                yield return new Rectangle(left, top, w, h);
        }
    }

    private static bool HasCloseButton(byte[] rgb, Rectangle bounds, Transform map)
    {
        var hits = 0;
        for (var y = 44; y <= 52; y += 4)
        for (var x = 695; x <= 703; x += 4)
        {
            var point = map.At(x, y);
            if (bounds.Contains(point) &&
                IsCloseRed(rgb, 3 * ((point.Y - bounds.Top) * bounds.Width + point.X - bounds.Left))) hits++;
        }
        return hits >= 5;
    }

    private static bool IsCloseRed(byte[] rgb, int pixel)
    {
        var r = rgb[pixel];
        var g = rgb[pixel + 1];
        var b = rgb[pixel + 2];
        // The Android status bar can darken the upper half of the close button.
        return r >= 120 && g <= 124 && b <= 124 && r - g >= 61 && r - b >= 55 && Math.Abs(g - b) <= 35;
    }

    private static void AddPixel(int index, bool[] mask, int[] queue, ref int count)
    {
        if (!mask[index]) return;
        mask[index] = false;
        queue[count++] = index;
    }

    internal readonly struct Transform
    {
        private readonly double x, y;
        private readonly int[] sampleX, sampleY;

        public Transform(double x, double y, double scale) : this(x, y, scale, null, null) { }

        private Transform(double x, double y, double scale, int[] sampleX, int[] sampleY)
        {
            this.x = x;
            this.y = y;
            Scale = scale;
            this.sampleX = sampleX;
            this.sampleY = sampleY;
        }

        public double Scale { get; }

        public Transform WithCachedCoordinates()
        {
            // The signatures reuse this grid throughout the panel. Use the same rounding as the uncached map.
            var columns = new int[724];
            var rows = new int[480];
            for (var i = 0; i < columns.Length; i++) columns[i] = MapX(i);
            for (var i = 0; i < rows.Length; i++) rows[i] = MapY(i);
            return new Transform(x, y, Scale, columns, rows);
        }

        public Point At(int referenceX, int referenceY) =>
            new Point(sampleX != null && (uint)referenceX < (uint)sampleX.Length ? sampleX[referenceX] : MapX(referenceX),
                sampleY != null && (uint)referenceY < (uint)sampleY.Length ? sampleY[referenceY] : MapY(referenceY));

        private int MapX(int referenceX) => (int)Math.Round(x + (referenceX - CloseX) * Scale);
        private int MapY(int referenceY) => (int)Math.Round(y + (referenceY - CloseY) * Scale);
    }

    private sealed class SaleFrame
    {
        private const byte Ink = 1;
        private const byte Wheat = 2;
        private const byte Gold = 4;
        private const byte Gray = 8;
        private const byte Classified = 16;
        private readonly Rectangle bounds;
        private readonly byte[] rgb;
        private readonly byte[] colors;

        public SaleFrame(byte[] rgb, Rectangle bounds)
        {
            this.bounds = bounds;
            this.rgb = rgb;
            colors = new byte[bounds.Width * bounds.Height];
        }

        private byte GetColors(int index)
        {
            var color = colors[index];
            if ((color & Classified) != 0) return color;

            var position = 3 * index;
            var r = rgb[position];
            var g = rgb[position + 1];
            var b = rgb[position + 2];
            color = Classified;
            if (r < 140 && g < 135 && b < 130) color |= Ink;
            if (r > 204 && g > 154 && b < 119 && g - b > 45 && r - b > 88) color |= Wheat;
            if (r > 190 && g > 130 && b < 110) color |= Gold;
            if (r >= 132 && r <= 242 && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 18)
                color |= Gray;
            colors[index] = color;
            return color;
        }

        public bool HasPublishButton(Transform map) =>
            IsGoldButton(map, 581, 450) || HasDisabledPublishButton(map);

        public bool HasDisabledPublishButton(Transform map) => HasButtonColor(map, 581, 450, Gray);

        public bool IsGoldButton(Transform map, int x, int y) => HasButtonColor(map, x, y, Gold);

        public bool HasThreeStockDigits(Transform map, Point item)
        {
            // A clearly visible three-digit stock count gives room for a full 10-wheat lot.
            // The stock uses white digits over a cream panel. Narrow highlights on the icon are ignored.
            var digits = 0;
            var first = -1;
            var top = 0;
            var bottom = 0;
            for (var x = 151; x <= 241; x++)
            {
                var start = 157;
                var end = 129;
                for (var y = 130; x < 241 && y <= 156; y++)
                {
                    var pixel = map.At(x + item.X, y + item.Y);
                    if (!bounds.Contains(pixel)) continue;
                    var i = 3 * ((pixel.Y - bounds.Top) * bounds.Width + pixel.X - bounds.Left);
                    if (rgb[i] < 233 || rgb[i + 1] < 233 || rgb[i + 2] < 233) continue;
                    start = Math.Min(start, y);
                    end = y;
                }

                if (end > start)
                {
                    if (first < 0)
                    {
                        first = x;
                        top = start;
                        bottom = end;
                    }
                    top = Math.Min(top, start);
                    bottom = Math.Max(bottom, end);
                    continue;
                }

                var width = x - first;
                if (first >= 0 && width >= 5 && width <= 19 && top <= 138 && bottom >= 150 &&
                    bottom - top >= 17) digits++;
                first = -1;
            }
            return digits >= 3;
        }

        public bool IsPriceOne(Transform map)
        {
            var before = new Rectangle(546, 201, 41, 26);
            var after = new Rectangle(601, 201, 7, 19);
            bool Matches(int x) => Match(map, PriceOne, x, 0, out _, before, after, minimumScore: .91,
                beforeInkLimit: .03) >= .91;
            return Matches(0) || Matches(-4) || Matches(4);
        }

        private bool HasButtonColor(Transform map, int x, int y, byte color)
        {
            var hits = 0;
            for (var dy = -12; dy <= 12; dy += 4)
            for (var dx = -12; dx <= 12; dx += 4)
                if (PixelMatches(map.At(x + dx, y + dy), color, true)) hits++;
            return hits >= 13;
        }

        public double Match(Transform map, Shape shape, int x, int y, out int shiftY,
            Rectangle before = default, Rectangle after = default, double minimumScore = 0,
            double beforeInkLimit = .08)
        {
            var best = 0.0;
            shiftY = 0;
            var color = shape.IsWheat ? Wheat : Ink;
            var minimumForeground = Math.Max(0, (int)Math.Ceiling((minimumScore - .45) * (shape.Foreground.Length / 2) / .55 - 1e-9));
            for (var dy = -3; dy <= 3; dy++)
            for (var dx = -3; dx <= 3; dx++)
            {
                var foreground = Fraction(map, shape.Foreground, x + dx, y + dy, color, true, minimumForeground);
                if (foreground < 0 || .55 * foreground + .45 + 1e-9 < Math.Max(best, minimumScore)) continue;
                var score = .55 * foreground + .45 * Fraction(map, shape.Background, x + dx, y + dy, color, false);
                if (score < minimumScore) continue;
                if (score <= best || (!before.IsEmpty && InkFraction(map, before, x + dx, y + dy) > beforeInkLimit) ||
                    (!after.IsEmpty && InkFraction(map, after, x + dx, y + dy) > .19)) continue;
                best = score;
                shiftY = dy;
            }
            return best;
        }

        private double InkFraction(Transform map, Rectangle area, int dx, int dy)
        {
            var ink = 0;
            var samples = 0;
            for (var y = area.Top; y < area.Bottom; y += 2)
            for (var x = area.Left; x < area.Right; x += 2)
            {
                if (PixelMatches(map.At(x + dx, y + dy), Ink, true)) ink++;
                samples++;
            }
            return (double)ink / samples;
        }

        private double Fraction(Transform map, short[] samples, int dx, int dy, byte color, bool present, int minimum = 0)
        {
            var hits = 0;
            var missesRemaining = samples.Length / 2 - minimum;
            for (var i = 0; i < samples.Length; i += 2)
            {
                if (PixelMatches(map.At(samples[i] + dx, samples[i + 1] + dy), color, present)) hits++;
                else if (--missesRemaining < 0) return -1;
            }
            return (2.0 * hits) / samples.Length;
        }

        private bool PixelMatches(Point point, byte color, bool present) =>
            bounds.Contains(point) &&
            ((GetColors((point.Y - bounds.Top) * bounds.Width + point.X - bounds.Left) & color) != 0) == present;
    }

    private sealed class Shape
    {
        public Shape(bool isWheat, short[] foreground, short[] background)
        {
            IsWheat = isWheat;
            Foreground = foreground;
            Background = background;
        }
        public bool IsWheat { get; }
        public short[] Foreground { get; }
        public short[] Background { get; }
    }
}
