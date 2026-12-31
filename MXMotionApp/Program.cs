namespace MXMotion;

internal static class Program
{
    const string Instance = @"Local\MXLab.MXMotion.08F22";
    const string ShowWindow = Instance + ".Show";
    const string CloseApp = Instance + ".Exit";

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool quiet = args is [Preferences.StartupArg];
        try
        {
            var preferences = new Preferences();
            // These two commands are for a local install. Opening a portable
            // copy never adds itself to the user's Start menu or Startup.
            if (args is ["--install"])
            {
                preferences.AddToStartMenu();
                preferences.SetStartup(true);
                return preferences.StartsWithWindows ? 0 : 2;
            }
            if (args is ["--remove-shortcuts"])
            {
                preferences.SetStartup(false);
                preferences.RemoveStartMenuEntry();
                return 0;
            }

            // Let a local upgrade follow the same cleanup path as tray > Exit.
            // A paused launch is available when diagnosing a mouse problem.
            if (args is ["--exit"])
            {
                if (EventWaitHandle.TryOpenExisting(CloseApp, out var close))
                    using (close) close.Set();
                return 0;
            }
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindow);
            using var instance = new Mutex(false, Instance, out bool first);
            if (!first)
            {
                if (!quiet) show.Set();
                return 0;
            }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, CloseApp);
            using var context = new MotionContext(preferences, show, exit, quiet, args is not ["--paused"]);
            Application.Run(context);
            return 0;
        }
        catch (Exception ex)
        {
            if (!quiet && args.Length == 0)
                MessageBox.Show("MX Motion could not continue.\n\n" + ex.Message, "MX Motion",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
}
