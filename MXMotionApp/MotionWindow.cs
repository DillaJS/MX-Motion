using System.Runtime.InteropServices;

namespace MXMotion;

internal sealed class MotionWindow : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint window, int command);
    readonly Palette colors = Palette.Current();
    readonly Font normal = new("Segoe UI", 10.5f);
    readonly Font small = new("Segoe UI", 9f);
    readonly Label hint, scrollHint;
    internal ToggleRow Smoothing { get; }
    internal ToggleRow Startup { get; }
    internal RateReadout Readout { get; }
    internal RateSlider Slider { get; }
    internal Button Compare { get; }

    public MotionWindow(Icon icon)
    {
        SuspendLayout();
        Text = "MX Motion";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        Font = normal;
        DoubleBuffered = true;
        BackColor = colors.Canvas;
        ForeColor = colors.Ink;
        Smoothing = new("Mouse smoothing", colors) {TabIndex = 0};
        Startup = new("Start with Windows", colors) {TabIndex = 1};
        Readout = new(colors);
        Slider = new(colors) {TabIndex = 2, Font = small};
        Label Hint(string text) => new() {
            ForeColor = colors.Soft, Font = small, TextAlign = ContentAlignment.MiddleCenter, Text = text
        };
        hint = Hint("Includes generated movement. Actual rate varies.");
        scrollHint = Hint("Smoothing pauses while you use the scroll wheel.");
        Compare = new Button {
            TabIndex = 3, Text = "Compare window dragging", AccessibleName = "Compare window dragging",
            FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = small,
            BackColor = colors.Hover, ForeColor = colors.Active
        };
        Compare.FlatAppearance.BorderColor = colors.Rule;
        Controls.AddRange([Smoothing, Startup, Readout, Slider, hint, scrollHint, Compare]);
        Slider.Preview += Readout.SetValue;
        Readout.SetValue(Slider.Rate);
        Arrange();
        ResumeLayout(false);
    }

    void Arrange()
    {
        int P(int n) => Draw.Px(this, n);
        SuspendLayout();
        ClientSize = new(P(348), P(328));
        int width = ClientSize.Width - 2 * P(10);
        Smoothing.Bounds = new(P(10), P(7), width, P(52));
        Startup.Bounds = new(P(10), P(62), width, P(52));
        Readout.Bounds = new(P(10), P(117), width, P(52));
        Slider.Bounds = new(P(10), P(168), width, P(56));
        hint.Bounds = new(P(8), P(225), ClientSize.Width - P(16), P(19));
        scrollHint.Bounds = new(P(8), P(248), ClientSize.Width - P(16), P(19));
        Compare.Bounds = new(P(22), ClientSize.Height - P(53), ClientSize.Width - P(44), P(36));
        ResumeLayout(false);
        if (Visible) EnsureVisible();
        Invalidate();
    }
    void EnsureVisible()
    {
        var work = Screen.FromRectangle(Bounds).WorkingArea;
        var newLocation = new Point(Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width)),
                                    Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height)));
        if (Location != newLocation) Location = newLocation;
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = colors.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        Arrange();
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int P(int n) => Draw.Px(this, n);
        using var line = new Pen(colors.Rule, 1);
        foreach (int y in new[] {60, 115})
            e.Graphics.DrawLine(line, P(24), P(y), ClientSize.Width - P(24), P(y));
    }
    public void Present()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        // A hidden startup launch can consume the first ShowWindow call.
        // Present only runs on an explicit request for the controls.
        if (!IsWindowVisible(Handle)) ShowWindow(Handle, 1);
        EnsureVisible();
        BringToFront();
        Activate();
    }
    protected override bool ProcessCmdKey(ref Message m, Keys keys)
    {
        if (keys == Keys.Escape) { Hide(); return true; }
        return base.ProcessCmdKey(ref m, keys);
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) { Hide(); WindowState = FormWindowState.Normal; }
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { small.Dispose(); normal.Dispose(); }
    }
}
