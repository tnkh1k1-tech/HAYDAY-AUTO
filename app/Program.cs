using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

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
    private static readonly int[] SaleFrameTimes = { 0, 25, 55, 95, 155, 260, 370, 500 };
    private static readonly int[] FastUsbSaleFrameTimes = { 0, 25, 55, 95 };
    private static readonly int[] FastUsbOpenFrameTimes = { 0, 40, 85, 125, 165 };
    private const int ShopReturnDelayMilliseconds = 180;
    private const int ScrcpyMissesBeforeAdb = 2;
    private const int ScrcpyRetryInterval = 5;
    private static readonly int[] AdjustmentFrameTimes = { 0, 40, 95, 160, 240, 340, 480 };
    private static readonly int[] ShopSettleFrameTimes = { 80, 150, 280, 450 };
    private static readonly int[] FarmShopOpenFrameTimes = { 80, 170, 320 };
    private enum SaleReadStep { OpenPanel, SelectWheat, PreparePublish, AdjustQuantity, AdjustPrice, ReturnToShop }

    private readonly ComboBox devices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly Button detect = ButtonFor("Tìm điện thoại");
    private readonly CheckBox direct = new CheckBox {
        Text = "Bật ghi", Appearance = Appearance.Button, AutoSize = true, Padding = new Padding(4, 0, 4, 0)
    };
    private readonly Button capture = ButtonFor("Chụp màn hình");
    private readonly Button tap = ButtonFor("Thử bước đã chọn");
    private readonly Button play = ButtonFor("Chạy một lượt");
    private readonly Button stop = ButtonFor("Dừng");
    private readonly Button remove = ButtonFor("Xóa bước");
    private readonly Button clear = ButtonFor("Xóa hết");
    private readonly Button saveFile = ButtonFor("Lưu bản ghi…");
    private readonly Button openFile = ButtonFor("Mở bản ghi…");
    private readonly Button scanShop = ButtonFor("Quét quầy");
    private readonly Button openEmptySlot = ButtonFor("Mở ô trống");
    private readonly Button sellWheat = ButtonFor("Bán 10 lúa · 1 xu");
    private readonly Button fillShop = ButtonFor("Bán đến khi đầy");
    private readonly Button harvestWheat = ButtonFor("Cào lúa");
    private readonly Button harvestAndPlant = ButtonFor("Cào · gieo");
    private readonly Button harvestAndSell = ButtonFor("Bot cào · trồng · bán");
    private readonly CheckBox harvestTwoFingers = new CheckBox {
        Text = "Thử cào 2 ngón", AutoSize = true, Margin = new Padding(6, 6, 3, 3)
    };
    private readonly CheckBox toolsToggle = new CheckBox {
        Text = "Công cụ", Appearance = Appearance.Button, AutoSize = true, Padding = new Padding(4, 0, 4, 0)
    };
    private readonly Button saveSalePreset = ButtonFor("Lưu mẫu bán");
    private readonly Button runSalePreset = ButtonFor("Chạy mẫu bán");
    private readonly Button saveHarvestPreset = ButtonFor("Lưu mẫu cào lúa");
    private readonly Button chooseSickle = ButtonFor("Mẫu lưỡi liềm");
    private readonly Button chooseWheatSeed = ButtonFor("Mẫu hạt lúa mì");
    private readonly Button chooseFarmShop = ButtonFor("Mẫu quầy");
    private static readonly string BotTemplateFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HayDay-Adb-Test");
    private readonly NumericUpDown delay = new NumericUpDown {
        Minimum = 250, Maximum = 10000, Increment = 250, Value = 2000, Width = 72
    };
    private readonly NumericUpDown saleRepeats = new NumericUpDown {
        Minimum = 1, Maximum = 20, Value = 10, Width = 52, AccessibleName = "Số lượt bán lúa"
    };
    private readonly NumericUpDown salePace = new NumericUpDown {
        Minimum = 1, Maximum = 3, Value = WheatSaleBatch.DefaultPace, Width = 44, AccessibleName = "Nhịp bán lúa"
    };
    private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Panel preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(23, 30, 39) };
    private readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 55, Padding = new Padding(10, 8, 10, 0),
        Text = "Đang tìm điện thoại qua ADB…", AutoEllipsis = true };
    private readonly ToolTip saleDetails = new ToolTip { AutoPopDelay = 15000 };
    private readonly Label recordingStatus = new Label { Dock = DockStyle.Top, Height = 30,
        Padding = new Padding(10, 4, 10, 0), Visible = false, ForeColor = Color.Firebrick };
    private readonly List<RecordedStep> steps = new List<RecordedStep>();
    private readonly RecordingStore recordingStore = new RecordingStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HayDay-Adb-Test", "recording.xml"));
    private readonly RecordingStore salePresetStore = new RecordingStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HayDay-Adb-Test", "sale-preset.xml"));
    private readonly RecordingStore harvestPresetStore = new RecordingStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HayDay-Adb-Test", "harvest-preset.xml"));
    private bool recordingNeedsSave;
    private string pendingBotTemplate;
    private Bitmap image;
    private ShopSlot[] shopPreviewSlots;
    private (WheatSalePanel Panel, Size Size) lastSalePanel;
    private (WheatSalePanel Panel, Size Size) learnedWheatListing;
    private int reusedWheatListings;
    private AdbSaleCapture saleCapture = new AdbSaleCapture();
    private Adb.TapSession saleTapSession;
    private bool triedSaleTapSession;
    private bool preferScrcpySaleTouch;
    private int saleReadPace = WheatSaleBatch.DefaultPace;
    private string saleRawCaptureDevice;
    private bool useCompressedUsbCapture;
    private ScrcpySaleScreen saleScreen;
    private bool selling;
    private IntPtr saleWindowCandidate;
    private bool triedSaleWindowBinding;
    private int fastSaleChecks;
    private int saleFrameMisses;
    private readonly Dictionary<SaleReadStep, int> consecutiveSaleReadMisses = new Dictionary<SaleReadStep, int>();
    private int scrcpyPriceMisses;
    private bool savedPriceSamples;
    private SaleRunLog saleLog;
    private TimeSpan saleSetupTime;
    private readonly Stopwatch saleSweepTime = new Stopwatch();
    private readonly Stopwatch saleShopReturnTime = new Stopwatch();
    private readonly List<(TimeSpan Duration, int AdbFallbacks, bool Collected)> saleLotTimes =
        new List<(TimeSpan Duration, int AdbFallbacks, bool Collected)>();
    private Size recordingSize;
    private Color[] recordingReference;
    private Size directSize;
    private IntPtr directWindow;
    private IntPtr lastScrcpyWindow;
    private bool markF6Installed;
    private bool markAlternateInstalled;
    private bool toggleRecordingInstalled;
    private MouseClickCapture mouseCapture;
    private RecordingBadge recordingBadge;
    private int receivedGestures;
    private bool replaying;
    private bool closeAfterReplay;
    private bool loadingRecording;
    private CancellationTokenSource active;
    private string Device => devices.SelectedItem as string;
    private bool closing;

    public TapWindow()
    {
        Text = "Hay Day - Kiểm thử thao tác qua scrcpy v95";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(900, 500);
        MinimumSize = new Size(730, 430);
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;

        var connection = new FlowLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(9, 8, 8, 4)
        };
        connection.Controls.AddRange(new Control[] { devices, detect, toolsToggle, harvestTwoFingers,
            new Label { AutoSize = true, Margin = new Padding(8, 6, 0, 0), Text = "Nhịp bán ×" }, salePace
        });

        var sales = new FlowLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(9, 0, 8, 4)
        };
        var wheatControls = new FlowLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty
        };
        wheatControls.Controls.AddRange(new Control[] {
            new Label { AutoSize = true, Margin = new Padding(3, 7, 0, 0), Text = "Số lượt" }, saleRepeats, sellWheat
        });
        sales.Controls.AddRange(new Control[] { wheatControls, fillShop, harvestWheat, harvestAndPlant, harvestAndSell, stop });

        var tools = new FlowLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(9, 4, 8, 4), Visible = false
        };
        tools.Controls.AddRange(new Control[] {
            scanShop, openEmptySlot, capture, direct, tap, play,
            new Label { AutoSize = true, Margin = new Padding(7, 7, 0, 0), Text = "Chờ giữa các điểm (ms)" }, delay,
            chooseSickle, chooseWheatSeed, chooseFarmShop
        });

        var hint = new Label { Dock = DockStyle.Top, Height = 38, Padding = new Padding(10, 3, 10, 0), Visible = false,
            Text = "Ctrl + Alt + R để bật hoặc dừng ghi trong scrcpy. Có thể ghi cả bấm và kéo chuột." };
        var side = new Panel { Dock = DockStyle.Right, Width = 248, Padding = new Padding(8, 0, 8, 0), Visible = false };
        var actions = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 152, ColumnCount = 2, RowCount = 4 };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (var row = 0; row < actions.RowCount; row++)
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / actions.RowCount));
        foreach (var button in new[] { openFile, saveFile, remove, clear, saveSalePreset, runSalePreset, saveHarvestPreset })
        {
            button.AutoSize = false;
            button.Dock = DockStyle.Fill;
            actions.Controls.Add(button);
        }
        actions.SetColumnSpan(saveHarvestPreset, 2);
        side.Controls.Add(list);
        side.Controls.Add(actions);
        Controls.Add(preview);
        Controls.Add(side);
        Controls.Add(status);
        Controls.Add(recordingStatus);
        Controls.Add(hint);
        Controls.Add(tools);
        Controls.Add(sales);
        Controls.Add(connection);

        toolsToggle.CheckedChanged += (sender, args) => {
            SuspendLayout();
            tools.Visible = hint.Visible = side.Visible = toolsToggle.Checked;
            ResumeLayout(performLayout: true);
            preview.Invalidate();
        };

        Shown += async (sender, args) => {
            var restored = RestoreRecording();
            delay.ValueChanged += (source, change) => RecordingChanged();
            toggleRecordingInstalled = ScrcpyWindow.StartRecordingHotKey(Handle);
            if (!toggleRecordingInstalled)
                hint.Text = "Ctrl + Alt + R đang bận. Dùng nút Bật ghi và Tắt ghi trong cửa sổ tool.";
            await Run(Detect);
            if (!closing && restored != null) status.Text = restored + " " + status.Text;
        };
        detect.Click += async (sender, args) => await Run(Detect);
        direct.CheckedChanged += async (sender, args) => await ChangeDirectRecording();
        capture.Click += async (sender, args) => await Run(CaptureScreen);
        tap.Click += async (sender, args) => await Run(token => Replay(new[] { steps[list.SelectedIndex] }, token));
        play.Click += async (sender, args) => await Run(token => Replay(steps.ToArray(), token));
        stop.Click += (sender, args) => active?.Cancel();
        saveFile.Click += (sender, args) => SaveNamedRecording();
        openFile.Click += (sender, args) => OpenNamedRecording();
        scanShop.Click += async (sender, args) => await Run(token => CheckShop(false, token));
        openEmptySlot.Click += async (sender, args) => await Run(token => CheckShop(true, token));
        sellWheat.Click += async (sender, args) => await Run(token => RunSale("Bán 10 lúa · 1 xu",
            ct => SellWheat((int)saleRepeats.Value, ct, advanceAfterTap: true), token));
        fillShop.Click += async (sender, args) => await Run(token => RunSale("Bán đến khi đầy", ct => SellWheat(null, ct), token));
        saveSalePreset.Click += (sender, args) => SavePreset(salePresetStore, "bán hàng");
        runSalePreset.Click += async (sender, args) => await Run(token => ReplayPreset(salePresetStore,
            "Chưa có mẫu bán. Mở bản ghi bán hàng rồi bấm Lưu mẫu bán.", token));
        saveHarvestPreset.Click += (sender, args) => SavePreset(harvestPresetStore, "cào lúa");
        harvestWheat.Click += async (sender, args) => await Run(token => ReplayPreset(harvestPresetStore,
            "Chưa có mẫu cào lúa. Ghi hoặc mở bản ghi cào lúa, rồi bấm Lưu mẫu cào lúa.", token, requiresDrag: true));
        chooseSickle.Click += async (sender, args) => await Run(token => CaptureBotTemplate("sickle", "lưỡi liềm", token));
        chooseWheatSeed.Click += async (sender, args) => await Run(token => CaptureBotTemplate("wheat-seed", "hạt lúa mì trong bảng gieo", token));
        chooseFarmShop.Click += async (sender, args) => await Run(token => CaptureBotTemplate("farm-shop", "quầy của anh", token));
        harvestAndPlant.Click += async (sender, args) => await Run(token => RunSale("Cào · gieo",
            ct => RunFarm(ct, sellAfterPlanting: false), token, focusScrcpy: false, preferScrcpyTouch: false));
        harvestAndSell.Click += async (sender, args) => await Run(token => RunSale("Bot cào · trồng · bán",
            ct => RunFarm(ct, sellAfterPlanting: true), token, focusScrcpy: false, preferScrcpyTouch: false));
        clear.Click += (sender, args) => ResetSteps();
        remove.Click += (sender, args) => {
            if (list.SelectedIndex < 0) return;
            steps.RemoveAt(list.SelectedIndex);
            if (steps.Count == 0) recordingReference = null;
            RefreshSteps();
            status.Text = "Đã xóa bước.";
            RecordingChanged();
        };
        list.SelectedIndexChanged += (sender, args) => { UpdateButtons(); preview.Invalidate(); };
        devices.SelectedIndexChanged += (sender, args) => {
            direct.Checked = false;
            lastSalePanel = default;
            saleCapture = new AdbSaleCapture();
            ReplaceImage(null);
            if (Device != null) status.Text = "Đã nhận điện thoại " + Device + ".";
        };
        preview.MouseClick += (sender, args) => Mark(args);
        preview.Paint += (sender, args) => DrawPreview(args.Graphics);
        preview.Resize += (sender, args) => preview.Invalidate();
        FormClosing += (sender, args) => {
            if (replaying)
            {
                args.Cancel = true;
                closeAfterReplay = true;
                active?.Cancel();
                return;
            }
            SaveRecording();
            closing = true;
            if (toggleRecordingInstalled)
                ScrcpyWindow.StopHotKey(Handle, ScrcpyWindow.ToggleRecording);
            toggleRecordingInstalled = false;
            ReleaseDirectRecording();
            recordingBadge?.Dispose();
            saleDetails.Dispose();
            active?.Cancel();
            image?.Dispose();
        };
        UpdateButtons();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == MouseClickCapture.RawInputMessage)
            mouseCapture?.ReadRawMouse(message.LParam);
        if (message.Msg == ScrcpyWindow.HotKeyMessage)
        {
            var id = message.WParam.ToInt32();
            if (id == ScrcpyWindow.ToggleRecording && toggleRecordingInstalled)
            {
                if (!closing && (selling || ContainsFocus || ScrcpyWindow.IsScrcpyActive()))
                {
                    if (replaying || selling) active?.Cancel();
                    else if (direct.Enabled) direct.Checked = !direct.Checked;
                }
                return;
            }
            if ((id == ScrcpyWindow.MarkF6 && markF6Installed) ||
                (id == ScrcpyWindow.MarkAlternate && markAlternateInstalled))
            {
                MarkFromScrcpy(id == ScrcpyWindow.MarkF6 ? "F6" : "Ctrl + Shift + M");
                return;
            }
        }
        base.WndProc(ref message);
    }

    private async Task ChangeDirectRecording()
    {
        if (!direct.Checked)
        {
            var wasRecording = mouseCapture != null;
            ReleaseDirectRecording();
            direct.Text = "Bật ghi";
            if (wasRecording)
            {
                status.Text = "Đã tắt ghi. Các bước đã ghi vẫn sẵn sàng để chạy.";
                SaveRecording();
                ShowRecordingBadge("ĐÃ DỪNG GHI  ·  " + steps.Count + " bước", status.Text, temporary: true);
            }
            return;
        }

        if (Device == null)
        {
            direct.Checked = false;
            status.Text = "Chưa có điện thoại ADB. Kết nối scrcpy rồi bấm Tìm điện thoại.";
            ShowRecordingBadge("CHƯA BẬT GHI", status.Text, temporary: true);
            return;
        }

        direct.Text = "Đang chuẩn bị ghi…";
        status.Text = "Đang lấy kích thước màn hình qua ADB…";
        ShowRecordingBadge("ĐANG CHUẨN BỊ GHI", status.Text);
        await Run(async token => {
            var frame = await CaptureBitmap(Device, token);
            if (closing || token.IsCancellationRequested)
            {
                frame.Dispose();
                token.ThrowIfCancellationRequested();
                return;
            }
            if (steps.Count > 0 && frame.Size != recordingSize)
            {
                frame.Dispose();
                throw new InvalidOperationException("Màn hình điện thoại đã đổi hướng hoặc kích thước. Xóa các điểm cũ trước.");
            }

            directSize = frame.Size;
            if (steps.Count == 0) recordingReference = ScrcpySaleScreen.Sample(frame);
            ReplaceImage(frame);
            receivedGestures = 0;
            mouseCapture = new MouseClickCapture(this, OnMouseGesture);
            markF6Installed = ScrcpyWindow.StartMarkHotKey(Handle, ScrcpyWindow.MarkF6);
            markAlternateInstalled = ScrcpyWindow.StartMarkHotKey(Handle, ScrcpyWindow.MarkAlternate);
            UpdateRecordingBadge();
            status.Text = "Đang ghi bấm và kéo chuột trong hình game ở cửa sổ scrcpy.";
        });

        if (!closing && mouseCapture == null)
        {
            direct.Checked = false;
            ShowRecordingBadge("CHƯA BẬT GHI", status.Text, temporary: true);
        }
    }

    private void ReleaseDirectRecording()
    {
        mouseCapture?.Dispose();
        mouseCapture = null;
        if (markF6Installed)
            ScrcpyWindow.StopHotKey(Handle, ScrcpyWindow.MarkF6);
        if (markAlternateInstalled)
            ScrcpyWindow.StopHotKey(Handle, ScrcpyWindow.MarkAlternate);
        markF6Installed = markAlternateInstalled = false;
        recordingBadge?.Hide();
        recordingStatus.Visible = false;
        directWindow = IntPtr.Zero;
        directSize = Size.Empty;
        UpdateButtons();
    }

    private void UpdateRecordingBadge(string detail = null)
    {
        if (closing || mouseCapture == null)
            return;
        direct.Text = "Tắt ghi";
        var counter = "Đã nhận " + receivedGestures + " thao tác chuột · Đã lưu " + steps.Count + " bước";
        recordingStatus.Text = counter;
        recordingStatus.Visible = true;
        ShowRecordingBadge("ĐANG GHI  ·  " + steps.Count + " bước", detail ?? "Đã nhận " + receivedGestures + " thao tác chuột.");
    }

    private void ShowRecordingBadge(string title, string detail, bool temporary = false)
    {
        if (recordingBadge == null)
            recordingBadge = new RecordingBadge();
        recordingBadge.Display(title, detail, temporary);
    }

    private void OnMouseGesture(RecordedStep gesture)
    {
        if (active != null || mouseCapture == null || closing)
            return;
        receivedGestures++;
        if (!RecordMouseGesture(gesture))
        {
            status.Text = "Đã nhận chuột. Bấm trong vùng hình của cửa sổ scrcpy để lưu điểm.";
            UpdateRecordingBadge(status.Text);
        }
    }

    private void MarkFromScrcpy(string key)
    {
        if (active != null || mouseCapture == null || closing)
            return;
        if (!RecordMouseGesture(new RecordedStep(new[] { Cursor.Position })))
        {
            status.Text = "Đã nhận " + key + ". Đặt chuột trong hình game rồi thử lại.";
            UpdateRecordingBadge(status.Text);
        }
    }

    private bool RecordMouseGesture(RecordedStep gesture)
    {
        if (active != null || mouseCapture == null || closing)
            return false;
        if (!ScrcpyWindow.TryReadPoint(gesture.Start, out var window, out var cursor, out var windowSize))
            return false;
        if (directWindow != IntPtr.Zero && directWindow != window)
        {
            status.Text = "Cửa sổ scrcpy đã đổi. Tắt rồi bật ghi lại.";
            UpdateRecordingBadge(status.Text);
            return true;
        }

        var client = new Rectangle(gesture.Start.X - cursor.X, gesture.Start.Y - cursor.Y, windowSize.Width, windowSize.Height);
        var step = ScreenCoordinates.MapScrcpyGesture(gesture, client, directSize, out var clipped);
        if (step == null)
        {
            status.Text = "Hãy bắt đầu kéo bên trong hình game và giữ nguyên hướng màn hình lúc bật ghi.";
            UpdateRecordingBadge(status.Text);
            return true;
        }
        lastScrcpyWindow = directWindow = window;
        AddStep(step, directSize);
        if (clipped)
        {
            status.Text += " Đã lưu đường kéo đến mép hình game.";
            UpdateRecordingBadge(status.Text);
        }
        return true;
    }

    private static Button ButtonFor(string text) =>
        new Button { Text = text, AutoSize = true, Padding = new Padding(4, 0, 4, 0) };

    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (active != null)
            return;
        using (var operation = new CancellationTokenSource())
        {
            active = operation;
            saleDetails.SetToolTip(status, null);
            UpdateButtons();
            try { await action(operation.Token); }
            catch (OperationCanceledException)
            {
                if (!closing) status.Text = "Đã dừng.";
            }
            catch (Exception error)
            {
                if (!closing) status.Text = error.Message;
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
        const string noDevice = "Chưa thấy điện thoại qua ADB. Kết nối điện thoại rồi bấm Tìm điện thoại.";
        status.Text = "Đang kiểm tra ADB…";
        var available = await Adb.Devices(token);
        if (closing) return;
        if (available.SequenceEqual(devices.Items.Cast<string>()))
        {
            status.Text = Device != null ? "ADB đã nhận điện thoại " + Device + "."
                : available.Length > 0 ? "Chọn điện thoại đang dùng với scrcpy."
                : noDevice;
            return;
        }
        devices.Items.Clear();
        devices.Items.AddRange(available);
        if (available.Length == 1) devices.SelectedIndex = 0;
        else status.Text = available.Length == 0 ? noDevice
            : "Chọn điện thoại đang dùng với scrcpy.";
    }

    private async Task<Bitmap> CaptureBitmap(string serial, CancellationToken token, byte[] captured = null)
    {
        token.ThrowIfCancellationRequested();
        if (captured != null)
        {
            var frame = DecodeScreenshot(captured);
            if (frame != null)
            {
                saleLog?.Write("Đọc ảnh ADB đi kèm cú bấm");
                return await BindSaleWindow(frame, token);
            }
            saleLog?.Write("Ảnh đi kèm cú bấm không đọc được");
            saleCapture.UseSeparateCapture();
        }

        if (saleRawCaptureDevice != null && serial == saleRawCaptureDevice)
        {
            var raw = await CaptureUsbSaleFrame(serial, token);
            if (raw != null) return await BindSaleWindow(raw, token);
            saleRawCaptureDevice = null;
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0) await Task.Delay(80, token);
            var captureClock = saleLog == null ? null : Stopwatch.StartNew();
            var fresh = DecodeScreenshot(await Adb.Capture(serial, token));
            saleLog?.Write("Chụp và giải mã ảnh ADB #" + (attempt + 1) + (fresh == null ? " · lỗi ảnh" : " · OK"), captureClock);
            if (fresh == null) continue;
            return await BindSaleWindow(fresh, token);
        }
        throw new InvalidOperationException("Ảnh chụp từ ADB không đọc được. Anh kiểm tra kết nối điện thoại rồi thử Chụp màn hình.");
    }

    private async Task<Bitmap> CaptureUsbSaleFrame(string serial, CancellationToken token)
    {
        if (useCompressedUsbCapture)
        {
            var compressed = await TryCaptureUsbSaleFrame(serial, token, compressed: true);
            if (compressed != null) return compressed;
            useCompressedUsbCapture = false;
            saleLog?.Write("ADB USB chuyển sang ảnh không nén");
        }
        return await TryCaptureUsbSaleFrame(serial, token, compressed: false);
    }

    private async Task<Bitmap> TryCaptureUsbSaleFrame(string serial, CancellationToken token, bool compressed)
    {
        var clock = Stopwatch.StartNew();
        var mode = compressed ? "gzip" : "không nén";
        try
        {
            var bytes = await (compressed ? Adb.CaptureCompressedRaw(serial, token) : Adb.CaptureRaw(serial, token));
            var frame = await Task.Run(() => compressed ? AdbRawScreenshot.DecodeCompressed(bytes, token) :
                AdbRawScreenshot.Decode(bytes, token), token);
            saleLog?.Write(frame != null ? "Chụp và đọc ảnh ADB USB " + mode + " · " + bytes.Length / 1024 + " KiB" :
                "Định dạng ảnh ADB USB " + mode + " không hợp lệ", clock);
            return frame;
        }
        catch (Exception error) when (error is InvalidOperationException || error is TimeoutException ||
            error is ArgumentException || error is ExternalException || error is IOException || error is InvalidDataException)
        {
            saleLog?.Write("Không đọc được ảnh ADB USB " + mode + " · " + error.GetType().Name, clock);
            return null;
        }
    }

    private async Task<Bitmap> BindSaleWindow(Bitmap fresh, CancellationToken token)
    {
        try
        {
            if (saleWindowCandidate == IntPtr.Zero ||
                (saleScreen != null && saleScreen.PhoneSize == fresh.Size && saleScreen.HasCurrentBounds()))
                return fresh;

            if (!triedSaleWindowBinding)
            {
                triedSaleWindowBinding = true;
                await Task.Delay(60, token);
            }
            saleScreen = ScrcpySaleScreen.TryBind(saleWindowCandidate, fresh, out var reason);
            if (saleScreen != null) consecutiveSaleReadMisses.Clear();
            saleLog?.Write(saleScreen == null
                ? "Chưa đối chiếu được cửa sổ scrcpy · " + reason
                : "Đã đối chiếu cửa sổ scrcpy");
            return fresh;
        }
        catch (Exception error) when (error is ArgumentException || error is ExternalException || error is InvalidOperationException)
        {
            saleScreen = null;
            saleLog?.Write("Không đối chiếu được cửa sổ scrcpy · " + error.GetType().Name);
            return fresh;
        }
        catch
        {
            fresh.Dispose();
            throw;
        }
    }

    private static Bitmap DecodeScreenshot(byte[] bytes)
    {
        if (!AdbSaleCapture.HasPngSignature(bytes)) return null;
        using (var stream = new MemoryStream(bytes, false))
        {
            try
            {
                using (var decoded = Image.FromStream(stream, false, true))
                    return new Bitmap(decoded);
            }
            catch (ArgumentException) { return null; }
            catch (ExternalException) { return null; }
        }
    }

    private async Task CaptureScreen(CancellationToken token)
    {
        status.Text = "Đang chụp màn hình điện thoại…";
        var frame = await CaptureBitmap(Device, token);
        if (closing) { frame.Dispose(); return; }
        if (steps.Count > 0 && frame.Size != recordingSize)
        {
            frame.Dispose();
            throw new InvalidOperationException("Màn hình đã xoay hoặc đổi kích thước. Xóa các điểm cũ rồi chụp lại.");
        }
        ReplaceImage(frame);
        status.Text = "Đã chụp " + frame.Width + " × " + frame.Height + ". Bấm lên ảnh để đánh dấu điểm.";
    }

    private async Task<bool> CheckShop(bool openSlot, CancellationToken token)
    {
        var serial = Device;
        status.Text = "Đang nhận diện các ô trong quầy…";
        var snapshot = await ScanShop(serial, null, token, showPreview: !openSlot);
        if (closing) return false;

        var slots = snapshot.Slots;
        var empty = slots.Where(slot => slot.State == ShopSlotState.Empty).ToArray();
        status.Text = "Ảnh ADB " + snapshot.PhoneSize.Width + "×" + snapshot.PhoneSize.Height + ". Nhận diện " + empty.Length + " ô trống, " +
            slots.Count(slot => slot.State == ShopSlotState.Sold) + " ô đã bán và " +
            slots.Count(slot => slot.State == ShopSlotState.Wheat) + " ô có lúa.";
        if (slots.Length == 0) status.Text += " Hãy mở quầy bán hàng rồi quét lại.";
        if (!openSlot) return false;
        if (empty.Length == 0)
        {
            status.Text += " Chưa xác nhận có ô trống để bán.";
            return false;
        }

        await TapScanPoint(serial, empty[0].Center, snapshot.PhoneSize, ShopSlotDetector.ScanWidth, token);
        if (!closing) status.Text += " Đã bấm vào một ô trống.";
        return true;
    }

    private async Task<ShopSnapshot> ScanShop(string serial, ShopSlot previousSlot, CancellationToken token,
        bool showPreview = false, ShopSlotState searchingFor = ShopSlotState.Empty, byte[] captured = null,
        bool confirmOnly = false, ShopSnapshot previousView = null)
    {
        using (var frame = await CaptureBitmap(serial, token, captured))
        {
            var scanClock = saleLog == null ? null : Stopwatch.StartNew();
            var snapshot = await Task.Run(() => ReadShopSlots(frame, previousSlot, showPreview, searchingFor, token,
                confirmOnly: confirmOnly, previousView: previousView), token);
            if (saleLog != null)
                saleLog.Write("Đọc ô quầy từ ADB · " + snapshot.Slots.Length + " ô" +
                    (confirmOnly && previousSlot != null
                        ? " · xác nhận lô vừa đăng: " + WheatSaleBatch.ConfirmsListing(snapshot, previousSlot)
                        : ""), scanClock);
            if (showPreview && !closing)
            {
                ReplaceImage(new Bitmap(frame));
                shopPreviewSlots = snapshot.Slots;
                preview.Invalidate();
            }
            return snapshot;
        }
    }

    private static ShopSnapshot ReadShopSlots(Bitmap frame, ShopSlot previousSlot, bool showPreview,
        ShopSlotState searchingFor, CancellationToken token, Size? phoneSize = null, bool quickOnly = false,
        bool confirmOnly = false, byte[] normalPixels = null, ShopSnapshot previousView = null, bool preferSoldGrid = false)
    {
        var screen = phoneSize ?? frame.Size;
        var pixels = normalPixels == null ? ReadBgra(frame, token) : null;
        const int width = ShopSlotDetector.ScanWidth;
        var normal = new Size(width, ScanHeight(screen, width));
        normalPixels = normalPixels ?? ShopImageResampler.Resize(pixels, frame.Size, normal, token);
        if (preferSoldGrid)
        {
            var soldGrid = ShopSlotDetector.FindCompleteSoldGrid(normalPixels, normal, token);
            if (soldGrid != null) return new ShopSnapshot(screen, soldGrid, normal, normalPixels);
        }
        var collecting = searchingFor == ShopSlotState.Sold;
        if (!showPreview && previousSlot != null)
        {
            if (quickOnly || previousView?.GridComplete == true)
            {
                var listing = ShopSlotDetector.FindListing(normalPixels, normal, previousSlot, token);
                if (listing == null && quickOnly) return null;
                if (listing != null && previousView != null)
                {
                    var updated = previousView.TryUpdateListing(screen, normal, normalPixels, previousSlot, listing);
                    if (updated != null) return updated;
                }
            }
            var nearby = ShopSlotDetector.FindInPreviousGrid(normalPixels, normal.Width, normal.Height, token, previousSlot)
                .Where(slot => ShopSlotDetector.CanTouch(slot, normal)).ToArray();
            var nearbyView = new ShopSnapshot(screen, nearby, normal, normalPixels);
            if (quickOnly)
                return WheatSaleBatch.ConfirmsListing(nearbyView, previousSlot) ? nearbyView : null;
            if (confirmOnly && WheatSaleBatch.ConfirmsListing(nearbyView, previousSlot)) return nearbyView;
            if ((nearbyView.GridComplete || nearby.Any(slot => slot.State == searchingFor)) &&
                ConfirmsPreviousSlot(nearby, previousSlot, collecting)) return nearbyView;
        }
        if (quickOnly) return null;

        var slots = ShopSlotDetector.Find(normalPixels, normal.Width, normal.Height, token, previousSlot)
            .Where(slot => ShopSlotDetector.CanTouch(slot, normal)).ToArray();

        var confirmable = previousSlot == null || ConfirmsPreviousSlot(slots, previousSlot, collecting);
        var found = slots.Count(slot => slot.State == searchingFor);
        var normalView = new ShopSnapshot(screen, slots, normal, normalPixels);
        if (confirmOnly && previousSlot != null && WheatSaleBatch.ConfirmsListing(normalView, previousSlot)) return normalView;
        if (!showPreview && confirmable && (normalView.GridComplete || found >= (collecting ? 1 : 2)))
            return normalView;

        const int detailWidth = ShopSlotDetector.DetailedScanWidth;
        var detail = new Size(detailWidth, ScanHeight(screen, detailWidth));
        var detailAnchor = previousSlot == null ? null : ShopSlotDetector.Rescale(previousSlot, normal, detail);
        var extra = ShopSlotDetector.Find(
            ShopImageResampler.Resize(pixels ?? ReadBgra(frame, token), frame.Size, detail, token),
            detail.Width, detail.Height, token, detailAnchor);
        var combined = ShopSlotDetector.Combine(slots, extra
            .Select(slot => ShopSlotDetector.Rescale(slot, detail, normal))
            .Where(slot => ShopSlotDetector.CanTouch(slot, normal)));
        return new ShopSnapshot(screen, combined, normal, normalPixels);
    }

    private static bool ConfirmsPreviousSlot(ShopSlot[] slots, ShopSlot previous, bool collecting) =>
        slots.Any(slot => ShopSlotDetector.IsSameSlot(previous, slot) &&
            (collecting ? slot.State == ShopSlotState.Empty : slot.State != ShopSlotState.Empty));

    private static byte[] ReadBgra(Bitmap frame, CancellationToken token)
    {
        var rowSize = frame.Width * 4;
        var pixels = new byte[rowSize * frame.Height];
        var format = frame.PixelFormat == PixelFormat.Format32bppRgb ? PixelFormat.Format32bppRgb : PixelFormat.Format32bppArgb;
        var locked = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.ReadOnly, format);
        try
        {
            for (var y = 0; y < frame.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                Marshal.Copy(IntPtr.Add(locked.Scan0, y * locked.Stride), pixels, y * rowSize, rowSize);
            }
            return pixels;
        }
        finally
        {
            frame.UnlockBits(locked);
        }
    }

    private static int ScanHeight(Size size, int width) =>
        Math.Max(1, (int)Math.Round((double)size.Height * width / size.Width));

    private static byte[] ReadRgb(Bitmap frame, int width, int height, CancellationToken token) =>
        ReadRgb(frame, new Size(width, height), new Rectangle(0, 0, width, height), token);

    private static byte[] ReadRgb(Bitmap frame, Size scanSize, Rectangle region, CancellationToken token)
    {
        using (var scaled = new Bitmap(region.Width, region.Height))
        {
            using (var graphics = Graphics.FromImage(scaled))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.DrawImage(frame, new Rectangle(-region.X, -region.Y, scanSize.Width, scanSize.Height));
            }

            var bgra = ReadBgra(scaled, token);
            var rgb = new byte[region.Width * region.Height * 3];
            for (int input = 0, output = 0; input < bgra.Length; input += 4, output += 3)
            {
                rgb[output] = bgra[input + 2];
                rgb[output + 1] = bgra[input + 1];
                rgb[output + 2] = bgra[input];
            }
            return rgb;
        }
    }

    private static Task TapScanPoint(string serial, Point center, Size phone, int width, CancellationToken token)
    {
        var point = ScanPointToPhone(center, phone, new Size(width, ScanHeight(phone, width)));
        return Adb.Tap(serial, point.X, point.Y, token);
    }

    private async Task<byte[]> TapAndCaptureScanPoint(string serial, Point center, Size phone, int width,
        CancellationToken token)
    {
        var point = ScanPointToPhone(center, phone, new Size(width, ScanHeight(phone, width)));
        if (saleScreen == null && saleRawCaptureDevice != serial)
        {
            var clock = Stopwatch.StartNew();
            var result = await saleCapture.Tap(serial, point.X, point.Y, token);
            saleLog?.Write(result == null ? "ADB gửi cú bấm" : "ADB gửi cú bấm và lấy ảnh", clock);
            return result;
        }
        await TapSalePoint(serial, point, phone, token);
        return null;
    }

    private async Task<Adb.TapSession> GetSaleTapSession(string serial, CancellationToken token)
    {
        if (!triedSaleTapSession && (saleScreen != null || saleRawCaptureDevice == serial))
        {
            triedSaleTapSession = true;
            var setup = Stopwatch.StartNew();
            try
            {
                saleTapSession = await Adb.TapSession.TryOpen(serial, token,
                    preferScrcpyTouch: preferScrcpySaleTouch && saleRawCaptureDevice == serial);
            }
            catch (NullReferenceException error)
            {
                // The optional session is only being prepared here. No tap has been sent yet.
                token.ThrowIfCancellationRequested();
                saleLog?.Write("Không mở được phiên chạm nhanh · " + error, setup);
                saleTapSession = null;
            }
            var transport = saleTapSession?.UsesScrcpyTouch == true ? "Mở kênh cảm ứng scrcpy qua USB" :
                saleTapSession?.UsesInputService == true ? "Mở phiên ADB · cmd input" :
                saleTapSession != null ? "Mở phiên ADB · input" : "Dùng lệnh ADB riêng";
            saleLog?.Write(transport, setup);
        }
        return saleTapSession;
    }

    private async Task TapSalePoint(string serial, Point point, Size phone, CancellationToken token)
    {
        var session = await GetSaleTapSession(serial, token);
        var clock = Stopwatch.StartNew();
        if (session != null) await session.Tap(point, phone, token);
        else await Adb.Tap(serial, point.X, point.Y, token);
        saleLog?.Write(session?.UsesScrcpyTouch == true ? "Đã gửi cú chạm qua scrcpy USB" : "ADB xác nhận gửi cú bấm", clock);
    }

    private static Point ScanPointToPhone(Point point, Size phone, Size scan) =>
        ScreenCoordinates.ToDesktop(point, new Rectangle(Point.Empty, phone), scan);

    private async Task RunSale(string name, Func<CancellationToken, Task> action, CancellationToken token,
        bool focusScrcpy = true, bool preferScrcpyTouch = true)
    {
        selling = true;
        triedSaleTapSession = false;
        preferScrcpySaleTouch = preferScrcpyTouch;
        saleReadPace = (int)salePace.Value;
        triedSaleWindowBinding = false;
        fastSaleChecks = 0;
        saleFrameMisses = 0;
        consecutiveSaleReadMisses.Clear();
        learnedWheatListing = default;
        reusedWheatListings = 0;
        useCompressedUsbCapture = false;
        scrcpyPriceMisses = 0;
        savedPriceSamples = false;
        saleLotTimes.Clear();
        saleDetails.SetToolTip(status, null);
        saleSetupTime = TimeSpan.Zero;
        saleSweepTime.Reset();
        saleShopReturnTime.Reset();
        var windowState = WindowState;
        var minimizedForSale = false;
        var elapsed = Stopwatch.StartNew();
        try
        {
            saleLog = SaleRunLog.TryStart(BotTemplateFolder, "V95 · " + name + " · nhịp bán ×" + saleReadPace);
            var serial = Device;
            if (await Adb.IsUsbDevice(serial, token))
            {
                saleRawCaptureDevice = serial;
                saleLog?.Write("Kết nối USB");
            }
            if (devices.Items.Count == 1)
            {
                saleWindowCandidate = ScrcpyWindow.FindSaleWindow();
                if (focusScrcpy && saleWindowCandidate != IntPtr.Zero && ScrcpyWindow.TryClientBounds(saleWindowCandidate, out var client))
                {
                    ScrcpyWindow.TryFocusWindow(saleWindowCandidate);
                    if (WindowState != FormWindowState.Minimized && Bounds.IntersectsWith(client))
                    {
                        WindowState = FormWindowState.Minimized;
                        minimizedForSale = true;
                    }
                }
            }

            await action(token);
            if (!closing)
            {
                status.Text = status.Text.TrimEnd() + " " + elapsed.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " giây.";
                if (fastSaleChecks > 0)
                    status.Text += " Đã xác nhận qua scrcpy " + fastSaleChecks + " lần.";
                if (saleFrameMisses > 0) status.Text += " Chuyển sang ảnh ADB " + saleFrameMisses + " lần.";
                else if (fastSaleChecks == 0) status.Text += " Dùng ảnh ADB.";
                if (reusedWheatListings > 0) status.Text += " Dùng mẫu bán " + reusedWheatListings + " lô.";
                ShowSaleLotTimes(elapsed.Elapsed);
            }
        }
        catch (Exception error)
        {
            saleLog?.Write("Dừng ở bước đang chạy · " + error);
            throw;
        }
        finally
        {
            saleLog?.Write("Kết thúc · scrcpy xác nhận " + fastSaleChecks + " lần · chuyển sang ADB " + saleFrameMisses + " lần", elapsed);
            saleLog?.Dispose();
            saleLog = null;
            var session = saleTapSession;
            saleTapSession = null;
            saleRawCaptureDevice = null;
            saleScreen = null;
            saleWindowCandidate = IntPtr.Zero;
            selling = false;
            if (minimizedForSale && !closing && WindowState == FormWindowState.Minimized)
                WindowState = windowState;
            if (session != null) await session.Close();
        }
    }

    private void ShowSaleLotTimes(TimeSpan total)
    {
        if (saleLotTimes.Count == 0) return;
        var details = saleLotTimes.Select((lot, i) => "Lô " + (i + 1) + " mất " +
            lot.Duration.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " giây" +
            (lot.Collected ? " · Có thu tiền" : string.Empty) +
            (lot.AdbFallbacks > 0 ? " · Chụp lại ADB " + lot.AdbFallbacks + " lần" : string.Empty)).ToArray();
        var slowest = saleLotTimes.IndexOf(saleLotTimes.OrderByDescending(lot => lot.Duration).First());
        status.Text += " " + details[slowest] + ".";
        string Seconds(TimeSpan duration) => duration.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " giây";
        var lots = TimeSpan.FromTicks(saleLotTimes.Sum(lot => lot.Duration.Ticks));
        var other = total - saleSetupTime - saleSweepTime.Elapsed - lots;
        var summary = new List<string> {
            "Kiểm tra quầy đầu lượt · " + Seconds(saleSetupTime),
            "Kéo ngang tìm ô · " + Seconds(saleSweepTime.Elapsed),
            "Thu tiền và đăng các lô · " + Seconds(lots),
            "Thời gian còn lại · " + Seconds(other)
        };
        if (saleTapSession?.UsesScrcpyTouch == true) summary.Add("Các cú chạm bán hàng đi qua kênh điều khiển scrcpy USB.");
        else if (saleTapSession?.UsesInputService == true) summary.Add("ADB dùng dịch vụ chạm trực tiếp của Android.");
        if (useCompressedUsbCapture) summary.Add("Ảnh ADB USB dùng gzip để giảm dung lượng truyền.");
        summary.AddRange(details);
        saleDetails.SetToolTip(status, string.Join(Environment.NewLine, summary));
    }

    private async Task<T> TryReadSaleScreen<T>(Size expectedSize, Func<Bitmap, Task<T>> read,
        Func<T, bool> confirmed, CancellationToken token, int maxAttempts = int.MaxValue, int[] frameTimes = null,
        Func<T, string> describe = null, Action<Bitmap, T> onLastMiss = null, SaleReadStep? step = null,
        bool preferAdbAfterMisses = false, bool exactFrameTimes = false,
        int scrcpyRetryInterval = ScrcpyRetryInterval) where T : class
    {
        var source = saleScreen;
        if (source == null) return null;
        if (source.PhoneSize != expectedSize)
        {
            saleLog?.Write("Kích thước ảnh scrcpy đã đổi");
            saleScreen = null;
            return null;
        }

        var times = frameTimes ?? SaleFrameTimes;
        var attempts = Math.Min(times.Length, maxAttempts);
        var consecutiveMisses = 0;
        if (step.HasValue && consecutiveSaleReadMisses.TryGetValue(step.Value, out consecutiveMisses) &&
            consecutiveMisses >= ScrcpyMissesBeforeAdb)
        {
            if (preferAdbAfterMisses && consecutiveMisses < ScrcpyMissesBeforeAdb + scrcpyRetryInterval)
            {
                token.ThrowIfCancellationRequested();
                consecutiveSaleReadMisses[step.Value] = consecutiveMisses + 1;
                saleFrameMisses++;
                saleLog?.Write("Ưu tiên ảnh ADB USB · " + step.Value);
                return null;
            }
            attempts = Math.Min(attempts, 5);
        }

        T lastRead = null;
        var clock = Stopwatch.StartNew();
        string reason = null;
        var schedule = WheatSaleBatch.ProbeTimes(times, attempts, exactFrameTimes ? 1 : saleReadPace);
        for (var attempt = 0; attempt < schedule.Count; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var wait = schedule[attempt] - (int)clock.ElapsedMilliseconds;
            if (wait > 0) await Task.Delay(wait, token);
            using (var frame = source.TryCapture(out var captureReason))
            {
                if (frame == null)
                {
                    reason = captureReason;
                    break;
                }
                var result = await read(frame);
                if (result != null && confirmed(result))
                {
                    if (step.HasValue) consecutiveSaleReadMisses.Remove(step.Value);
                    fastSaleChecks++;
                    saleLog?.Write("scrcpy xác nhận ở ảnh #" + (attempt + 1) +
                        (step.HasValue ? " · " + step.Value : ""), clock);
                    return result;
                }
                lastRead = result;
                if (attempt == schedule.Count - 1 && result != null) onLastMiss?.Invoke(frame, result);
            }
        }

        if (reason == null)
        {
            if (step.HasValue)
            {
                var limit = ScrcpyMissesBeforeAdb + scrcpyRetryInterval;
                consecutiveSaleReadMisses[step.Value] = consecutiveMisses < limit
                    ? consecutiveMisses + 1 : ScrcpyMissesBeforeAdb;
            }
            reason = "hết lượt kiểm tra · " + schedule.Count + " ảnh";
        }
        saleFrameMisses++;
        if (saleLog != null && describe != null) reason += " · " + describe(lastRead);
        saleLog?.Write("scrcpy chuyển sang ADB · " + (step.HasValue ? step.Value + " · " : "") + reason, clock);
        return null;
    }

    private Task<ShopSnapshot> TryReadSaleShop(Size size, ShopSlot previous, Func<ShopSnapshot, bool> confirmed,
        CancellationToken token, ShopSlotState searchingFor = ShopSlotState.Empty, ShopSnapshot previousView = null) => TryReadSaleScreen(size,
            frame => Task.Run(() => ReadShopSlots(frame, previous, false, searchingFor, token,
                phoneSize: size, quickOnly: previous != null, previousView: previousView), token), confirmed, token,
            maxAttempts: previous == null ? 2 : SaleFrameTimes.Length,
            step: previous == null ? (SaleReadStep?)null : SaleReadStep.ReturnToShop);

    private async Task SellWheat(int? lotLimit, CancellationToken token, ShopSnapshot verifiedShop = null, bool advanceAfterTap = false)
    {
        var serial = Device;
        if (advanceAfterTap && saleRawCaptureDevice == serial) useCompressedUsbCapture = true;
        var collected = 0;
        var completed = 0;
        var listed = new ShopListingHistory();
        string Progress() => "Đã thu tiền " + collected + (advanceAfterTap ? " ô · Đã gửi lệnh đăng " : " ô · Đã đăng ") + completed +
            (lotLimit.HasValue ? "/" + lotLimit.Value : string.Empty) + " lô. ";

        status.Text = "Đang kiểm tra quầy bán lúa…";
        try
        {
            saleLog?.Write("Kiểm tra đầu lượt · mục tiêu " + (lotLimit?.ToString() ?? "đầy quầy") +
                " · mỗi lô 10 lúa giá 1 xu");
            var setup = Stopwatch.StartNew();
            var start = verifiedShop == null ? await PrepareSaleStart(serial, token, preferSoldGrid: advanceAfterTap) :
                (Panel: (WheatSalePanel)null, Size: verifiedShop.PhoneSize, Shop: verifiedShop);
            saleSetupTime = setup.Elapsed;
            saleLog?.Write("Đã kiểm tra đầu lượt · " + (start.Panel == null ? start.Shop.Slots.Length + " ô" : "đang mở màn hình đặt giá"), setup);
            var view = start.Shop;
            if (start.Panel != null)
            {
                saleLog?.Write("Lô 1 · tiếp tục màn hình đang mở");
                var started = Stopwatch.StartNew();
                var misses = saleFrameMisses;
                var captured = await PublishWheat(serial, (start.Panel, start.Size), Progress(), token, captureAfter: !advanceAfterTap);
                void CountFirstLot()
                {
                    completed++;
                    saleLog?.Write(advanceAfterTap ? "Đã gửi lệnh đăng lô 1 · 10 lúa, 1 xu" : "Xác nhận đã đăng lô 1 · 10 lúa, 1 xu", started);
                    saleLotTimes.Add((started.Elapsed, saleFrameMisses - misses, false));
                }
                if (advanceAfterTap)
                {
                    if (saleRawCaptureDevice == serial) saleShopReturnTime.Restart();
                    CountFirstLot();
                    if (completed == lotLimit)
                    {
                        if (!closing) status.Text = Progress();
                        return;
                    }
                }
                bool HasShop(ShopSnapshot snapshot) => advanceAfterTap ? snapshot.Slots.Length > 0 :
                    snapshot.Slots.Any(slot => slot.State != ShopSlotState.Empty);
                view = await TryReadSaleShop(start.Size, null, HasShop, token, ShopSlotState.Sold);
                for (var attempt = 0; view == null || !HasShop(view); attempt++)
                {
                    if (attempt == WheatSaleBatch.TransitionChecks)
                        throw new InvalidOperationException(advanceAfterTap ? "Chưa đọc được quầy để chọn ô bán tiếp theo." :
                            "Chưa xác nhận được đã trở về quầy sau khi đăng lô đầu tiên.");
                    if (captured == null) await WheatSaleBatch.WaitBeforeTransitionCheck(attempt, token);
                    view = await ScanShop(serial, null, token, searchingFor: ShopSlotState.Sold, captured: captured);
                    captured = null;
                    if (view.PhoneSize != start.Size)
                        throw new InvalidOperationException("Màn hình điện thoại đã đổi kích thước trong lúc bán.");
                }
                if (!advanceAfterTap) CountFirstLot();
            }

            var finalView = await ShopSweep.Run(
                ct => Task.FromResult(view),
                (before, right, ct) => MoveShop(serial, before, right, Progress(), ct),
                (initial, offset, ct) => ProcessShopView(serial, initial, offset, listed, Progress,
                    collected, completed, count => collected = count, count => completed = count, ct,
                    (lotLimit ?? int.MaxValue) - completed, advanceAfterTap),
                token, current => completed == lotLimit || current.Slots.Length == 0, rightFirst: true);

            if (!closing && completed == lotLimit) status.Text = Progress();
            else if (!closing) status.Text = Progress() + (finalView.Slots.Length == 0
                ? "Hãy mở quầy bán hàng rồi thử lại." : "Chưa thấy thêm ô phù hợp để bán trong quầy.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!closing) status.Text = Progress() + "Đã dừng.";
            saleLog?.Write("Đã dừng theo yêu cầu");
        }
        catch (Exception error)
        {
            if (!closing)
                status.Text = Progress() + (error is NullReferenceException && saleLog != null
                    ? "Tool gặp lỗi khi bán. Chi tiết đã ghi vào sale-latest.log."
                    : error.Message);
            saleLog?.Write("Lượt bán dừng vì lỗi · " + error);
        }
        finally
        {
            saleLog?.Write(Progress().TrimEnd());
        }
    }

    private Task<ShopSnapshot> ProcessShopView(string serial, ShopSnapshot view, int offset, ShopListingHistory listed,
        Func<string> progress, int collected, int posted, Action<int> reportCollected, Action<int> reportPosted,
        CancellationToken token, int remaining, bool advanceAfterTap)
    {
        bool Eligible(ShopSlot slot) => listed.CanProcess(slot, offset);
        var lotTime = new Stopwatch();
        var startingMisses = 0;
        var lotCollected = false;
        var lotNumber = posted + 1;
        void Collected()
        {
            lotCollected = true;
            reportCollected(++collected);
        }
        Task<ShopSnapshot> Confirm(ShopSlot slot, CancellationToken ct) =>
            ScanShop(serial, slot, ct, confirmOnly: true);
        async Task<ShopSnapshot> ScanRemaining(ShopSlot previous, CancellationToken ct)
        {
            saleLog?.Write("Tìm ô tiếp theo trong khung");
            var size = view.PhoneSize;
            var searchingFor = previous == null ? ShopSlotState.Sold : ShopSlotState.Empty;
            var current = await TryReadSaleScreen(size,
                frame => Task.Run(() => ReadShopSlots(frame, previous, false, searchingFor, ct, phoneSize: size), ct),
                snapshot => snapshot.GridComplete ||
                    snapshot.Slots.Any(slot => slot.State != ShopSlotState.Wheat && Eligible(slot)), ct, maxAttempts: 1);
            return current ?? await ScanShop(serial, previous, ct, searchingFor: searchingFor);
        }
        return WheatSaleBatch.Run(
            ScanRemaining,
            (slot, before, ct) => {
                startingMisses = saleFrameMisses;
                lotTime.Start();
                saleLog?.Write("Lô " + lotNumber + (slot.State == ShopSlotState.Sold ? " · thu tiền và mở ô bán" : " · mở ô trống"));
                return SellShopSlot(serial, slot, before, progress, Collected, advanceAfterTap, ct);
            },
            count => {
                saleLotTimes.Add((lotTime.Elapsed, saleFrameMisses - startingMisses, lotCollected));
                var message = advanceAfterTap ? "Đã gửi lệnh đăng lô " : "Xác nhận đã đăng lô ";
                saleLog?.Write(message + lotNumber + " · 10 lúa, 1 xu", lotTime);
                lotNumber++;
                lotTime.Reset();
                lotCollected = false;
                reportPosted(posted + count);
            }, token, view, Eligible, slot => listed.Add(slot, offset), remaining, scanAfterAction: Confirm,
            advanceAfterTap: advanceAfterTap);
    }

    private async Task<ShopMove> MoveShop(string serial, ShopSnapshot before, bool revealRight, string progress,
        CancellationToken token)
    {
        saleSweepTime.Start();
        try
        {
            return await FindNextShopView(serial, before, revealRight, progress, token);
        }
        finally
        {
            saleSweepTime.Stop();
        }
    }

    private async Task<ShopMove> FindNextShopView(string serial, ShopSnapshot before, bool revealRight, string progress,
        CancellationToken token)
    {
        status.Text = progress + (revealRight ? "Đang tìm thêm cột bên phải…" : "Đang tìm thêm cột bên trái…");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!ShopSweep.TryGetSwipe(before, revealRight, attempt > 0, out var start, out var end, out var area))
                throw new InvalidOperationException("Chưa xác nhận được vị trí quầy để kéo ngang.");

            var swipeDuration = attempt == 0 ? 320 : 480;
            var from = ScanPointToPhone(start, before.PhoneSize, before.ScanSize);
            var to = ScanPointToPhone(end, before.PhoneSize, before.ScanSize);
            saleLog?.Write("Kéo quầy sang " + (revealRight ? "phải" : "trái") + " #" + (attempt + 1) +
                " · đặt " + swipeDuration + " ms");
            var swipeClock = Stopwatch.StartNew();
            await Adb.Swipe(serial, from.X, from.Y, to.X, to.Y, swipeDuration, token);
            saleLog?.Write("ADB xác nhận lệnh kéo", swipeClock);
            var settle = Stopwatch.StartNew();
            var distance = Math.Abs(start.X - end.X);
            var (after, shift) = await ReadSettledShop(before, area, revealRight, distance, settle, token);
            if (after != null)
            {
                saleLog?.Write("scrcpy đọc quầy sau khi kéo · " + shift + " px", settle);
                if (shift != 0) return new ShopMove(after, shift);
                continue;
            }
            saleLog?.Write("Đọc quầy sau khi kéo qua ADB");

            var remaining = ShopSettleFrameTimes.Last() - (int)settle.ElapsedMilliseconds;
            if (remaining > 0) await Task.Delay(remaining, token);
            after = await ScanShop(serial, null, token, searchingFor: ShopSlotState.Sold);
            if (after.Slots.Length == 0)
            {
                await Task.Delay(300, token);
                after = await ScanShop(serial, null, token, searchingFor: ShopSlotState.Sold);
                if (after.Slots.Length == 0)
                    throw new InvalidOperationException("Chưa xác nhận được quầy sau khi kéo ngang.");
            }
            shift = ShopSweep.MeasureShift(before, after, area, revealRight, distance);
            saleLog?.Write("ADB đọc quầy sau khi kéo · " + shift + " px", settle);
            if (shift != 0) return new ShopMove(after, shift);
        }
        return null;
    }

    private async Task<(ShopSnapshot Snapshot, int Shift)> ReadSettledShop(ShopSnapshot before, Rectangle area,
        bool revealRight, int distance, Stopwatch settle, CancellationToken token)
    {
        var source = saleScreen;
        if (source == null || source.PhoneSize != before.PhoneSize) return default;

        byte[] previous = null;
        foreach (var time in ShopSettleFrameTimes)
        {
            var wait = time - (int)settle.ElapsedMilliseconds;
            if (wait > 0) await Task.Delay(wait, token);
            using (var frame = source.TryCapture(out var reason))
            {
                if (frame == null)
                {
                    saleLog?.Write("Không đọc được scrcpy sau khi kéo · " + reason);
                    break;
                }
                var pixels = await Task.Run(() => ShopImageResampler.Resize(ReadBgra(frame, token), frame.Size,
                    before.ScanSize, token), token);
                var stable = previous != null && ShopSweep.HasSettled(previous, pixels, before.ScanSize.Width, area);
                previous = pixels;
                if (!stable) continue;

                var samePosition = ShopSweep.HasSettled(before.Pixels, pixels, before.ScanSize.Width, area);
                if (samePosition && time != ShopSettleFrameTimes.Last()) continue;
                var view = await Task.Run(() => ReadShopSlots(frame, null, false, ShopSlotState.Sold, token,
                    phoneSize: before.PhoneSize, normalPixels: pixels), token);
                if (view.Slots.Length == 0) continue;
                var shift = ShopSweep.MeasureShift(before, view, area, revealRight, distance);
                if (shift != 0 || samePosition) return (view, shift);
            }
        }
        return default;
    }

    private async Task<ShopSnapshot> SellShopSlot(string serial, ShopSlot slot, ShopSnapshot before, Func<string> progress,
        Action reportCollected, bool advanceAfterTap, CancellationToken token)
    {
        var size = before.PhoneSize;
        var collect = slot.State == ShopSlotState.Sold;
        var fastUsb = advanceAfterTap && saleRawCaptureDevice == serial;
        status.Text = progress() + (collect ? "Đang thu tiền và mở ô bán…" : "Đang mở ô trống tiếp theo…");
        if (fastUsb && saleShopReturnTime.IsRunning)
        {
            var wait = ShopReturnDelayMilliseconds - (int)saleShopReturnTime.ElapsedMilliseconds;
            if (wait > 0)
            {
                saleLog?.Write("Chờ bảng giá đóng trước khi mở ô tiếp theo · " + wait + " ms");
                await Task.Delay(wait, token);
            }
        }
        var screen = await OpenSaleSlot(serial, slot, size, advanceAfterTap, token, retryFromFrame: fastUsb);
        if (screen.Panel == null)
        {
            saleLog?.Write("Bảng giá chưa mở · đọc lại vị trí ô kế tiếp");
            var shop = await ScanShop(serial, slot, token, searchingFor: ShopSlotState.Empty);
            var retry = shop.PhoneSize == size ? shop.Slots.FirstOrDefault(item =>
                (item.State == ShopSlotState.Empty || item.State == ShopSlotState.Sold) &&
                ShopSlotDetector.IsSameSlot(item, slot)) : null;
            if (retry != null) screen = await OpenSaleSlot(serial, retry, size, advanceAfterTap, token, retry: true);
            if (screen.Panel == null)
                throw new InvalidOperationException("Chưa mở được bảng giá của ô kế tiếp.");
            collect |= retry.State == ShopSlotState.Sold;
        }

        if (collect) reportCollected();
        var prefix = progress();
        var captured = await PublishWheat(serial, screen, prefix, token, captureAfter: !advanceAfterTap);
        if (advanceAfterTap)
        {
            if (fastUsb) saleShopReturnTime.Restart();
            return null;
        }
        if (!closing) status.Text = prefix + "Đang kiểm tra lô vừa đăng…";
        saleLog?.Write("Kiểm tra quầy sau khi đăng");
        return await ReadAfterListing(serial, slot, before, captured, token);
    }

    private async Task<(WheatSalePanel Panel, Size Size)> OpenSaleSlot(string serial, ShopSlot slot, Size size,
        bool expectNewPanel, CancellationToken token, bool retryFromFrame = false, bool retry = false)
    {
        var fastUsb = expectNewPanel && saleRawCaptureDevice == serial;
        var (captured, sentPair) = await TapSaleSlot(serial, slot, size, fastUsb, token, retry);
        async Task<bool> RetryOpening(Bitmap frame)
        {
            const int width = ShopSlotDetector.ScanWidth;
            var scan = new Size(width, ScanHeight(size, width));
            var observed = await Task.Run(() =>
            {
                var rgb = ShopImageResampler.Resize(ReadBgra(frame, token), frame.Size, scan, token);
                return ShopSlotDetector.FindSlotToReopen(rgb, scan, slot, token);
            }, token);
            if (observed == null) return false;
            saleLog?.Write(observed.State == ShopSlotState.Empty
                ? "Ảnh vừa đọc thấy ô đã trống · bấm mở bảng giá"
                : "Ảnh vừa đọc thấy ô còn tiền · bấm thu tiền và mở bảng giá");
            await TapSaleSlot(serial, observed, size, fastUsb, token, retry: true);
            return true;
        }
        return await WaitForSalePanel(serial, size, token, captured, requireNewPanel: expectNewPanel,
            allowMissingPanel: sentPair, preferFastUsb: expectNewPanel,
            retryOpening: retryFromFrame ? (Func<Bitmap, Task<bool>>)RetryOpening : null);
    }

    private async Task<(byte[] Captured, bool SentPair)> TapSaleSlot(string serial, ShopSlot slot, Size size,
        bool fastUsb, CancellationToken token, bool retry)
    {
        if (slot.State == ShopSlotState.Sold)
        {
            var width = ShopSlotDetector.ScanWidth;
            var point = ScanPointToPhone(slot.Center, size, new Size(width, ScanHeight(size, width)));
            var session = await GetSaleTapSession(serial, token);
            if (session != null || fastUsb)
            {
                var clock = Stopwatch.StartNew();
                var gap = WheatSaleBatch.CollectToOpenDelay(saleReadPace, fastUsb, retry);
                if (session != null) await session.Tap(point, size, token, twice: true, repeatDelayMilliseconds: gap);
                else await Adb.TapPair(serial, point, point, token, delayMilliseconds: gap);
                saleLog?.Write("Thu tiền và mở ô bán · chờ " + gap + " ms giữa hai cú bấm", clock);
                return (null, true);
            }
            await TapSalePoint(serial, point, size, token);
        }

        var opened = await TapAndCaptureScanPoint(serial, slot.Center, size, ShopSlotDetector.ScanWidth, token);
        return (opened, false);
    }

    private async Task<ShopSnapshot> ReadAfterListing(string serial, ShopSlot slot, ShopSnapshot before, byte[] captured,
        CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var fast = await TryReadSaleShop(before.PhoneSize, slot, snapshot => WheatSaleBatch.ConfirmsListing(snapshot, slot), token,
            previousView: before);
        if (fast != null) return fast;
        if (captured == null) await WheatSaleBatch.WaitBeforeTransitionCheck(0, token, (int)clock.ElapsedMilliseconds);
        return await ScanShop(serial, slot, token, captured: captured, confirmOnly: true, previousView: before);
    }

    private async Task<byte[]> PublishWheat(string serial, (WheatSalePanel Panel, Size Size) screen, string prefix,
        CancellationToken token, bool captureAfter = true)
    {
        var opened = screen;
        var useLearnedListing = !captureAfter && saleRawCaptureDevice == serial && opened.Panel.IsNewListing &&
            opened.Panel.HasBatchStock;
        if (useLearnedListing && learnedWheatListing.Panel != null && learnedWheatListing.Size == screen.Size &&
            SameWheatListing(learnedWheatListing.Panel, opened.Panel))
        {
            var session = await GetSaleTapSession(serial, token);
            var panel = screen.Panel;
            var scan = new Size(WheatSaleDetector.ScanWidth, ScanHeight(screen.Size, WheatSaleDetector.ScanWidth));
            var wheat = ScanPointToPhone(panel.WheatItem.Value, screen.Size, scan);
            var lower = ScanPointToPhone(panel.LowerPrice, screen.Size, scan);
            var publish = ScanPointToPhone(panel.Publish, screen.Size, scan);
            var clock = Stopwatch.StartNew();
            status.Text = prefix + "Đang bán theo mẫu 10 lúa, 1 xu…";
            if (session != null) await session.TapWheatListing(wheat, lower, publish, screen.Size, token);
            else await Adb.TapWheatListing(serial, wheat, lower, publish, token);
            reusedWheatListings++;
            saleLog?.Write("Dùng mẫu · chọn lúa, đặt giá thấp nhất và đưa ra bán" +
                (session == null ? " · một lệnh ADB" : ""), clock);
            return null;
        }

        if (!screen.Panel.WheatSelected)
        {
            if (!screen.Panel.WheatItem.HasValue)
                throw new InvalidOperationException("Chưa nhận diện được Lúa mì trong các ô nguyên liệu đang hiển thị.");
            status.Text = prefix + "Đang chọn Lúa mì…";
            saleLog?.Write("Chọn Lúa mì");
            var selected = await TapAndCaptureScanPoint(serial, screen.Panel.WheatItem.Value, screen.Size,
                WheatSaleDetector.ScanWidth, token);
            screen = await WaitForSalePanel(serial, screen.Size, token, selected, requireWheat: true, preferFastUsb: !captureAfter);
        }
        else if (!screen.Panel.HasReadableQuantity)
        {
            screen = await WaitForSalePanel(serial, screen.Size, token, requireWheat: true, adbOnly: true);
        }
        RequireWheat(screen.Panel);
        var canLearn = useLearnedListing && screen.Panel.CanPublishTenWheat && SameSaleControls(opened.Panel, screen.Panel);

        status.Text = prefix + "Đang kiểm tra số lượng 10 lúa…";
        for (var i = 0; i < 9 && !screen.Panel.QuantityTen && screen.Panel.CanIncreaseQuantity; i++)
        {
            saleLog?.Write("Tăng số lượng #" + (i + 1));
            await TapSaleControl(serial, screen.Panel.QuantityPlus, screen.Size, token);
            screen = await WaitForSalePanel(serial, screen.Size, token, afterAdjustment: true);
            RequireWheat(screen.Panel);
        }
        if (!screen.Panel.QuantityTen)
            throw new InvalidOperationException("Ảnh ADB chưa xác nhận được 10 lúa. Anh xem số lượng trong ô đang mở.");

        if (!screen.Panel.CanPublishTenWheat)
        {
            status.Text = prefix + "Đang chờ nút Đưa ra bán…";
            saleLog?.Write("Đọc lại trạng thái bảng giá · " + DescribeSalePanel(screen.Panel));
            screen = await WaitForSalePanel(serial, screen.Size, token, requirePublishReady: true, preferFastUsb: !captureAfter);
        }

        status.Text = prefix + "Đang kiểm tra giá 1 xu…";
        if (!screen.Panel.PriceOne && screen.Panel.CanLowerPrice)
        {
            if (canLearn && learnedWheatListing.Panel == null)
            {
                var clock = Stopwatch.StartNew();
                await TapSaleControl(serial, screen.Panel.LowerPrice, screen.Size, token);
                screen = await WaitForSalePanel(serial, screen.Size, token, afterAdjustment: true, preferFastUsb: true,
                    requireOneCoin: true);
                var captured = await PublishSalePanel(serial, screen, prefix,
                    "Đã xác nhận mẫu 10 lúa, 1 xu · bấm Đưa ra bán", token, captureAfter);
                if (SameSaleControls(opened.Panel, screen.Panel))
                {
                    learnedWheatListing = opened;
                    saleLog?.Write("Đã kiểm tra và lưu mẫu bán trong lượt này", clock);
                }
                return captured;
            }
            if (!captureAfter && saleRawCaptureDevice == serial)
            {
                var session = await GetSaleTapSession(serial, token);
                var scan = new Size(WheatSaleDetector.ScanWidth, ScanHeight(screen.Size, WheatSaleDetector.ScanWidth));
                var lower = ScanPointToPhone(screen.Panel.LowerPrice, screen.Size, scan);
                var publish = ScanPointToPhone(screen.Panel.Publish, screen.Size, scan);
                var clock = Stopwatch.StartNew();
                status.Text = prefix + "Đang đặt giá 1 xu và đưa ra bán…";
                if (session != null) await session.TapPair(lower, publish, screen.Size, token);
                else await Adb.TapPair(serial, lower, publish, token);
                saleLog?.Write("Gửi cùng lượt · chọn giá thấp nhất và đưa ra bán", clock);
                return null;
            }
            saleLog?.Write("Chọn giá thấp nhất");
            await TapSaleControl(serial, screen.Panel.LowerPrice, screen.Size, token);
            return await PublishSalePanel(serial, screen, prefix,
                "Đã gửi lệnh chọn giá thấp nhất · bấm Đưa ra bán ngay", token, captureAfter);
        }
        for (var i = 0; i < 35 && !screen.Panel.PriceOne && screen.Panel.CanDecreasePrice; i++)
        {
            RequireWheat(screen.Panel);
            saleLog?.Write("Giảm giá từng xu #" + (i + 1));
            await TapSaleControl(serial, screen.Panel.PriceMinus, screen.Size, token);
            screen = await WaitForSalePanel(serial, screen.Size, token, afterAdjustment: true, afterPriceChange: true);
        }
        if (!screen.Panel.CanPublish)
        {
            saleLog?.Write("Không xác nhận được giá 1 xu hoặc nút Đưa ra bán");
            throw new InvalidOperationException("Chưa xác nhận được Lúa mì, số lượng 10 và giá 1 xu cùng lúc.");
        }

        var result = await PublishSalePanel(serial, screen, prefix, "Đã xác nhận 10 lúa, 1 xu · bấm Đưa ra bán", token, captureAfter);
        if (canLearn && learnedWheatListing.Panel == null && SameSaleControls(opened.Panel, screen.Panel))
        {
            learnedWheatListing = opened;
            saleLog?.Write("Đã kiểm tra và lưu mẫu bán trong lượt này");
        }
        return result;
    }

    private static bool SameWheatListing(WheatSalePanel previous, WheatSalePanel current) =>
        previous.WheatItem.HasValue && current.WheatItem.HasValue &&
        NearSaleControl(previous.WheatItem.Value, current.WheatItem.Value) && SameSaleControls(previous, current);

    private static bool SameSaleControls(WheatSalePanel previous, WheatSalePanel current) =>
        NearSaleControl(previous.LowerPrice, current.LowerPrice) && NearSaleControl(previous.Publish, current.Publish) &&
        NearSaleControl(previous.QuantityPlus, current.QuantityPlus);

    private static bool NearSaleControl(Point previous, Point current) =>
        Math.Abs(previous.X - current.X) <= 3 && Math.Abs(previous.Y - current.Y) <= 3;

    private async Task<byte[]> PublishSalePanel(string serial, (WheatSalePanel Panel, Size Size) screen, string prefix,
        string logMessage, CancellationToken token, bool captureAfter)
    {
        token.ThrowIfCancellationRequested();
        status.Text = prefix + "Đang bấm Đưa ra bán…";
        saleLog?.Write(logMessage);
        if (captureAfter)
            return await TapAndCaptureScanPoint(serial, screen.Panel.Publish, screen.Size, WheatSaleDetector.ScanWidth, token);
        await TapSaleControl(serial, screen.Panel.Publish, screen.Size, token);
        return null;
    }

    private static void RequireWheat(WheatSalePanel panel)
    {
        if (!panel.WheatSelected)
            throw new InvalidOperationException("Màn hình chưa xác nhận đang chọn Lúa mì.");
    }

    private Task TapSaleControl(string serial, Point point, Size size, CancellationToken token)
    {
        var width = WheatSaleDetector.ScanWidth;
        return TapSalePoint(serial, ScanPointToPhone(point, size, new Size(width, ScanHeight(size, width))), size, token);
    }

    private static WheatSalePanel ReadSalePanel(Bitmap frame, Size phoneSize, CancellationToken token, WheatSalePanel previous,
        bool knownLayoutOnly, WheatSalePanelReadCache cache, bool selectedRegionOnly, WheatSalePanel verifiedListing)
    {
        var width = WheatSaleDetector.ScanWidth;
        var height = ScanHeight(phoneSize, width);
        var scanSize = new Size(width, height);
        if (selectedRegionOnly && previous != null)
        {
            var bounds = WheatSaleDetector.SelectedPanelBounds(previous.Layout, scanSize);
            if (bounds.Width < 1 || bounds.Height < 1) return null;
            var selectedPixels = ReadRgb(frame, scanSize, bounds, token);
            return WheatSaleDetector.FindSelectedPanel(selectedPixels, bounds, previous.Layout, token);
        }
        var pixels = ReadRgb(frame, width, height, token);
        var reusable = verifiedListing == null ? null : WheatSaleDetector.FindReusableListing(pixels, scanSize, verifiedListing, token);
        return reusable ?? (cache == null ? WheatSaleDetector.Find(pixels, width, height, token, previous, knownLayoutOnly) :
            cache.Read(pixels, scanSize, previous, knownLayoutOnly, token));
    }

    private async Task<(WheatSalePanel Panel, Size Size, ShopSnapshot Shop)> ScanSaleStart(string serial,
        CancellationToken token, bool preferSoldGrid)
    {
        using (var frame = await CaptureBitmap(serial, token))
        {
            var clock = Stopwatch.StartNew();
            var result = await InspectSalePanel(frame, token);
            saleLog?.Write("Kiểm tra bảng giá đầu lượt", clock);
            clock.Restart();
            var shop = result.Panel == null
                ? await Task.Run(() => ReadShopSlots(frame, null, false, ShopSlotState.Sold, token,
                    preferSoldGrid: preferSoldGrid), token)
                : null;
            if (shop != null) saleLog?.Write("Nhận diện quầy đầu lượt · " + shop.Slots.Length + " ô", clock);
            return (result.Panel, result.Size, shop);
        }
    }

    private async Task<(WheatSalePanel Panel, Size Size, ShopSnapshot Shop)> PrepareSaleStart(string serial,
        CancellationToken token, bool preferSoldGrid)
    {
        if (saleRawCaptureDevice != serial) return await ScanSaleStart(serial, token, preferSoldGrid);
        var tapSession = GetSaleTapSession(serial, token);
        var scan = ScanSaleStart(serial, token, preferSoldGrid);
        await Task.WhenAll(scan, tapSession);
        return await scan;
    }

    private async Task<(WheatSalePanel Panel, Size Size)> InspectSalePanel(Bitmap frame, CancellationToken token,
        Size? phoneSize = null, bool useLayoutHint = true, bool knownLayoutOnly = false, WheatSalePanelReadCache cache = null,
        bool selectedRegionOnly = false, WheatSalePanel verifiedListing = null)
    {
        var size = phoneSize ?? frame.Size;
        var layoutHint = useLayoutHint && size == lastSalePanel.Size ? lastSalePanel.Panel : null;
        var panel = await Task.Run(() => ReadSalePanel(frame, size, token, layoutHint, knownLayoutOnly && layoutHint != null,
            cache, selectedRegionOnly, verifiedListing), token);
        if (panel != null) lastSalePanel = (panel, size);
        return (panel, size);
    }

    private async Task<(WheatSalePanel Panel, Size Size)> WaitForSalePanel(string serial, Size expectedSize,
        CancellationToken token, byte[] captured = null, bool requireWheat = false, bool afterAdjustment = false,
        bool adbOnly = false, bool afterPriceChange = false, bool requirePublishReady = false, bool requireNewPanel = false,
        bool allowMissingPanel = false, bool preferFastUsb = false, bool requireOneCoin = false,
        Func<Bitmap, Task<bool>> retryOpening = null)
    {
        var clock = Stopwatch.StartNew();
        var priceMiss = false;
        var savedScrcpySample = false;
        var quickPriceCheck = afterPriceChange && scrcpyPriceMisses >= 2;
        var fastUsb = preferFastUsb && saleRawCaptureDevice == serial;
        var fastOpening = fastUsb && requireNewPanel;
        var fastSelection = fastUsb && requireWheat;
        var verifiedListing = fastOpening && learnedWheatListing.Size == expectedSize ? learnedWheatListing.Panel : null;
        saleLog?.Write(afterPriceChange
            ? "Chờ xác nhận giá 1 xu" + (quickPriceCheck ? " · ưu tiên ADB sau 4 ảnh scrcpy" : "")
            : requirePublishReady ? "Chờ bảng giá sẵn sàng đăng 10 lúa" :
            afterAdjustment ? "Chờ màn hình phản hồi sau khi chỉnh số lượng" :
            requireWheat ? "Kiểm tra lúa mì, số lượng và giá" : "Chờ màn hình đặt giá");
        void CheckPriceMiss(Bitmap frame, WheatSalePanel panel)
        {
            priceMiss = panel.WheatSelected && panel.QuantityTen && panel.PublishEnabled && !panel.PriceOne;
            if (priceMiss && !savedPriceSamples && saleLog != null)
                savedScrcpySample = TrySavePriceSample(frame, panel, expectedSize, "price-scrcpy.png");
        }

        if (!adbOnly)
        {
            var probes = 0;
            var cache = new WheatSalePanelReadCache();
            var step = afterPriceChange ? SaleReadStep.AdjustPrice : afterAdjustment ? SaleReadStep.AdjustQuantity :
                requirePublishReady ? SaleReadStep.PreparePublish : requireWheat ? SaleReadStep.SelectWheat : SaleReadStep.OpenPanel;
            bool Confirm(WheatSalePanel panel)
            {
                if (requireNewPanel) return panel.IsNewListing;
                if (requireOneCoin) return panel.CanPublish;
                if (requirePublishReady) return panel.CanPublishTenWheat;
                if (afterAdjustment) return panel.CanPublish;
                if (fastSelection) return panel.CanContinueAfterSelectingWheat;
                return !requireWheat || (panel.WheatSelected && panel.HasReadableQuantity &&
                    (panel.CanPublish || panel.CanLowerPrice || panel.CanDecreasePrice));
            }
            async Task<WheatSalePanel> ReadScrcpyPanel(Bitmap frame)
            {
                probes++;
                // The final opening frame can discover a layout that has shifted during the transition.
                var knownLayoutOnly = fastOpening ? probes < FastUsbOpenFrameTimes.Length : fastUsb || probes <= 2;
                return (await InspectSalePanel(frame, token, expectedSize, knownLayoutOnly: knownLayoutOnly,
                    cache: cache, selectedRegionOnly: fastSelection, verifiedListing: verifiedListing)).Panel;
            }
            var fastPanel = await TryReadSaleScreen(expectedSize, ReadScrcpyPanel,
                Confirm, token,
                maxAttempts: quickPriceCheck ? 4 : allowMissingPanel ? 6 : int.MaxValue,
                frameTimes: fastOpening ? FastUsbOpenFrameTimes : fastUsb ? FastUsbSaleFrameTimes :
                    afterAdjustment ? AdjustmentFrameTimes : SaleFrameTimes,
                describe: DescribeSalePanel,
                onLastMiss: afterPriceChange ? (Action<Bitmap, WheatSalePanel>)CheckPriceMiss : null,
                step: step,
                preferAdbAfterMisses: fastUsb && (!fastOpening || verifiedListing != null) &&
                    step != SaleReadStep.AdjustPrice && step != SaleReadStep.AdjustQuantity,
                exactFrameTimes: fastOpening,
                scrcpyRetryInterval: fastOpening ? 2 : ScrcpyRetryInterval);
            if (cache.ReusedReads > 0)
                saleLog?.Write("Dùng lại nhận diện bảng giá · " + cache.ReusedReads + " ảnh trùng");
            if (fastPanel != null)
            {
                if (afterPriceChange) scrcpyPriceMisses = 0;
                return (fastPanel, expectedSize);
            }
        }

        var needsQuantity = requireWheat || afterAdjustment || requirePublishReady;
        var uncertainReads = 0;
        var checks = requireNewPanel || allowMissingPanel ? 2 : afterAdjustment ? 4 : WheatSaleBatch.TransitionChecks;
        for (var attempt = 0; attempt < checks; attempt++)
        {
            if (captured == null)
            {
                if (afterAdjustment)
                {
                    var wait = attempt == 0 ? 125 - (int)clock.ElapsedMilliseconds : 200;
                    if (wait > 0) await Task.Delay(wait, token);
                }
                else
                    await WheatSaleBatch.WaitBeforeTransitionCheck(attempt, token, attempt == 0 ? (int)clock.ElapsedMilliseconds : 0);
            }

            using (var frame = await CaptureBitmap(serial, token, captured))
            {
                captured = null;
                if (frame.Size != expectedSize)
                    throw new InvalidOperationException("Màn hình điện thoại đã đổi kích thước trong lúc bán.");
                var hasLayout = fastSelection && lastSalePanel.Size == frame.Size && lastSalePanel.Panel != null;
                var screen = hasLayout ? await InspectSalePanel(frame, token, selectedRegionOnly: true) : default;
                if (screen.Panel?.CanContinueAfterSelectingWheat != true)
                    screen = await InspectSalePanel(frame, token, useLayoutHint: !needsQuantity);
                saleLog?.Write("Đọc màn hình đặt giá từ ADB #" + (attempt + 1) +
                    " · " + DescribeSalePanel(screen.Panel), clock);
                if (screen.Panel == null)
                {
                    if (retryOpening != null && await retryOpening(frame))
                    {
                        retryOpening = null;
                        checks = Math.Max(checks, attempt + 2);
                    }
                    continue;
                }
                if (needsQuantity && !screen.Panel.WheatSelected) continue;
                if (requireNewPanel)
                {
                    if (screen.Panel.IsNewListing) return screen;
                    continue;
                }
                if (requireOneCoin)
                {
                    if (screen.Panel.CanPublish) return screen;
                    continue;
                }
                if (requirePublishReady)
                {
                    if (screen.Panel.CanPublishTenWheat) return screen;
                    continue;
                }
                if (fastSelection && screen.Panel.HasReadableQuantity)
                {
                    if (screen.Panel.CanContinueAfterSelectingWheat) return screen;
                    continue;
                }
                if (afterPriceChange && screen.Panel.HasReadableQuantity)
                {
                    scrcpyPriceMisses = priceMiss && screen.Panel.CanPublish ? scrcpyPriceMisses + 1 : 0;
                    if (savedScrcpySample && screen.Panel.CanPublish)
                    {
                        savedPriceSamples = TrySavePriceSample(frame, screen.Panel, expectedSize, "price-adb.png");
                        if (savedPriceSamples) saleLog?.Write("Đã lưu cặp ảnh vùng giá · price-scrcpy.png + price-adb.png");
                    }
                }
                if (!needsQuantity || screen.Panel.HasReadableQuantity) return screen;

                // The item title can settle before its numeric label. Check another ADB frame before stopping.
                if (++uncertainReads == 2 || attempt == checks - 1)
                {
                    if (!closing) ReplaceImage(new Bitmap(frame));
                    throw new InvalidOperationException("Ảnh ADB chưa xác nhận được 10 lúa. Anh xem số lượng trong ô đang mở.");
                }
            }
        }
        if (requireNewPanel || allowMissingPanel) return default;
        if (requireOneCoin)
            throw new InvalidOperationException("Chưa xác nhận được giá 1 xu để lưu mẫu bán. Anh kiểm tra ô đang mở.");
        if (requirePublishReady || fastSelection)
            throw new InvalidOperationException("Sau khi đọc lại, bảng giá vẫn chưa sẵn sàng để đăng 10 lúa. Anh xem ô đang mở trong scrcpy.");
        throw new InvalidOperationException(needsQuantity
            ? "Đã bấm chọn Lúa mì nhưng chưa xác nhận được mặt hàng trên màn hình đặt giá."
            : "Chưa nhận diện được màn hình đặt hàng bán. Anh kiểm tra quầy trong scrcpy.");
    }

    private static string DescribeSalePanel(WheatSalePanel panel) => panel == null
        ? "chưa nhận diện được bảng giá"
        : "lúa=" + panel.WheatSelected + " · đủ 10=" + panel.QuantityTen + " · giá 1 xu=" + panel.PriceOne +
            " · nút đăng=" + panel.PublishEnabled + " · nút tăng số lượng=" + panel.CanIncreaseQuantity;

    private static bool TrySavePriceSample(Bitmap frame, WheatSalePanel panel, Size phoneSize, string fileName)
    {
        var width = WheatSaleDetector.ScanWidth;
        var scan = new Size(width, ScanHeight(phoneSize, width));
        var bounds = new Rectangle(Point.Empty, frame.Size);
        var topLeft = ScreenCoordinates.ToDesktop(panel.Layout.At(545, 193), bounds, scan);
        var bottomRight = ScreenCoordinates.ToDesktop(panel.Layout.At(638, 232), bounds, scan);
        var price = Rectangle.Intersect(bounds, Rectangle.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y));
        if (price.Width < 1 || price.Height < 1) return false;
        try
        {
            using (var crop = frame.Clone(price, PixelFormat.Format32bppArgb))
                crop.Save(Path.Combine(BotTemplateFolder, fileName), ImageFormat.Png);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ExternalException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private Task Replay(RecordedStep[] sequence, CancellationToken token) =>
        Replay(sequence, recordingSize, (int)delay.Value, token);

    private async Task Replay(RecordedStep[] sequence, Size screenSize, int delayMilliseconds, CancellationToken token,
        Color[] referenceFrame = null, bool phoneTouch = false)
    {
        direct.Checked = false;
        recordingBadge?.Hide();
        replaying = true;
        try
        {
            await ReplaySteps(sequence, screenSize, delayMilliseconds, token, referenceFrame, phoneTouch);
        }
        finally
        {
            replaying = false;
            if (closeAfterReplay)
                BeginInvoke(new MethodInvoker(Close));
        }
    }

    private async Task ReplaySteps(RecordedStep[] sequence, Size screenSize, int delayMilliseconds,
        CancellationToken token, Color[] referenceFrame, bool phoneTouch)
    {
        var serial = Device;
        status.Text = "Đang kiểm tra kích thước màn hình trước khi chạy…";
        using (var current = await CaptureBitmap(serial, token))
        {
            if (current.Size != screenSize)
                throw new InvalidOperationException("Màn hình đã xoay hoặc đổi kích thước. Hãy trở về hướng đã dùng khi ghi.");
            if (referenceFrame != null && !ScreenCoordinates.FramesMatch(referenceFrame, ScrcpySaleScreen.Sample(current)))
                throw new InvalidOperationException("Khung ruộng hiện tại khác lúc ghi. Đưa ruộng về đúng vị trí và mức zoom rồi bấm Cào lúa lại.");
        }
        var window = IntPtr.Zero;
        Adb.TouchSession touch = null;
        if (sequence.Any(step => step.IsDrag))
        {
            if (phoneTouch)
            {
                status.Text = "Đang mở điều khiển cảm ứng trực tiếp…";
                touch = await Adb.TouchSession.Open(serial, token);
            }
            else
            {
                window = ScrcpyWindow.FocusForReplay(lastScrcpyWindow);
                await Task.Delay(150, token);
            }
        }
        try
        {
            for (var i = 0; i < sequence.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var step = sequence[i];
                status.Text = string.Format(CultureInfo.InvariantCulture, "Đang chạy bước {0}/{1}…", i + 1, sequence.Length);
                if (!step.IsDrag) await Adb.Tap(serial, step.Start.X, step.Start.Y, token);
                else if (touch != null) await touch.Drag(step, screenSize, token);
                else await MouseDragReplay.Play(window, screenSize, step, token);
                if (i + 1 < sequence.Length)
                    await Task.Delay(delayMilliseconds, token);
            }
            status.Text = "Đã chạy đủ " + sequence.Length + " bước. Xem phản hồi trong scrcpy.";
        }
        finally
        {
            if (touch != null) await touch.Close();
        }
    }

    private void Mark(MouseEventArgs args)
    {
        if (!toolsToggle.Checked || active != null || image == null || shopPreviewSlots != null || args.Button != MouseButtons.Left)
            return;
        var point = ScreenCoordinates.ToPhone(args.Location, ScreenCoordinates.Fit(preview.ClientSize, image.Size), image.Size);
        if (!point.HasValue)
            return;
        if (pendingBotTemplate != null)
        {
            SaveBotTemplate(point.Value);
            return;
        }
        AddStep(new RecordedStep(new[] { point.Value }), image.Size);
    }

    private void AddStep(RecordedStep step, Size screenSize)
    {
        recordingSize = screenSize;
        steps.Add(step);
        RefreshSteps();
        list.SelectedIndex = steps.Count - 1;
        status.Text = "Đã ghi bước " + steps.Count + ". " + DescribeStep(step) + ".";
        RecordingChanged();
    }

    private static string BotTemplatePath(string name) => Path.Combine(BotTemplateFolder, "bot-" + name + ".png");

    private async Task CaptureBotTemplate(string name, string label, CancellationToken token)
    {
        var frame = await CaptureBitmap(Device, token);
        if (closing) { frame.Dispose(); return; }
        ReplaceImage(frame);
        pendingBotTemplate = name;
        status.Text = "Bấm vào giữa " + label + " trên ảnh vừa chụp để lưu mẫu.";
    }

    private void SaveBotTemplate(Point phonePoint)
    {
        var size = new Size(FarmVision.Width, ScanHeight(image.Size, FarmVision.Width));
        var point = ScreenCoordinates.ToPhone(phonePoint, new Rectangle(Point.Empty, image.Size), size).Value;
        var radius = pendingBotTemplate == "farm-shop" ? 24 : 13;
        var bounds = new Rectangle(point.X - radius, point.Y - radius, radius * 2 + 1, radius * 2 + 1);
        if (!new Rectangle(Point.Empty, size).Contains(bounds))
        {
            status.Text = "Mẫu sát mép ảnh. Hãy đưa vật cần lưu vào trong màn hình rồi chụp mẫu lại.";
            return;
        }

        try
        {
            var rgb = ReadRgb(image, size.Width, size.Height, CancellationToken.None);
            using (var template = new Bitmap(bounds.Width, bounds.Height))
            {
                for (var y = 0; y < bounds.Height; y++)
                for (var x = 0; x < bounds.Width; x++)
                {
                    var i = ((bounds.Top + y) * size.Width + bounds.Left + x) * 3;
                    template.SetPixel(x, y, Color.FromArgb(rgb[i], rgb[i + 1], rgb[i + 2]));
                }
                Directory.CreateDirectory(BotTemplateFolder);
                var path = BotTemplatePath(pendingBotTemplate);
                var temporary = path + ".tmp";
                try
                {
                    template.Save(temporary, ImageFormat.Png);
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            pendingBotTemplate = null;
            status.Text = "Đã lưu mẫu hình cho bot.";
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ExternalException)
        {
            status.Text = "Chưa lưu được mẫu hình. " + error.Message;
        }
    }

    private static FarmFrame LoadBotTemplate(string name, CancellationToken token)
    {
        var path = BotTemplatePath(name);
        if (!File.Exists(path)) return null;
        try
        {
            using (var image = new Bitmap(path))
                return new FarmFrame(image.Size, ReadRgb(image, image.Width, image.Height, token));
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
            error is ArgumentException || error is ExternalException)
        {
            return null;
        }
    }

    private async Task<(FarmFrame Frame, Size PhoneSize)> ReadFarm(string serial, CancellationToken token,
        Size? expectedSize = null)
    {
        using (var source = await CaptureBitmap(serial, token))
        {
            if (expectedSize.HasValue && source.Size != expectedSize.Value)
                throw new InvalidOperationException("Màn hình đã đổi hướng hoặc kích thước trong lúc bot chạy.");
            return (await Task.Run(() => ReadFarmFrame(source, token), token), source.Size);
        }
    }

    private static FarmFrame ReadFarmFrame(Bitmap frame, CancellationToken token)
    {
        var height = ScanHeight(frame.Size, FarmVision.Width);
        return new FarmFrame(new Size(FarmVision.Width, height), ReadRgb(frame, FarmVision.Width, height, token));
    }

    private async Task RunFarm(CancellationToken token, bool sellAfterPlanting)
    {
        status.Text = "Bot đang mở điều khiển cảm ứng trực tiếp…";
        var touch = await Adb.TouchSession.Open(Device, token);
        try { await RunFarm(touch, token, sellAfterPlanting); }
        finally { await touch.Close(); }
    }

    private async Task RunFarm(Adb.TouchSession touch, CancellationToken token, bool sellAfterPlanting)
    {
        var sickle = LoadBotTemplate("sickle", token);
        var seed = LoadBotTemplate("wheat-seed", token);
        var shop = sellAfterPlanting ? LoadBotTemplate("farm-shop", token) : null;
        var serial = Device;
        var lotLimit = (int)saleRepeats.Value;
        status.Text = "Bot đang đọc hình ruộng…";
        var start = await ReadFarm(serial, token);
        if (start.PhoneSize.Width <= start.PhoneSize.Height)
            throw new InvalidOperationException("Mở Hay Day ở màn hình ngang trên điện thoại rồi chạy bot lại.");
        var current = start.Frame;
        var harvested = new List<Rectangle>();
        var cameraOffset = Point.Empty;
        var tryTwoFingers = harvestTwoFingers.Checked;
        var cleanupAttempted = false;
        var harvestResult = "";
        var shopAnchor = sellAfterPlanting ? await LocateFarmShop(current, shop, token) : null;
        if (sellAfterPlanting)
            saleLog?.Write(shopAnchor.HasValue ? "Đã lưu vị trí quầy trên ảnh đầu lượt" : "Chưa xác định được vị trí quầy trên ảnh đầu lượt");
        var plan = await Task.Run(() => FarmVision.PlanHarvest(current, token), token);
        if (plan == null)
        {
            var bare = await Task.Run(() => FarmPlantingVision.PlanBareField(current, token), token);
            if (bare == null)
            {
                status.Text = "Bot chưa thấy cụm lúa chín hoặc đất trống đủ rõ trong khung ruộng.";
                return;
            }
            plan = await Task.Run(() => FarmVision.PlanHarvest(current, token, bare.Areas, combinePatches: true), token);
        }
        for (var pass = 0; ; pass++)
        {
            if (plan == null && harvested.Count > 0)
            {
                status.Text = "Bot đang quét lại ruộng sau lượt cào…";
                var harvestedAreas = harvested.ToArray();
                var (settled, tracked) = await WaitForFarmToSettle(serial, start.PhoneSize, current, cameraOffset,
                    harvestedAreas, token, waitBeforePlanting: false);
                var restoredView = await RestoreFarmView(serial, start.PhoneSize, start.Frame, settled,
                    harvestedAreas, tracked, token);
                if (!restoredView.Offset.HasValue)
                    throw new InvalidOperationException("Bot chưa tìm lại được mốc ruộng để kiểm tra lúa chín còn sót.");

                current = restoredView.Frame;
                cameraOffset = restoredView.Offset.Value;
                var checkedFields = FarmViewAlignment.MoveAreas(harvestedAreas, cameraOffset, current.Bounds);
                plan = await Task.Run(() => FarmVision.PlanHarvest(current, token, checkedFields, combinePatches: true), token);
                if (plan == null && !FarmViewAlignment.IsAtAnchor(cameraOffset))
                    throw new InvalidOperationException("Bot chưa đưa được các mép ruộng vào khung để kiểm tra lúa còn sót.");
                if (plan == null)
                    saleLog?.Write("Đã quét lại các mép ruộng ở mốc đầu lượt trước khi chuyển sang gieo");
            }
            if (plan == null) break;
            if (plan.IsCleanup && cleanupAttempted)
                throw new InvalidOperationException("Vẫn thấy lúa chín sau một lượt cào bù. Bot dừng trước khi gieo.");
            cleanupAttempted |= plan.IsCleanup;

            var fields = plan.Areas;
            var toTap = ScanPointToPhone(plan.Start, start.PhoneSize, current.Size);
            status.Text = plan.IsCleanup ? "Bot đang gom lúa còn sót vào một lượt cào bù…" :
                "Bot đang tìm lưỡi liềm ở cụm lúa chín…";
            await Adb.Tap(serial, toTap.X, toTap.Y, token);

            Point? tool = null;
            var pickerOffset = Point.Empty;
            (Point Tool, Point Offset)? previousMatch = null;
            for (var attempt = 0; attempt < 6 && !tool.HasValue; attempt++)
            {
                await Task.Delay(attempt == 0 ? 120 : previousMatch.HasValue ? 110 : 180, token);
                var panel = await ReadFarm(serial, token, start.PhoneSize);
                var offset = await FindFarmOffset(current, panel.Frame, fields, token) ??
                    await FindFarmAnchorOffset(current, panel.Frame, fields, token);
                if (!offset.HasValue)
                {
                    previousMatch = null;
                    continue;
                }
                var before = FarmViewAlignment.MoveFrame(current, offset.Value);
                var nearCrop = new Rectangle(FarmViewAlignment.Move(plan.Start, offset.Value), new Size(1, 1));
                nearCrop.Inflate(110, 85);
                var match = await Task.Run(() => FarmAutoTargets.FindSickle(before, panel.Frame, nearCrop, token) ??
                    (sickle == null ? (Point?)null : FarmVision.FindTemplate(panel.Frame, sickle, nearCrop, token)), token);
                if (!match.HasValue)
                {
                    previousMatch = null;
                    continue;
                }
                if (previousMatch.HasValue && PickerIsStable(previousMatch.Value, match.Value, offset.Value))
                {
                    tool = match.Value;
                    pickerOffset = offset.Value;
                }
                previousMatch = (match.Value, offset.Value);
            }
            if (!tool.HasValue)
                throw new InvalidOperationException(previousMatch.HasValue
                    ? "Camera hoặc lưỡi liềm còn dịch chuyển. Bot chưa bắt đầu kéo cào."
                    : "Bot chưa nhận diện được lưỡi liềm ở ô vừa chọn trong khung ruộng.");

            Point[] ToPhone(Point[] points) =>
                points.Select(point => ScanPointToPhone(point, start.PhoneSize, current.Size)).ToArray();
            var dual = !plan.IsCleanup && tryTwoFingers && tool.Value.X > 0 && tool.Value.X < current.Size.Width - 1
                ? FarmVision.BuildTwoFingerHarvestSweep(plan, current.Size, pickerOffset) : null;
            if (dual.HasValue)
            {
                tryTwoFingers = false;
                status.Text = "Bot đang thử cào hai ngón…";
                var left = ToPhone(FarmVision.InterpolateSweep(new Point(tool.Value.X - 1, tool.Value.Y), dual.Value.Left));
                var right = ToPhone(FarmVision.InterpolateSweep(new Point(tool.Value.X + 1, tool.Value.Y), dual.Value.Right));
                var dragTime = Stopwatch.StartNew();
                await touch.DragTwo(left, right, (Math.Max(left.Length, right.Length) - 1) * 16, start.PhoneSize, token);
                saleLog?.Write("Cào thử hai ngón · " + left.Length + " và " + right.Length + " điểm kéo", dragTime);
            }
            else
            {
                var corners = FarmVision.BuildHarvestSweep(plan, current.Size, pickerOffset);
                if (corners.Length == 0)
                    throw new InvalidOperationException("Cụm lúa còn sót đã dịch ra khỏi khung khi mở lưỡi liềm.");
                var path = ToPhone(FarmVision.InterpolateSweep(tool.Value, corners));
                saleLog?.Write((plan.IsCleanup ? "Cào bù một lượt · " + fields.Length + " vùng" : "Cào lúa") + " · lượt " + (pass + 1) +
                    " · " + path.Length + " điểm kéo");
                await touch.Drag(new RecordedStep(path, (path.Length - 1) * 16), start.PhoneSize, token);
            }

            var verified = false;
            FarmFrame lastFrame = null;
            Point? lastOffset = null;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await Task.Delay(attempt == 0 ? 180 : 250, token);
                var after = await ReadFarm(serial, token, start.PhoneSize);
                var offset = await FindFarmOffset(current, after.Frame, fields, token) ??
                    await FindFarmAnchorOffset(current, after.Frame, fields, token);
                lastFrame = after.Frame;
                lastOffset = offset;
                if (!offset.HasValue) continue;
                var back = new Point(-offset.Value.X, -offset.Value.Y);
                var commonView = FarmViewAlignment.VisibleInReference(after.Frame.Bounds, offset.Value);
                var aligned = FarmViewAlignment.MoveFrame(after.Frame, back);
                if (!fields.Any(field => FarmVision.WasHarvested(current, aligned,
                    Rectangle.Intersect(field, commonView), plan.IsCleanup))) continue;
                if (dual.HasValue)
                {
                    var center = FarmVision.Center(fields[0]).X;
                    var left = Rectangle.FromLTRB(fields[0].Left, fields[0].Top, center - 4, fields[0].Bottom);
                    var right = Rectangle.FromLTRB(center + 4, fields[0].Top, fields[0].Right, fields[0].Bottom);
                    var both = FarmVision.WasHarvested(current, aligned, Rectangle.Intersect(left, commonView)) &&
                        FarmVision.WasHarvested(current, aligned, Rectangle.Intersect(right, commonView));
                    harvestResult = both ? "Lúa đã giảm ở cả hai dải. " : "Đã thử hai ngón và quét lại ô còn sót. ";
                    saleLog?.Write(harvestResult.TrimEnd());
                }
                harvested.AddRange(FarmViewAlignment.MoveAreas(fields,
                    new Point(-cameraOffset.X, -cameraOffset.Y), start.Frame.Bounds));
                cameraOffset = FarmViewAlignment.Move(cameraOffset, offset.Value);
                current = after.Frame;
                verified = true;
                break;
            }
            if (!verified && dual.HasValue)
            {
                var (recovered, offset) = await RestoreFarmView(serial, start.PhoneSize, current, lastFrame, fields, lastOffset, token);
                if (!FarmViewAlignment.IsAtAnchor(offset))
                    throw new InvalidOperationException("Cào hai ngón làm đổi khung ruộng. Đưa ruộng về góc cũ rồi bỏ chọn Thử cào 2 ngón để chạy lại.");

                var visibleFields = FarmViewAlignment.MoveAreas(fields, offset.Value, recovered.Bounds);
                plan = await Task.Run(() => FarmVision.PlanHarvest(recovered, token, visibleFields, combinePatches: true), token);
                if (plan == null)
                    throw new InvalidOperationException("Bot chưa xác nhận được lúa đã cào sau lượt thử hai ngón.");

                harvested.AddRange(FarmViewAlignment.MoveAreas(fields,
                    new Point(-cameraOffset.X, -cameraOffset.Y), start.Frame.Bounds));
                current = recovered;
                cameraOffset = FarmViewAlignment.Move(cameraOffset, offset.Value);
                harvestResult = "Đã chuyển sang cào một ngón. ";
                saleLog?.Write("Không xác nhận được lượt hai ngón · cào bù một lượt bằng một ngón");
                continue;
            }
            if (!verified) throw new InvalidOperationException("Bot chưa xác nhận được cụm lúa đã cào, nên chưa chuyển sang gieo.");
            plan = null;
        }
        var fieldsInStart = harvested.ToArray();
        current = await ReplantWheat(serial, touch, start.PhoneSize, start.Frame, current, cameraOffset, fieldsInStart, seed, token);
        var restored = await RestoreFarmView(serial, start.PhoneSize, start.Frame, current, fieldsInStart, null, token);
        var farmMessage = FarmViewAlignment.IsAtAnchor(restored.Offset) ? "" : " Camera chưa về đúng mốc ban đầu.";
        if (tryTwoFingers) harvestResult = "Ruộng chưa đủ rộng để thử hai ngón. ";
        if (!sellAfterPlanting)
        {
            status.Text = harvestResult + "Đã xác nhận gieo lúa trên phần ruộng vừa kiểm tra." + farmMessage;
            return;
        }

        ShopSnapshot view = null;
        if (shopAnchor.HasValue && restored.Offset.HasValue)
        {
            status.Text = "Đã gieo lại lúa. Bot đang đối chiếu vị trí quầy…";
            var expected = FarmViewAlignment.Move(shopAnchor.Value, restored.Offset.Value);
            view = await OpenFarmShop(serial, start.PhoneSize, restored.Frame, shop, expected, token);
        }

        if (view != null) await SellWheat(lotLimit, token, view);
        else saleLog?.Write("Đã gieo lúa · chưa xác nhận quầy bán theo mốc đầu lượt");
        if (!closing)
            status.Text = harvestResult + "Đã gieo lại lúa. " + (view != null ? status.Text :
                "Chưa xác nhận quầy theo mốc đầu lượt. Mở quầy của anh rồi bấm nút bán.") + farmMessage;
    }

    private static Task<Point?> FindFarmOffset(FarmFrame before, FarmFrame after, Rectangle[] areas, CancellationToken token,
        bool wideSearch = false) =>
        Task.Run(() => FarmViewAlignment.FindOffset(before, after, areas, token, wideSearch), token);

    private static Task<Point?> FindFarmAnchorOffset(FarmFrame anchor, FarmFrame frame, Rectangle[] fields,
        CancellationToken token) => Task.Run(() =>
            FarmViewAlignment.FindOffset(anchor, frame, fields, token, wideSearch: true) ??
            FarmViewAlignment.FindOffset(anchor, frame, fields, token, wideSearch: true, tractorsOnly: true) ??
            FarmViewAlignment.FindBackgroundOffset(anchor, frame, fields, token), token);

    private static bool PickerIsStable((Point Tool, Point Offset) previous, Point tool, Point offset) =>
        previous.Offset == offset && Math.Abs(previous.Tool.X - tool.X) <= 3 && Math.Abs(previous.Tool.Y - tool.Y) <= 3;

    private async Task<(FarmFrame Frame, Point? Offset)> WaitForFarmToSettle(string serial, Size phone, FarmFrame current,
        Point cameraOffset, Rectangle[] harvested, CancellationToken token, bool waitBeforePlanting = true)
    {
        Point? offset = cameraOffset;
        var still = 0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            await Task.Delay(140, token);
            var (fresh, _) = await ReadFarm(serial, token, phone);
            var field = offset.HasValue
                ? FarmViewAlignment.MoveAreas(harvested, offset.Value, current.Bounds)
                : Array.Empty<Rectangle>();
            var move = await FindFarmOffset(current, fresh, field, token) ??
                await FindFarmAnchorOffset(current, fresh, field, token);
            offset = offset.HasValue && move.HasValue ? FarmViewAlignment.Move(offset.Value, move.Value) : (Point?)null;
            still = move.HasValue && move.Value.IsEmpty ? still + 1 : 0;
            if (still == 2) return (fresh, offset);
            current = fresh;
        }
        if (waitBeforePlanting)
            throw new InvalidOperationException("Camera ruộng vẫn đang dịch sau khi cào. Bot chưa chọn ô để gieo.");
        return (current, null);
    }

    private async Task<(FarmFrame Frame, Point? Offset)> RestoreFarmView(string serial, Size phone, FarmFrame anchor,
        FarmFrame current, Rectangle[] fields, Point? trackedOffset, CancellationToken token)
    {
        var offset = await FindFarmAnchorOffset(anchor, current, fields, token) ?? trackedOffset;
        for (var attempt = 0; attempt < 3 && offset.HasValue && !FarmViewAlignment.IsAtAnchor(offset); attempt++)
        {
            if (!FarmViewAlignment.TryGetRestoreSwipe(current, offset.Value, out var start, out var end))
            {
                saleLog?.Write("Không tìm được vùng trống để kéo camera");
                break;
            }

            status.Text = "Bot đang đưa camera về khung ruộng ban đầu…";
            var from = ScanPointToPhone(start, phone, current.Size);
            var to = ScanPointToPhone(end, phone, current.Size);
            saleLog?.Write("Căn camera · lượt " + (attempt + 1) + " · lệch " + offset.Value.X + ", " + offset.Value.Y);
            await Adb.Swipe(serial, from.X, from.Y, to.X, to.Y, 260, token);
            var previous = offset;
            var (settled, tracked) = await WaitForFarmToSettle(serial, phone, current, offset.Value, fields, token,
                waitBeforePlanting: false);
            current = settled;
            offset = await FindFarmAnchorOffset(anchor, current, fields, token) ?? tracked;
            if (offset == previous) break;
        }
        saleLog?.Write(FarmViewAlignment.IsAtAnchor(offset) ? "Camera ruộng đã về mốc ban đầu" :
            "Chưa xác nhận được camera ruộng về mốc ban đầu");
        return (current, offset);
    }

    private static Task<Point?> LocateFarmShop(FarmFrame frame, FarmFrame template, CancellationToken token,
        Rectangle? region = null) =>
        Task.Run(() => template == null
            ? FarmAutoTargets.FindShop(frame, token, region)
            : FarmVision.FindTemplate(frame, template, region ?? frame.Bounds, token), token);

    private async Task<ShopSnapshot> OpenFarmShop(string serial, Size phone, FarmFrame current,
        FarmFrame template, Point expected, CancellationToken token)
    {
        if (!current.Bounds.Contains(expected)) return null;
        var area = Rectangle.Intersect(current.Bounds, new Rectangle(expected.X - 14, expected.Y - 14, 29, 29));
        var target = await LocateFarmShop(current, template, token, area);
        if (!target.HasValue) return null;

        var point = ScanPointToPhone(target.Value, phone, current.Size);
        saleLog?.Write("Đã đối chiếu quầy gần mốc đầu lượt · " + point.X + ", " + point.Y);
        await TapSalePoint(serial, point, phone, token);
        var fast = await TryReadSaleScreen(phone,
            frame => Task.Run(() => ReadShopSlots(frame, null, false, ShopSlotState.Sold, token, phoneSize: phone), token),
            view => view.Slots.Length >= 3, token, frameTimes: FarmShopOpenFrameTimes);
        if (fast != null) return fast;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await Task.Delay(attempt == 0 ? 120 : 240, token);
            var view = await ScanShop(serial, null, token, searchingFor: ShopSlotState.Sold);
            if (view.PhoneSize != phone)
                throw new InvalidOperationException("Màn hình đã đổi hướng hoặc kích thước trong lúc mở quầy.");
            if (view.Slots.Length >= 3) return view;
        }
        return null;
    }

    private async Task<FarmFrame> ReplantWheat(string serial, Adb.TouchSession touch, Size phone, FarmFrame ripe,
        FarmFrame harvestedFrame, Point cameraOffset, Rectangle[] harvested, FarmFrame seed, CancellationToken token)
    {
        status.Text = "Bot đang chờ camera ruộng đứng yên để gieo lại…";
        var (empty, fieldOffset) = await WaitForFarmToSettle(serial, phone, harvestedFrame, cameraOffset, harvested, token);
        (empty, fieldOffset) = await RestoreFarmView(serial, phone, ripe, empty, harvested, fieldOffset, token);
        if (harvested.Length > 0 && !fieldOffset.HasValue)
            throw new InvalidOperationException("Bot chưa xác nhận lại mốc ruộng vừa cào. Đưa ruộng về khung rồi chạy lại.");
        if (fieldOffset.HasValue && !fieldOffset.Value.IsEmpty)
            saleLog?.Write("Đã căn ruộng sau khi cào · lệch " + fieldOffset.Value.X + ", " + fieldOffset.Value.Y);
        var plan = await Task.Run(() =>
        {
            var fromHarvest = fieldOffset.HasValue
                ? FarmPlantingVision.Plan(FarmViewAlignment.MoveFrame(ripe, fieldOffset.Value), empty,
                    FarmViewAlignment.MoveAreas(harvested, fieldOffset.Value, empty.Bounds), token)
                : null;
            return FarmPlantingVision.Combine(empty.Size, fromHarvest, FarmPlantingVision.PlanBareField(empty, token), token);
        }, token);
        if (plan == null)
            throw new InvalidOperationException("Bot chưa nhận diện được vùng đất trống để gieo lại.");

        var verification = plan;
        for (var pass = 0; pass < 4; pass++)
        {
            var (seedPoint, selectedPlot, pickerOffset, pickerFrame, pickerArea) =
                await FindWheatSeed(serial, phone, plan, seed, empty, token);
            var sweep = plan.Sweep;
            if (!pickerOffset.IsEmpty)
            {
                sweep = await Task.Run(() => FarmPlantingVision.PlanVisibleSweep(plan, empty.Size, pickerOffset, token), token);
                saleLog?.Write("Căn lại đường gieo theo mốc ruộng · lệch " + pickerOffset.X + ", " + pickerOffset.Y);
            }

            var firstInReference = new Point(selectedPlot.X - pickerOffset.X, selectedPlot.Y - pickerOffset.Y);
            if (!FarmPlantingVision.IsPlantingTarget(empty, firstInReference))
                throw new InvalidOperationException("Bot chưa xác nhận được vị trí ô đất vừa chọn để bắt đầu gieo.");
            var path = FarmPlantingVision.BuildPlantingPath(seedPoint, selectedPlot, sweep);
            var drag = new RecordedStep(path.Select(point => ScanPointToPhone(point, phone, empty.Size)).ToArray(),
                (path.Length - 1) * 16);
            status.Text = pass == 0 ? "Bot đang gieo lại lúa mì…" : "Bot đang gieo bù các ô đất còn trống…";
            var first = ScanPointToPhone(selectedPlot, phone, empty.Size);
            saleLog?.Write("Gieo lúa mì · lượt " + (pass + 1) + " · ô đầu " + first.X + ", " + first.Y + " · " + path.Length + " điểm kéo");
            await touch.Drag(drag, phone, token);

            var firstPlotVerified = false;
            var plannedCleanup = false;
            var hiddenSoil = false;
            var triedRestore = false;
            pickerArea.Inflate(8, 28);
            var pickerExclusions = FarmViewAlignment.MoveAreas(verification.Areas, pickerOffset, pickerFrame.Bounds)
                .Concat(new[] { pickerArea }).ToArray();
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await Task.Delay(250, token);
                var (planted, _) = await ReadFarm(serial, token, phone);
                var shift = await FindFarmAnchorOffset(empty, planted, verification.Areas, token);
                if (!shift.HasValue && !triedRestore)
                {
                    var sincePicker = await FindFarmAnchorOffset(pickerFrame, planted, pickerExclusions, token);
                    if (sincePicker.HasValue)
                    {
                        shift = FarmViewAlignment.Move(pickerOffset, sincePicker.Value);
                        saleLog?.Write("Đã xác định vị trí ruộng theo ảnh lúc mở bảng gieo · lệch " + shift.Value.X + ", " + shift.Value.Y);
                    }
                }
                if (!shift.HasValue)
                {
                    saleLog?.Write("Chưa đối chiếu được mốc ruộng sau gieo · ảnh " + (attempt + 1));
                    continue;
                }
                var visible = FarmViewAlignment.VisibleInReference(planted.Bounds, shift.Value);
                hiddenSoil = await Task.Run(() => FarmPlantingVision.HasHiddenSoil(empty.Size, verification, visible, token), token);
                if (hiddenSoil && !triedRestore)
                {
                    triedRestore = true;
                    (planted, shift) = await RestoreFarmView(serial, phone, empty, planted, verification.Areas, shift, token);
                    if (!shift.HasValue) continue;
                    visible = FarmViewAlignment.VisibleInReference(planted.Bounds, shift.Value);
                    hiddenSoil = await Task.Run(() => FarmPlantingVision.HasHiddenSoil(empty.Size, verification, visible, token), token);
                }
                if (hiddenSoil)
                {
                    saleLog?.Write("Chưa kiểm tra đủ ruộng sau gieo · ảnh " + (attempt + 1) + " · lệch " + shift.Value.X + ", " + shift.Value.Y);
                    continue;
                }
                var aligned = FarmViewAlignment.MoveFrame(planted, new Point(-shift.Value.X, -shift.Value.Y));
                firstPlotVerified |= FarmPlantingVision.IsSprouted(empty, aligned, firstInReference);
                if (!firstPlotVerified)
                {
                    if (attempt == 4)
                        throw new InvalidOperationException("Bot chưa xác nhận được mạ ở ô gieo đầu tiên, nên dừng trước khi gieo bù.");
                    continue;
                }
                var remaining = await Task.Run(() => FarmPlantingVision.PlanRemaining(aligned, verification, token), token);
                if (remaining == null)
                {
                    saleLog?.Write("Đã xác nhận mạ ở ô đầu và dò lại vùng đất đã gieo");
                    return planted;
                }
                if (attempt == 0) continue;
                saleLog?.Write("Phát hiện " + remaining.Areas.Length + " vùng đất trống sau lượt gieo " + (pass + 1));
                plan = FarmPlantingVision.MovePlan(remaining, planted.Size, shift.Value);
                verification = FarmPlantingVision.MovePlan(verification, planted.Size, shift.Value);
                empty = planted;
                plannedCleanup = true;
                break;
            }
            if (!plannedCleanup && hiddenSoil)
                throw new InvalidOperationException("Một số ô cần kiểm tra đã ra ngoài khung sau khi gieo. Đưa ruộng vào khung rồi chạy lại.");
            if (!plannedCleanup)
                throw new InvalidOperationException("Camera đã dịch. Bot chưa căn lại được ruộng để kiểm tra các ô còn trống.");
        }
        throw new InvalidOperationException("Bot vẫn thấy ô đất trống sau khi gieo bù, nên chưa mở quầy.");
    }

    private async Task<(Point Seed, Point SelectedPlot, Point Offset, FarmFrame Frame, Rectangle PickerArea)> FindWheatSeed(
        string serial, Size phone, FarmPlantingPlan plan, FarmFrame seed, FarmFrame empty, CancellationToken token)
    {
        var frame = empty;
        Point? offset = Point.Empty;
        var pageChanges = 0;
        foreach (var selected in plan.Starts)
        {
            if (!offset.HasValue) break;
            var currentSelection = FarmViewAlignment.Move(selected, offset.Value);
            if (!FarmPlantingVision.IsPlantingTarget(frame, currentSelection)) continue;
            var target = ScanPointToPhone(currentSelection, phone, frame.Size);
            status.Text = "Bot đang mở bảng hạt giống…";
            saleLog?.Write("Thử mở bảng hạt giống ở ô đất trống · " + target.X + ", " + target.Y);
            await Adb.Tap(serial, target.X, target.Y, token);

            var pickerSeen = false;
            (Point Seed, Point Offset)? previousMatch = null;
            for (var attempt = 0; attempt < (pickerSeen ? 11 : 4); attempt++)
            {
                await Task.Delay(attempt == 0 ? 180 : previousMatch.HasValue ? 120 : 200, token);
                (frame, _) = await ReadFarm(serial, token, phone);
                var viewOffset = await FindFarmAnchorOffset(empty, frame, plan.Areas, token) ??
                    await FindFarmOffset(empty, frame, Array.Empty<Rectangle>(), token, wideSearch: true);
                if (viewOffset.HasValue) currentSelection = FarmViewAlignment.Move(selected, viewOffset.Value);
                var picker = await Task.Run(() => FarmPlantingVision.FindPicker(frame, currentSelection, token), token);
                if (!picker.HasValue)
                {
                    offset = viewOffset;
                    previousMatch = null;
                    continue;
                }

                if (!pickerSeen) saleLog?.Write("Đã nhận diện bảng hạt giống");
                pickerSeen = true;
                var panel = picker.Value;
                if (!viewOffset.HasValue)
                {
                    var pickerArea = panel.SeedArea;
                    pickerArea.Inflate(8, 28);
                    pickerArea.Offset(selected.X - currentSelection.X, selected.Y - currentSelection.Y);
                    var excluded = plan.Areas.Concat(new[] { pickerArea }).ToArray();
                    viewOffset = await FindFarmAnchorOffset(empty, frame, excluded, token);
                }
                offset = viewOffset;
                if (!offset.HasValue)
                {
                    previousMatch = null;
                    continue;
                }

                if (panel.FirstDot)
                {
                    var point = await Task.Run(() => FarmAutoTargets.FindWheatSeed(frame, panel.Previous, panel.Spacing, panel.SeedArea, token) ??
                        (seed == null ? (Point?)null : FarmVision.FindTemplate(frame, seed, panel.SeedArea, token)), token);
                    if (point.HasValue)
                    {
                        var stable = previousMatch.HasValue && PickerIsStable(previousMatch.Value, point.Value, offset.Value);
                        previousMatch = (point.Value, offset.Value);
                        if (!stable) continue;
                        var plot = FarmViewAlignment.Move(selected, offset.Value);
                        var outlined = await Task.Run(() => FarmPlantingVision.FindSelectedPlot(frame, plot), token);
                        if (outlined.HasValue && FarmPlantingVision.IsPlantingTarget(empty,
                            new Point(outlined.Value.X - offset.Value.X, outlined.Value.Y - offset.Value.Y))) plot = outlined.Value;
                        saleLog?.Write("Bảng gieo đã đứng yên · lệch " + offset.Value.X + ", " + offset.Value.Y);
                        return (point.Value, plot, offset.Value, frame, panel.SeedArea);
                    }
                    previousMatch = null;
                    continue;
                }
                previousMatch = null;
                if (pageChanges == 7) break;
                var previous = ScanPointToPhone(panel.Previous, phone, frame.Size);
                await Adb.Tap(serial, previous.X, previous.Y, token);
                pageChanges++;
            }
            if (previousMatch.HasValue)
                throw new InvalidOperationException("Bảng hạt giống còn dịch chuyển. Bot chưa kéo gieo để tránh sai ô.");
            if (pickerSeen)
                throw new InvalidOperationException(offset.HasValue
                    ? "Bảng hạt giống đã mở, nhưng bot chưa nhận ra hạt lúa mì."
                    : "Bảng hạt giống đã mở, nhưng bot chưa căn lại được mốc ruộng.");
        }
        throw new InvalidOperationException("Bot chưa mở được bảng hạt giống từ các ô đất trống đã kiểm tra.");
    }

    private void DrawPreview(Graphics graphics)
    {
        if (image == null)
        {
            var message = toolsToggle.Checked ? "Chưa có ảnh" : "Mở quầy hoặc ruộng lúa trong scrcpy để bắt đầu.";
            TextRenderer.DrawText(graphics, message, Font, preview.ClientRectangle, Color.WhiteSmoke,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var rect = ScreenCoordinates.Fit(preview.ClientSize, image.Size);
        if (rect.IsEmpty) return;
        graphics.DrawImage(image, rect);
        if (shopPreviewSlots != null)
        {
            var scanSize = new Size(ShopSlotDetector.ScanWidth, ScanHeight(image.Size, ShopSlotDetector.ScanWidth));
            using (var outline = new Pen(Color.LimeGreen, 3))
                foreach (var slot in shopPreviewSlots.Where(slot => slot.State == ShopSlotState.Empty))
                {
                    var center = ScreenCoordinates.ToDesktop(slot.Center, rect, scanSize);
                    graphics.DrawEllipse(outline, center.X - 12, center.Y - 12, 24, 24);
                }
            return;
        }
        if (!toolsToggle.Checked || pendingBotTemplate != null) return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var trail = new Pen(Color.Gold, 2))
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.IsDrag)
                graphics.DrawLines(trail, step.Path.Select(point => ScreenCoordinates.ToDesktop(point, rect, image.Size)).ToArray());
            var center = ScreenCoordinates.ToDesktop(step.Start, rect, image.Size);
            var x = center.X;
            var y = center.Y;
            using (var brush = new SolidBrush(i == list.SelectedIndex ? Color.DarkOrange : Color.MidnightBlue))
                graphics.FillEllipse(brush, x - 12, y - 12, 24, 24);
            TextRenderer.DrawText(graphics, (i + 1).ToString(CultureInfo.InvariantCulture), Font,
                new Rectangle(x - 12, y - 12, 24, 24), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    private void RefreshSteps()
    {
        list.Items.Clear();
        for (var i = 0; i < steps.Count; i++)
            list.Items.Add((i + 1) + ". " + DescribeStep(steps[i]));
        UpdateRecordingBadge();
        preview.Invalidate();
        UpdateButtons();
    }

    private void ResetSteps()
    {
        steps.Clear();
        recordingSize = Size.Empty;
        recordingReference = null;
        RefreshSteps();
        status.Text = "Đã xóa các bước trong bản ghi.";
        RecordingChanged();
    }

    private string RestoreRecording()
    {
        try
        {
            var saved = recordingStore.Load();
            if (saved == null) return null;

            LoadRecording(saved);
            return steps.Count == 0 ? null : "Đã nạp lại bản ghi " + steps.Count + " bước.";
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
            error is InvalidDataException || error is XmlException)
        {
            return "Không đọc được bản ghi đã lưu. " + error.Message;
        }
    }

    private void RecordingChanged()
    {
        if (loadingRecording) return;
        recordingNeedsSave = true;
        SaveRecording();
    }

    private void LoadRecording(SavedRecording recording)
    {
        loadingRecording = true;
        try
        {
            if (image != null && image.Size != recording.ScreenSize) ReplaceImage(null);
            recordingSize = recording.ScreenSize;
            recordingReference = recording.ReferenceFrame;
            steps.Clear();
            steps.AddRange(recording.Steps);
            delay.Value = Math.Max(delay.Minimum, Math.Min(delay.Maximum, recording.DelayMilliseconds));
            RefreshSteps();
        }
        finally
        {
            loadingRecording = false;
        }
    }

    private void SaveNamedRecording()
    {
        using (var dialog = new SaveFileDialog {
            Title = "Lưu bản ghi Hay Day", Filter = "Bản ghi Hay Day (*.xml)|*.xml",
            DefaultExt = "xml", FileName = "HayDay-BanGhi.xml"
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                new RecordingStore(dialog.FileName).Save(recordingSize, (int)delay.Value, steps, recordingReference);
                status.Text = "Đã lưu " + steps.Count + " bước vào " + Path.GetFileName(dialog.FileName) + ".";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                status.Text = "Chưa lưu được bản ghi. " + error.Message;
            }
        }
    }

    private void SavePreset(RecordingStore store, string name)
    {
        try
        {
            store.Save(recordingSize, (int)delay.Value, steps, recordingReference);
            status.Text = "Đã lưu " + steps.Count + " bước làm mẫu " + name + ".";
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            status.Text = "Chưa lưu được mẫu " + name + ". " + error.Message;
        }
    }

    private async Task ReplayPreset(RecordingStore store, string missingMessage, CancellationToken token, bool requiresDrag = false)
    {
        var preset = store.Load();
        if (preset == null || preset.Steps.Length == 0 || (requiresDrag && !preset.Steps.Any(step => step.IsDrag)))
        {
            toolsToggle.Checked = true;
            status.Text = missingMessage;
            return;
        }

        var presetDelay = (int)Math.Max(delay.Minimum, Math.Min(delay.Maximum, preset.DelayMilliseconds));
        await Replay(preset.Steps, preset.ScreenSize, presetDelay, token, requiresDrag ? preset.ReferenceFrame : null,
            phoneTouch: requiresDrag);
    }

    private void OpenNamedRecording()
    {
        using (var dialog = new OpenFileDialog {
            Title = "Mở bản ghi Hay Day", Filter = "Bản ghi Hay Day (*.xml)|*.xml"
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var recording = new RecordingStore(dialog.FileName).Load();
                if (recording == null)
                    throw new FileNotFoundException("Tệp bản ghi không còn ở vị trí đã chọn.");
                LoadRecording(recording);
                status.Text = "Đã mở " + steps.Count + " bước từ " + Path.GetFileName(dialog.FileName) + ".";
                RecordingChanged();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is InvalidDataException || error is XmlException)
            {
                status.Text = "Chưa mở được bản ghi. " + error.Message;
            }
        }
    }

    private static string DescribeStep(RecordedStep step)
    {
        var start = "(" + step.Start.X + ", " + step.Start.Y + ")";
        return step.IsDrag ? "Kéo " + start + " → (" + step.End.X + ", " + step.End.Y + ")" : start;
    }

    private void SaveRecording()
    {
        if (!recordingNeedsSave) return;
        try
        {
            recordingStore.Save(recordingSize, (int)delay.Value, steps, recordingReference);
            recordingNeedsSave = false;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            status.Text = "Chưa tự lưu được bản ghi. " + error.Message;
            UpdateRecordingBadge(status.Text);
        }
    }

    private void ReplaceImage(Bitmap replacement)
    {
        image?.Dispose();
        image = replacement;
        shopPreviewSlots = null;
        pendingBotTemplate = null;
        preview.Invalidate();
    }

    private void UpdateButtons()
    {
        var idle = active == null;
        var ready = idle && Device != null;
        devices.Enabled = detect.Enabled = delay.Enabled = idle;
        direct.Enabled = idle;
        capture.Enabled = ready;
        play.Enabled = ready && steps.Count > 0;
        clear.Enabled = idle && steps.Count > 0;
        tap.Enabled = ready && list.SelectedIndex >= 0;
        remove.Enabled = idle && list.SelectedIndex >= 0;
        openFile.Enabled = idle && mouseCapture == null;
        saveFile.Enabled = openFile.Enabled && steps.Count > 0;
        saveSalePreset.Enabled = saveFile.Enabled;
        saveHarvestPreset.Enabled = saveFile.Enabled && steps.Any(step => step.IsDrag);
        harvestWheat.Enabled = runSalePreset.Enabled = harvestAndPlant.Enabled = harvestAndSell.Enabled =
            chooseSickle.Enabled = chooseWheatSeed.Enabled = chooseFarmShop.Enabled =
            ready && mouseCapture == null;
        harvestTwoFingers.Enabled = harvestAndSell.Enabled;
        scanShop.Enabled = openEmptySlot.Enabled = ready;
        salePace.Enabled = saleRepeats.Enabled = sellWheat.Enabled = fillShop.Enabled = ready && mouseCapture == null;
        stop.Enabled = !idle;
    }
}
