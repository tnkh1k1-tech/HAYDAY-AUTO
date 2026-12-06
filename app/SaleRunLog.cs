using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

internal sealed class SaleRunLog : IDisposable
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private StreamWriter writer;

    private SaleRunLog(StreamWriter writer) => this.writer = writer;

    public static SaleRunLog TryStart(string folder, string action, string logFile = "sale-latest.log")
    {
        try
        {
            Directory.CreateDirectory(folder);
            var stream = new FileStream(Path.Combine(folder, logFile), FileMode.Create,
                FileAccess.Write, FileShare.ReadWrite);
            var log = new SaleRunLog(new StreamWriter(stream, new UTF8Encoding(false)));
            log.Write("Bắt đầu " + action + " · " + DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
            return log;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void Write(string message, Stopwatch duration = null)
    {
        if (writer == null) return;
        try
        {
            var elapsed = clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture);
            var suffix = duration == null ? "" : " · mất " +
                duration.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms";
            writer.WriteLine("+" + elapsed + " ms | " + message + suffix);
            writer.Flush();
        }
        catch (IOException) { Dispose(); }
        catch (UnauthorizedAccessException) { Dispose(); }
    }

    public void Dispose()
    {
        try { writer?.Dispose(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { writer = null; }
    }
}
