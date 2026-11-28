using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ScrcpyWindow.EnableDpiAwareness();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new TapWindow());
    }
}

internal sealed class TapWindow : Form
{
    private readonly ComboBox devices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly Button detect = ButtonFor("Tìm điện thoại");
    private readonly CheckBox direct = new CheckBox {
        Text = "Bật ghi", Appearance = Appearance.Button, AutoSize = true, Padding = new Padding(4, 0, 4, 0)
    };
    private readonly Button capture = ButtonFor("Chụp màn hình");
    private readonly Button tap = ButtonFor("Thử điểm đã chọn");
    private readonly Button play = ButtonFor("Chạy một lượt");
    private readonly Button stop = ButtonFor("Dừng");
    private readonly Button remove = ButtonFor("Xóa điểm");
    private readonly Button clear = ButtonFor("Xóa hết");
    private readonly NumericUpDown delay = new NumericUpDown {
        Minimum = 250, Maximum = 10000, Increment = 250, Value = 2000, Width = 72
    };
    private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Panel preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(23, 30, 39) };
    private readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 55, Padding = new Padding(10, 8, 10, 0),
        Text = "Đang tìm điện thoại qua ADB…", AutoEllipsis = true };
    private readonly List<Point> points = new List<Point>();
    private Bitmap image;
    private Size pointsSize;
    private Size directSize;
    private IntPtr directWindow;
    private bool markF6Installed;
    private bool markAlternateInstalled;
    private RecordingBadge recordingBadge;
    private CancellationTokenSource active;
    private string Device => devices.SelectedItem as string;
    private bool closing;

    public TapWindow()
    {
        Text = "Hay Day - Kiểm thử chạm qua ADB v3";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1020, 650);
        MinimumSize = new Size(730, 475);
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 82, Padding = new Padding(9, 8, 8, 0) };
        top.Controls.AddRange(new Control[] {
            devices, detect, direct, capture, tap, play, stop,
            new Label { AutoSize = true, Margin = new Padding(7, 7, 0, 0), Text = "Chờ giữa các điểm (ms)" }, delay
        });

        var hint = new Label { Dock = DockStyle.Top, Height = 38, Padding = new Padding(10, 3, 10, 0),
            Text = "Bật ghi, đưa chuột lên điểm trong scrcpy rồi bấm F6 hoặc Ctrl + Shift + M." };
        var side = new Panel { Dock = DockStyle.Right, Width = 210, Padding = new Padding(8, 0, 8, 0) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 43 };
        actions.Controls.AddRange(new Control[] { remove, clear });
        side.Controls.Add(list);
        side.Controls.Add(actions);
        Controls.Add(preview);
        Controls.Add(side);
        Controls.Add(status);
        Controls.Add(hint);
        Controls.Add(top);

        Shown += async (sender, args) => await Run(Detect);
        detect.Click += async (sender, args) => await Run(Detect);
        direct.CheckedChanged += (sender, args) => ChangeDirectRecording();
        capture.Click += async (sender, args) => await Run(CaptureScreen);
        tap.Click += async (sender, args) => await Run(token => Replay(new[] { points[list.SelectedIndex] }, token));
        play.Click += async (sender, args) => await Run(token => Replay(points.ToArray(), token));
        stop.Click += (sender, args) => active?.Cancel();
        clear.Click += (sender, args) => ResetPoints();
        remove.Click += (sender, args) => {
            if (list.SelectedIndex < 0) return;
            points.RemoveAt(list.SelectedIndex);
            RefreshPoints();
        };
        list.SelectedIndexChanged += (sender, args) => { UpdateButtons(); preview.Invalidate(); };
        devices.SelectedIndexChanged += (sender, args) => {
            direct.Checked = false;
            ReplaceImage(null);
            ResetPoints();
            if (Device != null) status.Text = "Đã nhận điện thoại " + Device + ". Mở game rồi bấm Bật ghi.";
        };
        preview.MouseClick += (sender, args) => Mark(args);
        preview.Paint += (sender, args) => DrawPreview(args.Graphics);
        preview.Resize += (sender, args) => preview.Invalidate();
        FormClosing += (sender, args) => {
            closing = true;
            ReleaseDirectRecording();
            recordingBadge?.Dispose();
            active?.Cancel();
            image?.Dispose();
        };
        UpdateButtons();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == ScrcpyWindow.HotKeyMessage)
        {
            var id = message.WParam.ToInt32();
            if ((id == ScrcpyWindow.MarkF6 && markF6Installed) ||
                (id == ScrcpyWindow.MarkAlternate && markAlternateInstalled))
            {
                MarkFromScrcpy(id == ScrcpyWindow.MarkF6 ? "F6" : "Ctrl + Shift + M");
                return;
            }
        }
        base.WndProc(ref message);
    }

    private void ChangeDirectRecording()
    {
        if (direct.Checked)
        {
            markF6Installed = ScrcpyWindow.StartMarkHotKey(Handle, ScrcpyWindow.MarkF6);
            markAlternateInstalled = ScrcpyWindow.StartMarkHotKey(Handle, ScrcpyWindow.MarkAlternate);
            if (!markF6Installed && !markAlternateInstalled)
            {
                direct.Checked = false;
                status.Text = "Không đăng ký được phím ghi. Thoát công cụ ghi khác rồi thử lại hoặc chọn Chụp màn hình.";
                return;
            }

            UpdateRecordingBadge();
            status.Text = "Chọn scrcpy, đặt chuột lên điểm cần ghi rồi bấm phím hiện trên bảng ĐANG GHI.";
        }
        else
        {
            ReleaseDirectRecording();
            direct.Text = "Bật ghi";
            status.Text = "Đã tắt ghi. Các điểm đã ghi vẫn sẵn sàng để chạy.";
        }
    }

    private void ReleaseDirectRecording()
    {
        if (markF6Installed)
            ScrcpyWindow.StopMarkHotKey(Handle, ScrcpyWindow.MarkF6);
        if (markAlternateInstalled)
            ScrcpyWindow.StopMarkHotKey(Handle, ScrcpyWindow.MarkAlternate);
        markF6Installed = markAlternateInstalled = false;
        recordingBadge?.Hide();
        directWindow = IntPtr.Zero;
        directSize = Size.Empty;
    }

    private void UpdateRecordingBadge(string detail = null)
    {
        if (closing || (!markF6Installed && !markAlternateInstalled))
            return;
        var keys = markF6Installed
            ? (markAlternateInstalled ? "F6 hoặc Ctrl + Shift + M" : "F6")
            : "Ctrl + Shift + M";
        direct.Text = "Tắt ghi (" + points.Count + " điểm)";
        if (recordingBadge == null)
            recordingBadge = new RecordingBadge();
        recordingBadge.Display(points.Count, detail ?? keys + " để đánh dấu điểm trong scrcpy.");
    }

    private async void MarkFromScrcpy(string key)
    {
        if (active != null || Device == null || closing)
            return;
        if (!ScrcpyWindow.TryReadCursor(out var window, out var cursor, out var windowSize, out var error))
        {
            status.Text = error;
            UpdateRecordingBadge(error);
            return;
        }
        if (directWindow != IntPtr.Zero && directWindow != window)
        {
            status.Text = "Cửa sổ scrcpy đã đổi. Tắt rồi bật ghi lại.";
            UpdateRecordingBadge(status.Text);
            return;
        }

        await Run(async token => {
            if (directSize.IsEmpty)
            {
                status.Text = "Đang đo kích thước màn hình qua ADB…";
                UpdateRecordingBadge("Đã nhận " + key + ". Đang đo màn hình qua ADB…");
                var frame = await CaptureBitmap(Device, token);
                if (closing) { frame.Dispose(); return; }
                if (points.Count > 0 && frame.Size != pointsSize)
                {
                    frame.Dispose();
                    throw new InvalidOperationException("Màn hình điện thoại đã đổi hướng hoặc kích thước. Xóa các điểm cũ trước.");
                }

                if (!ScreenCoordinates.FromScrcpy(cursor, windowSize, frame.Size).HasValue)
                {
                    frame.Dispose();
                    throw new InvalidOperationException("Cửa sổ và màn hình điện thoại khác hướng, hoặc chuột đang ở ngoài hình game.");
                }

                directSize = frame.Size;
                directWindow = window;
                ReplaceImage(frame);
            }

            var point = ScreenCoordinates.FromScrcpy(cursor, windowSize, directSize);
            if (!point.HasValue)
                throw new InvalidOperationException("Điểm nằm ngoài hình game hoặc hướng màn hình đã đổi.");
            AddPoint(point.Value, directSize);
        }, showRecordingError: true);
    }

    private static Button ButtonFor(string text) =>
        new Button { Text = text, AutoSize = true, Padding = new Padding(4, 0, 4, 0) };

    private async Task Run(Func<CancellationToken, Task> action, bool showRecordingError = false)
    {
        if (active != null)
            return;
        using (var operation = new CancellationTokenSource())
        {
            active = operation;
            UpdateButtons();
            try { await action(operation.Token); }
            catch (OperationCanceledException)
            {
                if (!closing)
                {
                    status.Text = "Đã dừng.";
                    if (showRecordingError) UpdateRecordingBadge();
                }
            }
            catch (Exception error)
            {
                if (!closing)
                {
                    status.Text = error.Message;
                    if (showRecordingError) UpdateRecordingBadge(error.Message);
                }
            }
            finally
            {
                active = null;
                if (!closing) UpdateButtons();
            }
        }
    }

    private async Task Detect(CancellationToken token)
    {
        status.Text = "Đang kiểm tra ADB…";
        var available = await Adb.Devices(token);
        if (closing) return;
        if (available.SequenceEqual(devices.Items.Cast<string>()))
        {
            status.Text = Device != null ? "ADB đã nhận điện thoại " + Device + "."
                : available.Length > 0 ? "Chọn điện thoại đang dùng với scrcpy."
                : "Chưa thấy điện thoại. Kết nối scrcpy hoặc ADB qua Wi-Fi trước.";
            return;
        }
        devices.Items.Clear();
        devices.Items.AddRange(available);
        if (available.Length == 1) devices.SelectedIndex = 0;
        else status.Text = available.Length == 0 ? "Chưa thấy điện thoại. Kết nối scrcpy hoặc ADB qua Wi-Fi trước."
            : "Chọn điện thoại đang dùng với scrcpy.";
    }

    private static async Task<Bitmap> CaptureBitmap(string serial, CancellationToken token)
    {
        var bytes = await Adb.Capture(serial, token);
        using (var stream = new MemoryStream(bytes, false))
        using (var decoded = Image.FromStream(stream, false, true))
            return new Bitmap(decoded);
    }

    private async Task CaptureScreen(CancellationToken token)
    {
        status.Text = "Đang chụp màn hình điện thoại…";
        var frame = await CaptureBitmap(Device, token);
        if (closing) { frame.Dispose(); return; }
        if (points.Count > 0 && frame.Size != pointsSize)
        {
            frame.Dispose();
            throw new InvalidOperationException("Màn hình đã xoay hoặc đổi kích thước. Xóa các điểm cũ rồi chụp lại.");
        }
        ReplaceImage(frame);
        status.Text = "Đã chụp " + frame.Width + " × " + frame.Height + ". Bấm lên ảnh để đánh dấu điểm.";
    }

    private async Task Replay(Point[] sequence, CancellationToken token)
    {
        var serial = Device;
        status.Text = "Đang kiểm tra kích thước màn hình trước khi chạm…";
        using (var current = await CaptureBitmap(serial, token))
        {
            if (current.Size != pointsSize)
                throw new InvalidOperationException("Màn hình đã xoay hoặc đổi kích thước. Hãy chụp và ghi lại điểm.");
        }
        for (var i = 0; i < sequence.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var point = sequence[i];
            status.Text = string.Format(CultureInfo.InvariantCulture, "Đang gửi điểm {0}/{1} ({2}, {3})…",
                i + 1, sequence.Length, point.X, point.Y);
            await Adb.Tap(serial, point.X, point.Y, token);
            status.Text = "ADB đã gửi điểm " + (i + 1) + "/" + sequence.Length + ".";
            if (i + 1 < sequence.Length)
                await Task.Delay((int)delay.Value, token);
        }
        status.Text = "ADB đã gửi đủ " + sequence.Length + " điểm. Xem phản hồi trong scrcpy.";
    }

    private void Mark(MouseEventArgs args)
    {
        if (active != null || image == null || args.Button != MouseButtons.Left)
            return;
        var point = ScreenCoordinates.ToPhone(args.Location, ScreenCoordinates.Fit(preview.ClientSize, image.Size), image.Size);
        if (!point.HasValue)
            return;
        AddPoint(point.Value, image.Size);
    }

    private void AddPoint(Point point, Size screenSize)
    {
        pointsSize = screenSize;
        points.Add(point);
        RefreshPoints();
        list.SelectedIndex = points.Count - 1;
        status.Text = "Đã thêm điểm " + points.Count + " tại (" + point.X + ", " + point.Y + ").";
    }

    private void DrawPreview(Graphics graphics)
    {
        if (image == null)
        {
            TextRenderer.DrawText(graphics, "Chưa có ảnh", Font, preview.ClientRectangle, Color.WhiteSmoke,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var rect = ScreenCoordinates.Fit(preview.ClientSize, image.Size);
        if (rect.IsEmpty) return;
        graphics.DrawImage(image, rect);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            var x = rect.X + (int)((long)point.X * rect.Width / image.Width);
            var y = rect.Y + (int)((long)point.Y * rect.Height / image.Height);
            using (var brush = new SolidBrush(i == list.SelectedIndex ? Color.DarkOrange : Color.MidnightBlue))
                graphics.FillEllipse(brush, x - 12, y - 12, 24, 24);
            TextRenderer.DrawText(graphics, (i + 1).ToString(CultureInfo.InvariantCulture), Font,
                new Rectangle(x - 12, y - 12, 24, 24), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    private void RefreshPoints()
    {
        list.Items.Clear();
        for (var i = 0; i < points.Count; i++)
            list.Items.Add((i + 1) + ". (" + points[i].X + ", " + points[i].Y + ")");
        UpdateRecordingBadge();
        preview.Invalidate();
        UpdateButtons();
    }

    private void ResetPoints()
    {
        points.Clear();
        pointsSize = Size.Empty;
        directWindow = IntPtr.Zero;
        directSize = Size.Empty;
        RefreshPoints();
    }

    private void ReplaceImage(Bitmap replacement)
    {
        image?.Dispose();
        image = replacement;
        preview.Invalidate();
    }

    private void UpdateButtons()
    {
        var idle = active == null;
        var ready = idle && Device != null;
        devices.Enabled = detect.Enabled = delay.Enabled = idle;
        capture.Enabled = direct.Enabled = ready;
        play.Enabled = ready && points.Count > 0;
        clear.Enabled = idle && points.Count > 0;
        tap.Enabled = ready && list.SelectedIndex >= 0;
        remove.Enabled = idle && list.SelectedIndex >= 0;
        stop.Enabled = !idle;
    }
}
