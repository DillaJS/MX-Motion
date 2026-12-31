using System.Runtime.InteropServices;

namespace MXMotion;

internal sealed class ComparisonWindow : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attr, ref int value, int size);
    const int WM_NCHITTEST = 0x0084, HTCLIENT = 1, HTCAPTION = 2, HTTRANSPARENT = -1;
    const string DragPrompt = "Grab and move this window for 7 seconds";

    // Treat all the read-only text as part of the draggable surface. Let
    // Windows handle the move so the test measures ordinary window dragging.
    sealed class DragLabel : Label
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST) { m.Result = HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }
    }

    readonly Palette colors = Palette.Current();
    readonly Pump pump;
    readonly Func<int> target;
    readonly System.Windows.Forms.Timer animation = new() { Interval = 50 };
    readonly Font titleFont = new("Segoe UI", 15, FontStyle.Bold);
    readonly Font bodyFont = new("Segoe UI", 10);
    readonly Font metricFont = new("Segoe UI", 12, FontStyle.Bold);
    readonly Font smallFont = new("Segoe UI", 9);
    readonly List<(Label label, Rectangle bounds)> layout = new();
    readonly Label title, description, normal, smoothed, before, after, gapBefore, gapAfter, cpuBefore, cpuAfter, result;
    DragRun? run;
    CpuStamp begin;
    CpuStamp? middle, end;
    int lastX, lastY;
    double fraction;
    int phase = -1;
    bool waitingForMove, shuttingDown;

    Label Add(string value, Rectangle bounds, Font font, Color ink, bool right = false)
    {
        var label = new DragLabel {Text=value, ForeColor=ink, Font=font, AutoSize=false,
            UseMnemonic=false, TextAlign = right ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft };
        Controls.Add(label);
        layout.Add((label, bounds));
        return label;
    }

    public ComparisonWindow(Icon icon, Pump engine, Func<int> getRate)
    {
        SuspendLayout();
        Text = "MX Motion   ·   Compare window dragging";
        Icon = icon;
        pump = engine;
        target = getRate;
        BackColor = colors.Canvas;
        ForeColor = colors.Ink;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        title = Add(DragPrompt, new(24, 15, 456, 36), titleFont, colors.Ink);
        description = Add("Start anywhere. Keep moving from side to side.", new(25, 53, 454, 26), bodyFont, colors.Soft);
        normal = Add("Normal", new(194, 112, 118, 25), bodyFont, colors.Soft, true);
        smoothed = Add("Smoothed", new(320, 112, 158, 25), bodyFont, colors.Active, true);
        Add("Window moves/s", new(25, 144, 174, 31), bodyFont, colors.Ink);
        before = Add("—", new(194, 144, 118, 31), metricFont, colors.Ink, true);
        after = Add("—", new(320, 144, 158, 31), metricFont, colors.Active, true);
        Add("Median gap", new(25, 180, 167, 26), bodyFont, colors.Soft);
        gapBefore = Add("—", new(194, 180, 118, 26), bodyFont, colors.Ink, true);
        gapAfter = Add("—", new(320, 180, 158, 26), bodyFont, colors.Ink, true);
        Add("MX Motion CPU usage", new(25, 213, 173, 26), bodyFont, colors.Soft);
        cpuBefore = Add("—", new(194, 213, 118, 26), bodyFont, colors.Ink, true);
        cpuAfter = Add("—", new(320, 213, 158, 26), bodyFont, colors.Ink, true);
        result = Add("Smoothing turns on after 3.5 seconds.\nYour mouse keeps its usual hardware polling rate.",
            new(25, 258, 452, 49), smallFont, colors.Soft);
        animation.Tick += (_, _) => UpdateProgress();
        Arrange();
        ResumeLayout(false);
    }

    void Arrange()
    {
        int P(int n) => Draw.Px(this, n);
        ClientSize = new Size(P(504), P(322));
        foreach (var (control, b) in layout)
            control.Bounds = new(P(b.Left), P(b.Top), P(b.Width), P(b.Height));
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

    void StartDrag()
    {
        if (run != null || Win.GetAsyncKeyState(1) >= 0) return;
        var trial = new DragRun(Handle, target(), Time.Now);
        if (!pump.BeginComparison(trial)) return;
        lastX = lastY = int.MinValue;
        run = trial;
        begin = CpuStamp.Read();
        middle = end = null;
        phase = -1;
        foreach (var label in new[] {before, after, gapBefore, gapAfter, cpuBefore, cpuAfter})
            label.Text = "—";
        result.Text = "Target cursor rate   " + Draw.Number(trial.Rate) + " Hz\nGenerated steps count toward the window movement rate.";
        animation.Start();
        UpdateProgress();
    }
    void UpdateProgress()
    {
        if (run is not { } t) return;
        double now = Time.Now;
        if (now >= t.SwitchAt) middle ??= CpuStamp.Read();
        if (now >= t.End)
        {
            end ??= CpuStamp.Read();
            animation.Stop();
        }
        int next = now >= t.End ? 2 : now >= t.SwitchAt ? 1 : 0;
        fraction = Math.Clamp((now - t.Start) / DragRun.Duration, 0, 1);
        if (phase != next)
        {
            phase = next;
            title.Text = phase switch {
                0 => "First half   ·   Normal movement",
                1 => "Second half   ·   Smoothing on",
                _ => "Done. Release the mouse button."
            };
            description.Text = phase == 2 ? "Your usual settings have resumed." : "Keep moving left and right without letting go.";
            normal.ForeColor = phase == 0 ? colors.Active : colors.Soft;
            smoothed.ForeColor = phase == 0 ? colors.Soft : colors.Active;
        }
        int P(int n) => Draw.Px(this, n);
        Invalidate(new Rectangle(P(24), P(85), Width - P(48), P(18)));
    }

    void EndDrag()
    {
        if (run is not { } t) return;
        double now = Time.Now;
        UpdateProgress();
        animation.Stop();
        pump.EndComparison(t);
        run = null;
        normal.ForeColor = colors.Soft;
        smoothed.ForeColor = colors.Active;
        if (now < t.End - 40)
        {
            fraction = 0;
            title.Text = DragPrompt;
            description.Text = "Keep holding until you see the release message.";
            result.Text = "The drag ended early. Your usual settings have resumed.";
        }
        else
        {
            fraction = 1;
            ShowResults(t, begin, middle, end ?? CpuStamp.Read());
        }
        Invalidate();
    }

    internal void ShowResults(DragRun t, CpuStamp start, CpuStamp? split, CpuStamp finish)
    {
        title.Text = "Window dragging";
        string input = t.IncomingRate is > 0 and < 99999 ? "Input ≈ " + Draw.Number(t.IncomingRate) + "/s   ·   " : "";
        description.Text = input + "Target " + Draw.Number(t.Rate) + " Hz   ·   Drag again to repeat.";
        string Rate(WindowMetrics metrics) => metrics.Enough ? Draw.Number((int)Math.Round(metrics.Rate)) : "—";
        string Gap(WindowMetrics metrics) => metrics.Enough ? $"{metrics.Median():0.00} ms" : "—";
        static string Cpu(double? value) => value == null ? "—" : value < .01 ? "<0.01%" : $"{value:0.00}%";
        before.Text = Rate(t.Normal);
        after.Text = Rate(t.Smoothed);
        gapBefore.Text = Gap(t.Normal);
        gapAfter.Text = Gap(t.Smoothed);
        cpuBefore.Text = Cpu(split.HasValue ? start.PercentUntil(split.Value) : null);
        cpuAfter.Text = Cpu(split?.PercentUntil(finish));

        result.Text = pump.Fault ?? (!t.Normal.Enough || !t.Smoothed.Enough
            ? "Too little continuous movement. Try wider, steady sweeps in both halves."
            : t.Generated < 50 && (t.IncomingRate >= t.Rate * .88 || t.Normal.Rate >= t.Rate * .88)
            ? "The input rate is already near or above the target. MX Motion mostly passed it through."
            : t.Generated < 50
            ? "Very few steps were generated. Try a steadier drag with a mouse that reports around 125 Hz."
            : "Window moves include generated steps.\nCPU usage is MX Motion’s average for each 3.5-second half.");
    }

    protected override unsafe void WndProc(ref Message m)
    {
        if (!shuttingDown)
        {
            // A click on the text alone shouldn't clear a completed result.
            if (m.Msg == Win.EnterSizeMove) waitingForMove = true;
            if (m.Msg == Win.WindowPosChanged && (waitingForMove || run != null) && m.LParam != 0)
            {
                var pos = (Win.WindowPos*)m.LParam;
                if ((pos->Flags & 2) == 0)
                {
                    if (waitingForMove)
                    {
                        waitingForMove = false;
                        StartDrag();
                    }
                    if (run is { } t && (pos->X != lastX || pos->Y != lastY))
                    {
                        t.CountWindowMove(Time.Now);
                        lastX = pos->X;
                        lastY = pos->Y;
                    }
                }
            }
            if (m.Msg == Win.ExitSizeMove)
            {
                waitingForMove = false;
                EndDrag();
            }
        }
        base.WndProc(ref m);
        // Keep the native frame, system menu and Close button intact.
        if (m.Msg == WM_NCHITTEST && m.Result == HTCLIENT) m.Result = HTCAPTION;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int P(int n) => Draw.Px(this, n);
        using var divider = new SolidBrush(colors.Rule);
        using var accent = new SolidBrush(colors.Active);
        int left = P(25), span = ClientSize.Width - 2 * left;
        e.Graphics.FillRectangle(divider, left, P(91), span, P(5));
        e.Graphics.FillRectangle(accent, left, P(91), (int)(span * fraction), P(5));
        using var canvas = new SolidBrush(colors.Canvas);
        e.Graphics.FillRectangle(canvas, ClientSize.Width / 2 - P(2), P(91), P(4), P(5));
        e.Graphics.FillRectangle(divider, left, P(250), span, 1);
    }
    protected override bool ProcessCmdKey(ref Message m, Keys keys)
    {
        if (keys == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref m, keys);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !shuttingDown)
        {
            shuttingDown = true;
            animation.Dispose();
            if (run != null) pump.EndComparison(run);
            run = null;
            titleFont.Dispose();
            bodyFont.Dispose();
            metricFont.Dispose();
            smallFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
