using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Adb
{
    private static readonly Regex SerialPattern = new Regex(@"^[A-Za-z0-9_.:\-\[\]]+$", RegexOptions.CultureInvariant);
    private const int SelectWheatDelayMilliseconds = 120;
    private const int PriceToPublishDelayMilliseconds = 90;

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

    public static Task TapPair(string device, Point first, Point second, CancellationToken token,
        int delayMilliseconds = PriceToPublishDelayMilliseconds) =>
        SendInput(device, " shell \"" + CombineTaps(FormatTap("input", first), FormatTap("input", second),
            delayMilliseconds) + "\"", token);

    public static Task TapWheatListing(string device, Point wheat, Point lower, Point publish, CancellationToken token) =>
        SendInput(device, " shell \"" + WheatListingCommand("input", wheat, lower, publish) + "\"", token);

    private static string WheatListingCommand(string input, Point wheat, Point lower, Point publish) =>
        CombineTaps(CombineTaps(FormatTap(input, wheat), FormatTap(input, lower), SelectWheatDelayMilliseconds),
            FormatTap(input, publish), PriceToPublishDelayMilliseconds);

    private static string CombineTaps(string first, string second, int delayMilliseconds) =>
        first + " && sleep " + (delayMilliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " && " + second;

    private static string FormatTap(string input, Point point) => string.Format(CultureInfo.InvariantCulture,
        "{0} tap {1} {2} >/dev/null 2>&1", input, point.X, point.Y);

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

    internal sealed class TapSession
    {
        private const int DirectStartupTimeoutMilliseconds = 2000;
        private readonly Process process;
        private readonly TouchSession direct;
        private string input = "input";
        public bool UsesInputService => input == "cmd input";
        public bool UsesScrcpyTouch => direct != null;

        private TapSession(Process process) => this.process = process;
        private TapSession(TouchSession direct) => this.direct = direct;

        public static async Task<(TapSession Session, string DirectFallbackReason)> TryOpen(string device,
            CancellationToken token, bool preferScrcpyTouch)
        {
            token.ThrowIfCancellationRequested();
            string directFallbackReason = null;
            if (preferScrcpyTouch)
            {
                using (var startup = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    startup.CancelAfter(DirectStartupTimeoutMilliseconds);
                    try
                    {
                        var touch = await TouchSession.Open(device, startup.Token).ConfigureAwait(false);
                        return (new TapSession(touch), null);
                    }
                    catch (Exception error) when (error is IOException || error is SocketException ||
                        error is InvalidOperationException || error is Win32Exception ||
                        error is TimeoutException || error is OperationCanceledException)
                    {
                        token.ThrowIfCancellationRequested();
                        directFallbackReason = startup.IsCancellationRequested
                            ? "Hết " + DirectStartupTimeoutMilliseconds + " ms chờ mở kênh cảm ứng scrcpy"
                            : error.GetType().Name + " · " + error.Message;
                    }
                }
            }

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
                return (ready ? session : null, directFallbackReason);
            }
            catch (Exception error) when (error is IOException || error is InvalidOperationException || error is Win32Exception)
            {
                token.ThrowIfCancellationRequested();
                return (null, directFallbackReason);
            }
            finally
            {
                if (!ready) session.CloseShell();
            }
        }

        public async Task Tap(Point point, Size phoneSize, CancellationToken token, bool twice = false,
            int repeatDelayMilliseconds = 75)
        {
            if (direct == null)
            {
                var command = TapCommand(point);
                await SendTaps(twice ? CombineTaps(command, command, repeatDelayMilliseconds) : command, token)
                    .ConfigureAwait(false);
                return;
            }
            await direct.Tap(point, phoneSize, token).ConfigureAwait(false);
            if (twice)
                await TapAfter(point, phoneSize, repeatDelayMilliseconds, token).ConfigureAwait(false);
        }

        public async Task TapPair(Point first, Point second, Size phoneSize, CancellationToken token)
        {
            if (direct == null)
            {
                await SendTaps(CombineTaps(TapCommand(first), TapCommand(second), PriceToPublishDelayMilliseconds), token)
                    .ConfigureAwait(false);
                return;
            }
            await direct.Tap(first, phoneSize, token).ConfigureAwait(false);
            await TapAfter(second, phoneSize, PriceToPublishDelayMilliseconds, token).ConfigureAwait(false);
        }

        public async Task TapWheatListing(Point wheat, Point lower, Point publish, Size phoneSize, CancellationToken token)
        {
            if (direct == null)
            {
                await SendTaps(WheatListingCommand(input, wheat, lower, publish), token).ConfigureAwait(false);
                return;
            }
            await direct.Tap(wheat, phoneSize, token).ConfigureAwait(false);
            await TapAfter(lower, phoneSize, SelectWheatDelayMilliseconds, token).ConfigureAwait(false);
            await TapAfter(publish, phoneSize, PriceToPublishDelayMilliseconds, token).ConfigureAwait(false);
        }

        private async Task TapAfter(Point point, Size phoneSize, int milliseconds, CancellationToken token)
        {
            await Task.Delay(milliseconds, token).ConfigureAwait(false);
            await direct.Tap(point, phoneSize, token).ConfigureAwait(false);
        }

        private string TapCommand(Point point) => FormatTap(input, point);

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

        public Task Close()
        {
            if (direct != null) return direct.Close();
            CloseShell();
            return Task.CompletedTask;
        }

        private void CloseShell()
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
