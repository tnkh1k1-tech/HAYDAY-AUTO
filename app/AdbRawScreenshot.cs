using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

internal static class AdbRawScreenshot
{
    public static Bitmap Decode(byte[] bytes, CancellationToken token)
    {
        if (bytes.Length < 12) return null;
        var width = BitConverter.ToInt32(bytes, 0);
        var height = BitConverter.ToInt32(bytes, 4);
        var format = BitConverter.ToInt32(bytes, 8);
        // Android screencap returns tightly packed RGBA_8888 or RGBX_8888 rows.
        if (width <= 0 || width > 8192 || height <= 0 || height > 8192 || (format != 1 && format != 2))
            return null;

        var rowBytes = width * 4;
        var headerBytes = bytes.Length - rowBytes * height;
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
