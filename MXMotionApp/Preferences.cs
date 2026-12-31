using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MXMotion;

// A preference consists of one integer. The Startup shortcut is the single
// source of truth for sign-in. No background service or scheduled task.
internal sealed class Preferences
{
    const string ShortcutName = "MX Motion.lnk";
    public const string StartupArg = "--startup";
    readonly string executable, folder, startup, menu;
    readonly bool currentAccount;
    public Preferences() : this(
        Environment.ProcessPath ?? throw new InvalidOperationException("App path unavailable."),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MX Motion"),
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs)) => currentAccount = true;

    internal Preferences(string exe, string settingsPath, string startupPath, string menuPath)
    {
        if (string.IsNullOrWhiteSpace(startupPath) || string.IsNullOrWhiteSpace(menuPath))
            throw new IOException("Windows could not locate your Start menu.");
        executable = Path.GetFullPath(exe);
        folder = settingsPath;
        startup = Path.Combine(startupPath, ShortcutName);
        menu = Path.Combine(menuPath, ShortcutName);
    }

    public int ReadRate()
    {
        try
        {
            string file = Path.Combine(folder, "rate.txt");
            if (File.Exists(file) && int.TryParse(File.ReadAllText(file), out int value)
                && Cadence.Supported(value)) return value;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return Cadence.DefaultRate;
    }

    public void SaveRate(int rate)
    {
        if (!Cadence.Supported(rate)) throw new ArgumentOutOfRangeException(nameof(rate));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "rate.txt");
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, rate.ToString(CultureInfo.InvariantCulture));
            File.Move(temp, file, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Respect an explicit disable in Windows Startup Apps. Never alter its policy.
    bool DisabledByWindows()
    {
        if (!currentAccount) return false;
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
        using var approved = Registry.CurrentUser.OpenSubKey(key);
        return approved?.GetValue(ShortcutName) is byte[] { Length: > 0 } bytes && bytes[0] is 3 or 7;
    }

    public bool StartsWithWindows => File.Exists(startup) && LinkMatches(startup, StartupArg)
        && !DisabledByWindows();

    public void SetStartup(bool enabled)
    {
        if (enabled)
        {
            if (DisabledByWindows())
                throw new InvalidOperationException("Enable MX Motion in Windows Settings → Apps → Startup.");
            CreateLink(startup, StartupArg);
        }
        else RemoveLink(startup, StartupArg);
    }

    public void AddToStartMenu() => CreateLink(menu, "");
    public void RemoveStartMenuEntry() => RemoveLink(menu, "");

    void CreateLink(string file, string arguments)
    {
        if (File.Exists(file))
        {
            if (LinkMatches(file, arguments)) return;
            throw new IOException("A different shortcut already uses this name. Check " + file);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        WithShellShortcut(file, link =>
        {
            link.TargetPath = executable;
            link.Arguments = arguments;
            link.WorkingDirectory = Path.GetDirectoryName(executable)!;
            link.Description = "Smooth pointer movement and window dragging";
            link.IconLocation = executable + ",0";
            link.Save();
            return true;
        });
        if (!File.Exists(file) || !LinkMatches(file, arguments))
            throw new IOException("Windows could not save the MX Motion shortcut.");
    }

    void RemoveLink(string file, string arguments)
    {
        if (!File.Exists(file)) return;
        if (!LinkMatches(file, arguments))
            throw new IOException("This shortcut belongs to a different copy of MX Motion.");
        File.Delete(file);
    }

    bool LinkMatches(string path, string arguments) => WithShellShortcut(path, link =>
        string.Equals((string)link.TargetPath, executable, StringComparison.OrdinalIgnoreCase)
        && string.Equals((string)link.Arguments, arguments, StringComparison.Ordinal));

    static bool WithShellShortcut(string path, Func<dynamic, bool> run)
    {
        Type type = Type.GetTypeFromProgID("WScript.Shell", true)!;
        object shell = Activator.CreateInstance(type)!;
        try
        {
            object link = ((dynamic)shell).CreateShortcut(path);
            try { return run(link); }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
