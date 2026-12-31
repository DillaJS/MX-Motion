using System.Drawing.Drawing2D;
using System.Globalization;
using Microsoft.Win32;

namespace MXMotion;

internal sealed class Palette(bool dark, bool contrast)
{
    public bool Dark { get; } = dark;
    public Color Canvas { get; } = contrast ? SystemColors.Window : dark ? C(0x202226) : C(0xFBFCFD);
    public Color Ink { get; } = contrast ? SystemColors.WindowText : dark ? C(0xF4F6F8) : C(0x1B2127);
    public Color Soft { get; } = contrast ? SystemColors.WindowText : dark ? C(0xB8BEC8) : C(0x58616B);
    public Color Rule { get; } = contrast ? SystemColors.WindowText : dark ? C(0x3B3F46) : C(0xDFE3E8);
    public Color Active { get; } = contrast ? SystemColors.Highlight : dark ? C(0x69E3C4) : C(0x007961);
    public Color Knob { get; } = contrast ? SystemColors.HighlightText : dark ? C(0x133D35) : Color.White;
    public Color Hover { get; } = contrast ? SystemColors.Window : dark ? C(0x2B2E34) : C(0xEFF3F6);

    static Color C(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);
    public static Palette Current()
    {
        bool dark = false;
        try
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            dark = Registry.GetValue(key, "AppsUseLightTheme", 1) is 0;
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        if (SystemInformation.HighContrast) dark = SystemColors.Window.GetBrightness() < .5f;
        return new(dark, SystemInformation.HighContrast);
    }
}

internal static class Draw
{
    internal static int Px(Control control, int units) => (int)Math.Round(control.DeviceDpi * units / 96d);
    internal static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    internal static void Label(Graphics g, Control control, string text, Rectangle bounds, Color color,
        TextFormatFlags align = TextFormatFlags.Left) =>
        TextRenderer.DrawText(g, text, control.Font, bounds, color,
            align | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

    internal static GraphicsPath Round(RectangleF rect, float diameter)
    {
        var p = new GraphicsPath();
        p.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        p.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        p.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        p.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        p.CloseFigure();
        return p;
    }
    internal static void Focus(Graphics g, Control c, Palette colors)
    {
        using var pen = new Pen(colors.Active, Math.Max(1, Px(c, 1)));
        using var outline = Round(new RectangleF(2, 2, c.Width - 4, c.Height - 4), Px(c, 10));
        g.DrawPath(pen, outline);
    }
}

// Keep native check box semantics for Narrator and the keyboard.
internal sealed class ToggleRow : CheckBox
{
    readonly Palette colors;
    bool hover;
    public ToggleRow(string label, Palette palette)
    {
        colors = palette;
        AutoSize = false;
        AutoCheck = false;
        Text = AccessibleName = label;
        BackColor = colors.Canvas;
        ForeColor = colors.Ink;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        int P(int n) => Draw.Px(this, n);
        var g = e.Graphics;
        g.Clear(hover ? colors.Hover : colors.Canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = P(42), h = P(23), x = Width - P(14) - w, y = (Height - h) / 2;
        Draw.Label(g, this, Text, new(P(14), 0, x - P(76), Height), colors.Ink);
        Draw.Label(g, this, Checked ? "On" : "Off", new(x - P(60), 0, P(49), Height),
            Checked ? colors.Active : colors.Soft, TextFormatFlags.Right);
        using var shape = Draw.Round(new(x, y, w, h), h);
        using var accent = new SolidBrush(colors.Active);
        using var outline = new Pen(colors.Soft, Math.Max(1, P(1)));
        if (Checked) g.FillPath(accent, shape); else g.DrawPath(outline, shape);
        int gap = P(4), d = h - gap * 2;
        using var dot = new SolidBrush(Checked ? colors.Knob : colors.Soft);
        g.FillEllipse(dot, Checked ? x + w - d - gap : x + gap, y + gap, d, d);
        if (Focused && ShowFocusCues) Draw.Focus(g, this, colors);
    }
}

internal sealed class RateReadout : Control
{
    readonly Palette colors;
    public string ValueText { get; private set; } = "";
    public RateReadout(Palette palette)
    {
        colors = palette;
        Text = "Target cursor rate";
        AccessibleRole = AccessibleRole.StaticText;
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = colors.Canvas;
        ForeColor = colors.Ink;
    }
    public void SetValue(int hz)
    {
        ValueText = Draw.Number(hz) + " Hz";
        AccessibleName = Text + ", " + ValueText;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        int P(int n) => Draw.Px(this, n);
        var g = e.Graphics;
        Draw.Label(g, this, Text, new(P(14), 0, Width - P(136), Height), colors.Ink);
        Draw.Label(g, this, ValueText, new(Width - P(118), 0, P(104), Height), colors.Soft, TextFormatFlags.Right);
    }
}

internal sealed class RateSlider : Control
{
    readonly Palette colors;
    int index = Cadence.Choices.Length - 1;
    int before;
    bool dragging;
    public int Rate => Cadence.Choices[index];
    public event Action<int>? Preview, Committed;

    public RateSlider(Palette palette)
    {
        colors = palette;
        AccessibleRole = AccessibleRole.Slider;
        AccessibleName = "Target cursor rate";
        AccessibleDescription = "Use the arrow keys to choose 250, 500, 750 or 1,000 Hz.";
        Cursor = Cursors.Hand;
        BackColor = colors.Canvas;
        ForeColor = colors.Soft;
        TabStop = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    sealed class SliderAccessible(RateSlider owner) : ControlAccessibleObject(owner)
    {
        public override string? Value
        {
            get => Draw.Number(owner.Rate) + " Hz";
            set { }
        }
    }
    protected override AccessibleObject CreateAccessibilityInstance() => new SliderAccessible(this);

    public void SetRate(int value)
    {
        int i = Cadence.Choices.IndexOf(value);
        SetIndex(i < 0 ? Cadence.Choices.Length - 1 : i);
    }
    int MarginX => Draw.Px(this, 30);
    int SpanX => Math.Max(1, Width - 2 * MarginX);
    int Position(int i) => MarginX + (int)Math.Round(i * SpanX / (Cadence.Choices.Length - 1d));
    int Nearest(int x) => (int)Math.Round((x - MarginX) * (Cadence.Choices.Length - 1d) / SpanX);
    void SetIndex(int value)
    {
        int i = Math.Clamp(value, 0, Cadence.Choices.Length - 1);
        if (index == i) return;
        index = i;
        Invalidate();
        Preview?.Invoke(Rate);
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        before = index;
        dragging = true;
        Capture = true;
        SetIndex(Nearest(e.X));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging) SetIndex(Nearest(e.X));
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging && e.Button == MouseButtons.Left)
        {
            dragging = false;
            SetIndex(Nearest(e.X));
            Capture = false;
            if (index != before) Committed?.Invoke(Rate);
        }
        base.OnMouseUp(e);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (dragging && !Capture) { dragging = false; SetIndex(before); }
        base.OnMouseCaptureChanged(e);
    }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or
        Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int start = index;
        switch (e.KeyCode)
        {
            case Keys.Right: case Keys.Up: SetIndex(index + 1); break;
            case Keys.Left: case Keys.Down: SetIndex(index - 1); break;
            case Keys.Home: SetIndex(0); break;
            case Keys.End: SetIndex(Cadence.Choices.Length - 1); break;
            default: base.OnKeyDown(e); return;
        }
        if (index != start) Committed?.Invoke(Rate);
        e.Handled = true;
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        int P(int n) => Draw.Px(this, n);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var y = P(17);
        using var rail = new Pen(colors.Rule, P(4));
        using var line = new Pen(colors.Active, P(4));
        using var dot = new SolidBrush(colors.Active);
        using var idle = new SolidBrush(colors.Soft);
        using var inside = new SolidBrush(colors.Canvas);
        g.DrawLine(rail, MarginX, y, Width - MarginX, y);
        g.DrawLine(line, MarginX, y, Position(index), y);
        for (int i = 0; i < Cadence.Choices.Length; i++)
        {
            int x = Position(i);
            int r = i == index ? P(9) : P(3);
            g.FillEllipse(i <= index ? dot : idle, x - r, y - r, 2 * r, 2 * r);
            if (i == index) g.FillEllipse(inside, x - P(4), y - P(4), P(8), P(8));
            Draw.Label(g, this, Draw.Number(Cadence.Choices[i]), new(x - P(27), P(29), P(54), P(22)),
                       i == index ? colors.Active : colors.Soft, TextFormatFlags.HorizontalCenter);
        }
        if (Focused && ShowFocusCues) Draw.Focus(g, this, colors);
    }
}
