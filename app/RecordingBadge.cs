using System.Drawing;
using System.Windows.Forms;

internal sealed class RecordingBadge : Form
{
    private readonly Label heading = new Label {
        Dock = DockStyle.Top, Height = 29, Font = new Font("Segoe UI", 11, FontStyle.Bold)
    };
    private readonly Label instructions = new Label {
        Dock = DockStyle.Fill, ForeColor = Color.MistyRose
    };
    private readonly Timer dismiss = new Timer { Interval = 2400 };

    public RecordingBadge()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        Opacity = 0.96;
        ClientSize = new Size(354, 88);
        Padding = new Padding(13, 8, 13, 6);
        BackColor = Color.FromArgb(89, 31, 41);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9);
        Controls.Add(instructions);
        Controls.Add(heading);
        dismiss.Tick += (sender, args) => {
            dismiss.Stop();
            Hide();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int noActivate = 0x08000000;
            const int toolWindow = 0x00000080;
            const int layered = 0x00080000;
            const int transparent = 0x00000020;
            var parameters = base.CreateParams;
            parameters.ExStyle |= noActivate | toolWindow | layered | transparent;
            return parameters;
        }
    }

    public void Display(string title, string detail, bool temporary)
    {
        dismiss.Stop();
        heading.Text = title;
        instructions.Text = detail;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Right - Width - 12, area.Top + 12);
        if (!Visible) Show();
        if (temporary) dismiss.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) dismiss.Dispose();
        base.Dispose(disposing);
    }
}
