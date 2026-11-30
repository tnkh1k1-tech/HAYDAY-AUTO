using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Adb
{
    private static readonly Regex SerialPattern = new Regex(@"^[A-Za-z0-9_.:\-\[\]]+$", RegexOptions.CultureInvariant);

    public static async Task<string[]> Devices(CancellationToken token)
    {
        var text = Encoding.UTF8.GetString(await Run("devices", token));
        return text.Split('\n')
            .Select(line => line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2 && parts[1] == "device" && SerialPattern.IsMatch(parts[0]))
            .Select(parts => parts[0])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public static Task<byte[]> Capture(string device, CancellationToken token) =>
        Run(Target(device) + " exec-out screencap -p", token);

    public static Task<byte[]> CaptureRaw(string device, CancellationToken token) =>
        Run(Target(device) + " exec-out screencap", token);

    public static Task<byte[]> CaptureCompressedRaw(string device, CancellationToken token) =>
        Run(Target(device) + " exec-out \"screencap | gzip -1 -c\"", token);

    public static async Task<bool> IsUsbDevice(string device, CancellationToken token)
    {
        if (string.IsNullOrEmpty(device)) return false;
        try
        {
            var serial = Encoding.UTF8.GetString(await Run("-d get-serialno", token).ConfigureAwait(false)).Trim();
            return string.Equals(serial, device, StringComparison.Ordinal);
        }
        catch (Exception error) when (error is InvalidOperationException || error is TimeoutException)
        {
            return false;
        }
    }

    public static Task<byte[]> TapAndCapture(string device, int x, int y, CancellationToken token) =>
        Run(Target(device) + string.Format(CultureInfo.InvariantCulture,
            " exec-out \"input tap {0} {1} >/dev/null && sleep 0.04 && exec screencap -p\"", x, y), token);

    public static async Task Tap(string device, int x, int y, CancellationToken token)
    {
        var command = string.Format(CultureInfo.InvariantCulture, " shell input tap {0} {1}", x, y);
        await SendInput(device, command, token);
    }

    public static Task Swipe(string device, int fromX, int fromY, int toX, int toY, int milliseconds,
        CancellationToken token) =>
        SendInput(device, string.Format(CultureInfo.InvariantCulture, " shell input swipe {0} {1} {2} {3} {4}",
            fromX, fromY, toX, toY, milliseconds), token);

    private static async Task SendInput(string device, string command, CancellationToken token)
    {
        var reply = Encoding.UTF8.GetString(await Run(Target(device) + command, token)).Trim();
        if (reply.Length != 0)
            throw new InvalidOperationException("Điện thoại trả lỗi khi thao tác. " + reply);
    }

    private static string Target(string device)
    {
        if (string.IsNullOrEmpty(device) || !SerialPattern.IsMatch(device))
            throw new ArgumentException("Mã thiết bị ADB không hợp lệ.");
        return "-s " + device;
    }

    private static async Task<byte[]> Run(string arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using (var process = new Process { StartInfo = new ProcessStartInfo {
            FileName = "adb.exe", Arguments = arguments, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        } })
        using (var output = new MemoryStream())
        {
            try { process.Start(); }
            catch (Win32Exception error) when (error.NativeErrorCode == 2)
            {
                throw new InvalidOperationException("Không tìm thấy adb.exe. Mở scrcpy qua PowerShell hoặc kiểm tra adb có trong PATH.");
            }

            using (token.Register(() => TryKill(process)))
            {
                var stdout = process.StandardOutput.BaseStream.CopyToAsync(output);
                var stderr = process.StandardError.ReadToEndAsync();
                if (!await Task.Run(() => process.WaitForExit(10000)).ConfigureAwait(false))
                {
                    TryKill(process);
                    throw new TimeoutException("ADB quá thời gian chờ. Kiểm tra lại Wi-Fi và scrcpy.");
                }
                await stdout.ConfigureAwait(false);
                var errorText = (await stderr.ConfigureAwait(false)).Trim();
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(errorText.Length > 0 ? errorText : "ADB báo lỗi " + process.ExitCode + ".");
                if (arguments.Contains(" shell ") && errorText.Length > 0)
                    throw new InvalidOperationException(errorText);
                return output.ToArray();
            }
        }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }

    internal sealed class TapSession : IDisposable
    {
        private readonly Process process;
        private string input = "input";
        public bool UsesInputService => input == "cmd input";

        private TapSession(Process process) => this.process = process;

        public static async Task<TapSession> TryOpen(string device, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var process = new Process { StartInfo = new ProcessStartInfo {
                FileName = "adb.exe", Arguments = Target(device) + " shell -T", UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            } };
            var session = new TapSession(process);
            var ready = false;
            try
            {
                process.Start();
                process.StandardInput.NewLine = "\n";
                process.BeginErrorReadLine();
                // Check support without injecting a touch event.
                var reply = await session.Exchange(
                    "if cmd input help 2>&1 | grep -qF 'tap <x> <y>'; then printf 'direct\\n'; else printf 'ready\\n'; fi",
                    1500, token).ConfigureAwait(false);
                ready = reply == "direct" || reply == "ready";
                if (reply == "direct") session.input = "cmd input";
                return ready ? session : null;
            }
            catch (Exception error) when (error is IOException || error is InvalidOperationException || error is Win32Exception)
            {
                token.ThrowIfCancellationRequested();
                return null;
            }
            finally
            {
                if (!ready) session.Dispose();
            }
        }

        public Task Tap(int x, int y, CancellationToken token, bool twice = false) =>
            SendTaps(twice ? TapCommand(x, y) + " && " + TapCommand(x, y) : TapCommand(x, y), token);

        public Task TapPair(int firstX, int firstY, int secondX, int secondY, CancellationToken token) =>
            SendTaps(TapCommand(firstX, firstY) + " && " + TapCommand(secondX, secondY), token);

        public Task TapWheatListing(Point wheat, Point lower, Point publish, CancellationToken token) =>
            SendTaps(TapCommand(wheat.X, wheat.Y) + " && sleep 0.12 && " + TapCommand(lower.X, lower.Y) +
                " && sleep 0.09 && " + TapCommand(publish.X, publish.Y), token);

        private string TapCommand(int x, int y) => string.Format(CultureInfo.InvariantCulture,
            "{0} tap {1} {2} >/dev/null 2>&1", input, x, y);

        private async Task SendTaps(string sequence, CancellationToken token)
        {
            var command = "if " + sequence + "; then printf 'ok\\n'; else printf 'failed\\n'; fi";
            try
            {
                if (await Exchange(command, 4000, token).ConfigureAwait(false) == "ok") return;
            }
            catch (IOException)
            {
                token.ThrowIfCancellationRequested();
            }

            throw new InvalidOperationException("Phiên ADB chưa xác nhận được cú bấm. Anh xem trạng thái trong scrcpy trước khi chạy lại.");
        }

        private async Task<string> Exchange(string command, int timeout, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (wait.Token.Register(() => TryKill(process)))
            {
                wait.CancelAfter(timeout);
                await process.StandardInput.WriteLineAsync(command).ConfigureAwait(false);
                await process.StandardInput.FlushAsync().ConfigureAwait(false);
                var reply = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return wait.IsCancellationRequested ? null : reply;
            }
        }

        public void Dispose()
        {
            TryKill(process);
            process.Dispose();
        }
    }
}

internal sealed class AdbSaleCapture
{
    private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };
    private bool separateCapture;

    public async Task<byte[]> Tap(string device, int x, int y, CancellationToken token)
    {
        if (separateCapture)
        {
            await Adb.Tap(device, x, y, token);
            return null;
        }

        var captured = await Adb.TapAndCapture(device, x, y, token);
        if (HasPngSignature(captured)) return captured;

        // The tap may have succeeded. The caller will take a fresh picture without repeating it.
        UseSeparateCapture();
        return null;
    }

    public void UseSeparateCapture() => separateCapture = true;

    public static bool HasPngSignature(byte[] bytes) =>
        bytes.Length >= PngSignature.Length && bytes.Take(PngSignature.Length).SequenceEqual(PngSignature);
}
