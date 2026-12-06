using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Adb
{
    internal sealed class TouchSession
    {
        private const string ProtocolVersion = "5.0.1";
        private const byte Touch = 2, Down = 0, Up = 1, Move = 2;
        private readonly string serial;
        private readonly string id;
        private readonly string remoteJar;
        private readonly byte[] packet = new byte[32];
        private Process server;
        private TcpClient controller;
        private int port;
        private bool uploadAttempted;

        private TouchSession(string serial)
        {
            this.serial = serial;
            id = (Guid.NewGuid().GetHashCode() & int.MaxValue).ToString("x8", CultureInfo.InvariantCulture);
            remoteJar = "/data/local/tmp/hayday-touch-" + id + ".jar";
        }

        public static async Task<TouchSession> Open(string serial, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var executable = FindScrcpyExecutable();
            var archive = Path.Combine(Path.GetDirectoryName(executable), "scrcpy-server");
            if (!File.Exists(archive) && File.Exists(archive + ".jar")) archive += ".jar";
            if (!File.Exists(archive))
                throw new InvalidOperationException("Không tìm thấy scrcpy-server cạnh scrcpy.exe. Hãy giải nén đầy đủ scrcpy 5.0.1.");

            var session = new TouchSession(serial);
            try
            {
                session.uploadAttempted = true;
                await Run(Target(serial) + " push \"" + archive + "\" " + session.remoteJar, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                // Keep the allocated port even if the user stops while ADB is returning it.
                var reply = await Run(Target(serial) + " forward tcp:0 localabstract:scrcpy_" + session.id, CancellationToken.None)
                    .ConfigureAwait(false);
                if (!int.TryParse(Encoding.UTF8.GetString(reply).Trim(), NumberStyles.None, CultureInfo.InvariantCulture,
                    out session.port) || session.port <= 0 || session.port > 65535)
                    throw new InvalidOperationException("ADB chưa cấp được cổng điều khiển cảm ứng.");

                token.ThrowIfCancellationRequested();
                session.StartServer();
                session.controller = await session.Connect(token).ConfigureAwait(false);
                return session;
            }
            catch
            {
                await session.Close().ConfigureAwait(false);
                throw;
            }
        }

        private static string FindScrcpyExecutable()
        {
            foreach (var process in Process.GetProcessesByName("scrcpy"))
            {
                using (process)
                {
                    try
                    {
                        var path = process.MainModule?.FileName;
                        if (File.Exists(path)) return path;
                    }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }

            var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            foreach (var folder in folders)
            {
                var path = Path.Combine(folder.Trim().Trim('"'), "scrcpy.exe");
                if (File.Exists(path)) return Path.GetFullPath(path);
            }
            throw new InvalidOperationException("Không tìm thấy scrcpy.exe. Hãy mở scrcpy hoặc thêm thư mục scrcpy vào PATH.");
        }

        private void StartServer()
        {
            var arguments = Target(serial) + " shell CLASSPATH=" + remoteJar +
                " app_process / com.genymobile.scrcpy.Server " + ProtocolVersion + " scid=" + id +
                " tunnel_forward=true video=false audio=false control=true send_device_meta=false send_dummy_byte=true" +
                " cleanup=false power_on=false clipboard_autosync=false";
            server = new Process { StartInfo = new ProcessStartInfo {
                FileName = "adb.exe", Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            } };
            server.Start();
            server.BeginOutputReadLine();
            server.BeginErrorReadLine();
        }

        private async Task<TcpClient> Connect(CancellationToken token)
        {
            var clock = Stopwatch.StartNew();
            var marker = new byte[1];
            while (clock.ElapsedMilliseconds < 4500)
            {
                token.ThrowIfCancellationRequested();
                if (server.HasExited) break;
                var client = new TcpClient { NoDelay = true, SendTimeout = 1200 };
                var connected = false;
                try
                {
                    using (var probe = CancellationTokenSource.CreateLinkedTokenSource(token))
                    using (probe.Token.Register(client.Close))
                    {
                        probe.CancelAfter(500);
                        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
                        connected = await client.GetStream().ReadAsync(marker, 0, marker.Length, probe.Token)
                            .ConfigureAwait(false) == 1 && marker[0] == 0;
                        probe.CancelAfter(Timeout.Infinite);
                        connected = connected && !probe.IsCancellationRequested;
                    }
                    token.ThrowIfCancellationRequested();
                    if (connected) return client;
                }
                catch (Exception error) when (error is IOException || error is SocketException ||
                    error is ObjectDisposedException || error is OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                }
                finally
                {
                    if (!connected || token.IsCancellationRequested) client.Close();
                }
                await Task.Delay(70, token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Chưa mở được cảm ứng trực tiếp. Hãy kiểm tra USB và bộ scrcpy 5.0.1.");
        }

        public async Task Tap(Point point, Size phoneSize, CancellationToken token)
        {
            if (!IsTouchSize(phoneSize) || !new Rectangle(Point.Empty, phoneSize).Contains(point))
                throw new InvalidOperationException("Điểm bấm nằm ngoài màn hình điện thoại.");

            token.ThrowIfCancellationRequested();
            var stream = controller.GetStream();
            var finished = false;
            try
            {
                Send(stream, Down, 0, point, phoneSize);
                await Task.Delay(22, token).ConfigureAwait(false);
                finished = true;
            }
            finally
            {
                try { Send(stream, Up, 0, point, phoneSize); }
                catch (IOException) when (!finished) { }
            }
        }

        public Task Drag(RecordedStep step, Size phoneSize, CancellationToken token) =>
            Drag(new[] { step.Path }, step.DurationMilliseconds, phoneSize, token);

        public Task DragTwo(Point[] first, Point[] second, int durationMilliseconds,
            Size phoneSize, CancellationToken token) =>
            Drag(new[] { first, second }, durationMilliseconds, phoneSize, token);

        private async Task Drag(Point[][] paths, int durationMilliseconds, Size phoneSize, CancellationToken token)
        {
            if (paths.Any(path => path.Length < 2) || !IsTouchSize(phoneSize))
                throw new InvalidOperationException("Đường kéo hoặc kích thước màn hình không hợp lệ.");
            var bounds = new Rectangle(Point.Empty, phoneSize);
            foreach (var path in paths)
            foreach (var point in path)
                if (!bounds.Contains(point))
                    throw new InvalidOperationException("Có điểm kéo nằm ngoài màn hình điện thoại.");

            token.ThrowIfCancellationRequested();
            var stream = controller.GetStream();
            var last = new int[paths.Length];
            var ticks = paths.Max(path => path.Length) - 1;
            var pressed = 0;
            var finished = false;
            try
            {
                for (var finger = 0; finger < paths.Length; finger++)
                {
                    pressed++;
                    Send(stream, Down, finger, paths[finger][0], phoneSize);
                }
                if (paths.Length == 2) await Task.Delay(40, token).ConfigureAwait(false);
                var clock = Stopwatch.StartNew();
                var interval = Math.Max(12.0, (double)durationMilliseconds / ticks);
                for (var tick = 1; tick <= ticks; tick++)
                {
                    var remaining = (int)Math.Ceiling(tick * interval - clock.Elapsed.TotalMilliseconds);
                    if (remaining > 0) await Task.Delay(remaining, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    for (var finger = 0; finger < paths.Length; finger++)
                    {
                        var path = paths[finger];
                        var index = (int)((long)tick * (path.Length - 1) / ticks);
                        if (last[finger] == index) continue;
                        last[finger] = index;
                        Send(stream, Move, finger, path[index], phoneSize);
                    }
                }
                finished = true;
            }
            finally
            {
                IOException releaseError = null;
                for (var finger = pressed - 1; finger >= 0; finger--)
                {
                    try { Send(stream, Up, finger, paths[finger][last[finger]], phoneSize); }
                    catch (IOException error) { releaseError = releaseError ?? error; }
                }
                if (finished && releaseError != null)
                    throw new IOException("Chưa nhả được thao tác cảm ứng.", releaseError);
            }
        }

        private static bool IsTouchSize(Size size) =>
            size.Width > 0 && size.Height > 0 && size.Width <= ushort.MaxValue && size.Height <= ushort.MaxValue;

        private void Send(NetworkStream stream, byte action, int finger, Point point, Size screen)
        {
            // scrcpy converts Down and Up on the secondary pointer to Android's pointer actions.
            packet[0] = Touch;
            packet[1] = action;
            WriteBigEndian(2, finger, 8);
            WriteBigEndian(10, point.X, 4);
            WriteBigEndian(14, point.Y, 4);
            WriteBigEndian(18, screen.Width, 2);
            WriteBigEndian(20, screen.Height, 2);
            WriteBigEndian(22, action == Up ? 0 : ushort.MaxValue, 2);
            stream.Write(packet, 0, packet.Length);
        }

        private void WriteBigEndian(int start, int value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                packet[start + i] = (byte)value;
                value >>= 8;
            }
        }

        public async Task Close()
        {
            controller?.Close();
            if (server != null)
            {
                TryKill(server);
                server.Dispose();
            }

            using (var timeout = new CancellationTokenSource(2000))
            {
                var removeForward = port > 0 ? Release(" forward --remove tcp:" + port, timeout.Token) : Task.CompletedTask;
                var removeJar = uploadAttempted ? Release(" shell rm -f " + remoteJar, timeout.Token) : Task.CompletedTask;
                await Task.WhenAll(removeForward, removeJar).ConfigureAwait(false);
            }
        }

        private async Task Release(string arguments, CancellationToken token)
        {
            try { await Run(Target(serial) + arguments, token).ConfigureAwait(false); }
            catch (Exception error) when (error is InvalidOperationException || error is Win32Exception ||
                error is IOException || error is TimeoutException || error is OperationCanceledException) { }
        }
    }
}
