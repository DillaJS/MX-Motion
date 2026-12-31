using Microsoft.Win32;

namespace MXMotion;

internal sealed class MotionContext : ApplicationContext
{
    readonly Control dispatcher = new();
    readonly Preferences settings;
    readonly Pump pump;
    readonly Icon running = LoadIcon("Motion.ico", 32);
    readonly Icon paused = LoadIcon("Paused.ico", 32);
    readonly Icon title = LoadIcon("Motion.ico", 48);
    readonly NotifyIcon tray;
    readonly ContextMenuStrip menu = new() { ShowImageMargin = false, ShowCheckMargin = true };
    readonly ToolStripMenuItem toggle = new();
    readonly ToolStripMenuItem atLogin = new("Start with Windows");
    readonly RegisteredWaitHandle listener, closeListener;
    MotionWindow? window;
    ComparisonWindow? comparison;
    int rate;
    string? lastAlert;
    volatile bool stopping;

    static Icon LoadIcon(string key, int size)
    {
        using var stream = typeof(MotionContext).Assembly.GetManifestResourceStream(key)!;
        using var icon = new Icon(stream, size, size);
        return (Icon)icon.Clone();
    }

    public MotionContext(Preferences preferences, EventWaitHandle show, EventWaitHandle exit, bool quiet, bool startOn)
    {
        settings = preferences;
        rate = settings.ReadRate();
        _ = dispatcher.Handle;
        pump = new Pump();
        menu.Items.Add("Open MX Motion", null, (_, _) => ShowControls());
        menu.Items.Add(new ToolStripSeparator());
        toggle.Click += (_, _) => Toggle();
        atLogin.Click += (_, _) => ChangeStartup();
        menu.Items.Add(toggle);
        menu.Items.Add(atLogin);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => RefreshStartup();
        tray = new NotifyIcon { Text = "MX Motion", Icon = paused, ContextMenuStrip = menu };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowControls(); };
        tray.Visible = true;
        listener = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatch(ShowControls),
            null, Timeout.Infinite, false);
        closeListener = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => Dispatch(ExitThread),
            null, Timeout.Infinite, false);
        pump.Changed += PumpChanged;
        SystemEvents.DisplaySettingsChanged += RefreshDesktop;
        SystemEvents.PowerModeChanged += PowerChange;
        SystemEvents.SessionSwitch += SessionChange;
        if (startOn) pump.Set(true, rate);
        UpdateState();
        if (!quiet) Dispatch(ShowControls);
    }

    void Dispatch(Action task)
    {
        if (stopping) return;
        try { dispatcher.BeginInvoke((Action)(() => { if (!stopping) task(); })); }
        catch (InvalidOperationException) when (stopping || dispatcher.IsDisposed) { }
    }

    void RefreshDesktop(object? sender, EventArgs e) => Dispatch(() =>
    {
        if (pump.Requested) pump.Set(true, rate);
    });
    void PowerChange(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) RefreshDesktop(sender, e);
    }
    void SessionChange(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
            RefreshDesktop(sender, e);
    }
    void PumpChanged() => Dispatch(UpdateState);

    void ShowControls()
    {
        if (window == null || window.IsDisposed)
        {
            window = new MotionWindow(title);
            window.Smoothing.Click += (_, _) => Toggle();
            window.Startup.Click += (_, _) => ChangeStartup();
            window.Slider.Committed += ChangeRate;
            window.Compare.Click += (_, _) => ShowComparison();
            window.VisibleChanged += (_, _) =>
            {
                if (!window.Visible && comparison is { IsDisposed: false }) comparison.Close();
            };
            window.Activated += (_, _) => RefreshStartup();
            window.Slider.SetRate(rate);
        }
        UpdateState();
        RefreshStartup();
        window.Present();
    }

    void ShowComparison()
    {
        if (comparison == null || comparison.IsDisposed)
        {
            comparison = new ComparisonWindow(title, pump, () => rate);
            comparison.Show(window);
        }
        comparison.Activate();
    }

    void UpdateState()
    {
        bool on = pump.Enabled;
        tray.Text = on ? "MX Motion  ·  On  ·  " + Draw.Number(rate) + " Hz target" : "MX Motion  ·  Off";
        tray.Icon = on ? running : paused;
        toggle.Text = on ? "Turn smoothing off" : "Turn smoothing on";
        if (window is { IsDisposed: false })
        {
            window.Smoothing.Checked = on;
            window.Smoothing.AccessibleDescription = pump.Fault ?? "Smooth pointer movement and window dragging.";
        }
        var error = pump.Fault;
        if (error != null && lastAlert != error)
            tray.ShowBalloonTip(4000, "MX Motion", error, ToolTipIcon.Warning);
        lastAlert = error;
    }

    void RefreshStartup()
    {
        bool enabled = false;
        try { enabled = settings.StartsWithWindows; }
        catch (Exception ex)
        {
            if (window != null) window.Startup.AccessibleDescription = ex.Message;
        }
        atLogin.Checked = enabled;
        if (window is { IsDisposed:false }) window.Startup.Checked = enabled;
    }

    void Toggle()
    {
        pump.Set(!pump.Requested, rate);
        UpdateState();
    }
    void ChangeRate(int newRate)
    {
        if (!Cadence.Supported(newRate) || newRate == rate) return;
        try
        {
            settings.SaveRate(newRate);
            rate = newRate;
            if (pump.Requested) pump.Set(true, rate);
            UpdateState();
        }
        catch (Exception ex)
        {
            window?.Slider.SetRate(rate);
            Notice("Could not save the cursor rate.", ex);
        }
    }
    void ChangeStartup()
    {
        try { settings.SetStartup(!settings.StartsWithWindows); }
        catch (Exception ex) { Notice("Could not change Start with Windows.", ex); }
        RefreshStartup();
    }
    void Notice(string text, Exception ex) => MessageBox.Show(window?.Visible == true ? window : null,
        text + "\n\n" + ex.Message, "MX Motion", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !stopping)
        {
            stopping = true;
            listener.Unregister(null);
            closeListener.Unregister(null);
            SystemEvents.DisplaySettingsChanged -= RefreshDesktop;
            SystemEvents.PowerModeChanged -= PowerChange;
            SystemEvents.SessionSwitch -= SessionChange;
            pump.Changed -= PumpChanged;
            comparison?.Dispose();
            pump.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            window?.Dispose();
            dispatcher.Dispose();
            running.Dispose();
            paused.Dispose();
            title.Dispose();
        }
        base.Dispose(disposing);
    }
}
