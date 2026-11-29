using System;
using System.Drawing;
using System.Threading;

internal static class ShopImageResampler
{
    public static byte[] Resize(byte[] bgra, Size source, Size target, CancellationToken token)
    {
        var horizontal = GetWeights(source.Width, target.Width);
        var vertical = GetWeights(source.Height, target.Height);
        var intermediate = new byte[target.Width * source.Height * 3];
        for (var y = 0; y < source.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < target.Width; x++)
            {
                var filter = horizontal[x];
                var input = (y * source.Width + filter.Start) * 4;
                var output = (y * target.Width + x) * 3;
                Filter(bgra, input, 4, filter.Weights, intermediate, output, bgraInput: true);
            }
        }

        var result = new byte[target.Width * target.Height * 3];
        var stride = target.Width * 3;
        for (var y = 0; y < target.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            var filter = vertical[y];
            for (var x = 0; x < target.Width; x++)
                Filter(intermediate, filter.Start * stride + x * 3, stride, filter.Weights,
                    result, y * stride + x * 3, bgraInput: false);
        }
        return result;
    }

    private static void Filter(byte[] input, int start, int stride, double[] weights, byte[] output, int offset, bool bgraInput)
    {
        var first = 0.0;
        var green = 0.0;
        var last = 0.0;
        for (var i = 0; i < weights.Length; i++)
        {
            var position = start + i * stride;
            var weight = weights[i];
            first += input[position] * weight;
            green += input[position + 1] * weight;
            last += input[position + 2] * weight;
        }
        output[offset] = RoundColor(bgraInput ? last : first);
        output[offset + 1] = RoundColor(green);
        output[offset + 2] = RoundColor(bgraInput ? first : last);
    }

    private static byte RoundColor(double value) => (byte)Math.Min(255, (int)(value + .5));

    private static AxisWeights[] GetWeights(int source, int target)
    {
        var result = new AxisWeights[target];
        var scale = (double)source / target;
        var radius = Math.Max(1.0, scale);
        for (var i = 0; i < target; i++)
        {
            var center = (i + .5) * scale;
            var start = Math.Max(0, (int)Math.Floor(center - radius + .5));
            var stop = Math.Min(source, (int)Math.Floor(center + radius + .5));
            var weights = new double[stop - start];
            var total = 0.0;
            for (var j = 0; j < weights.Length; j++)
            {
                weights[j] = Math.Max(0, 1.0 - Math.Abs(start + j + .5 - center) / radius);
                total += weights[j];
            }
            for (var j = 0; j < weights.Length; j++) weights[j] /= total;
            result[i] = new AxisWeights(start, weights);
        }
        return result;
    }

    private readonly struct AxisWeights
    {
        public AxisWeights(int start, double[] weights)
        {
            Start = start;
            Weights = weights;
        }
        public int Start { get; }
        public double[] Weights { get; }
    }
}
