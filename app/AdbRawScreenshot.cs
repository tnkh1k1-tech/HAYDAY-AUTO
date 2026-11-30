using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading;

internal static class AdbRawScreenshot
{
    public static Bitmap Decode(byte[] bytes, CancellationToken token) => Decode(bytes, bytes.Length, token);

    public static Bitmap DecodeCompressed(byte[] bytes, CancellationToken token)
    {
        if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return null;
        using (var input = new MemoryStream(bytes, writable: false))
        using (var gzip = new GZipStream(input, CompressionMode.Decompress))
        {
            var header = new byte[12];
            if (Read(gzip, header, 0, token) != header.Length || !TryReadSize(header, out var size))
                return null;

            var raw = new byte[16 + size.Width * size.Height * 4];
            Buffer.BlockCopy(header, 0, raw, 0, header.Length);
            var length = Read(gzip, raw, header.Length, token);
            if (length == raw.Length && gzip.ReadByte() != -1) return null;
            return Decode(raw, length, token);
        }
    }

    private static int Read(Stream input, byte[] bytes, int offset, CancellationToken token)
    {
        while (offset < bytes.Length)
        {
            token.ThrowIfCancellationRequested();
            var count = input.Read(bytes, offset, Math.Min(65536, bytes.Length - offset));
            if (count == 0) break;
            offset += count;
        }
        return offset;
    }

    private static bool TryReadSize(byte[] bytes, out Size size)
    {
        size = Size.Empty;
        if (bytes.Length < 12) return false;
        var width = BitConverter.ToInt32(bytes, 0);
        var height = BitConverter.ToInt32(bytes, 4);
        var format = BitConverter.ToInt32(bytes, 8);
        // Android screencap returns tightly packed RGBA_8888 or RGBX_8888 rows.
        if (width <= 0 || width > 8192 || height <= 0 || height > 8192 || (format != 1 && format != 2))
            return false;
        size = new Size(width, height);
        return true;
    }

    private static Bitmap Decode(byte[] bytes, int length, CancellationToken token)
    {
        if (length < 12 || !TryReadSize(bytes, out var size)) return null;
        var width = size.Width;
        var height = size.Height;
        var rowBytes = width * 4;
        var headerBytes = length - rowBytes * height;
        if (headerBytes != 12 && headerBytes != 16) return null;
        if (headerBytes == 16 && BitConverter.ToUInt32(bytes, 12) > 1) return null;

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        try
        {
            var bitmapData = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly,
                PixelFormat.Format32bppRgb);
            try
            {
                var row = new byte[rowBytes];
                for (var y = 0; y < height; y++)
                {
                    token.ThrowIfCancellationRequested();
                    var offset = headerBytes + y * rowBytes;
                    for (var x = 0; x < rowBytes; x += 4)
                    {
                        row[x] = bytes[offset + x + 2];
                        row[x + 1] = bytes[offset + x + 1];
                        row[x + 2] = bytes[offset + x];
                        row[x + 3] = 255;
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(bitmapData.Scan0, y * bitmapData.Stride), rowBytes);
                }
            }
            finally { bitmap.UnlockBits(bitmapData); }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}
