using System;
using System.Windows.Forms;

namespace TrayDisplays
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Physical coordinates: needed to map desktop regions to monitors.
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // --lang en|fr|de, before the other options, overrides the saved language for this run.
            L.Load();
            if (args.Length > 1 && string.Equals(args[0], "--lang", StringComparison.OrdinalIgnoreCase))
            {
                L.Use(args[1]);
                string[] rest = new string[args.Length - 2];
                Array.Copy(args, 2, rest, 0, rest.Length);
                args = rest;
            }

            if (args.Length > 0 &&
                string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                L.Use("en"); // the log is a diagnostic, kept in English
                return SelfTest.Run() ? 0 : 1;
            }

            DisplayState state = new DisplayState();

            // Renders the panel to a PNG, to check the UI without going through the icon.
            if (args.Length > 1 &&
                string.Equals(args[0], "--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                state.Refresh();
                using (PopupForm popup = new PopupForm(state))
                {
                    popup.SaveSnapshot(args[1]);
                }
                return 0;
            }

            // Single instance: two processes would fight over the display configuration.
            bool created;
            bool restart = false;
            using (System.Threading.Mutex single = new System.Threading.Mutex(true, "TrayDisplays.SingleInstance", out created))
            {
                if (!created)
                {
                    return 0;
                }
                TrayApp app = new TrayApp(state);
                try
                {
                    Application.Run();
                }
                finally
                {
                    app.Dispose();
                }
                restart = app.RestartRequested;
            }
            // After the mutex is released, otherwise the new instance would exit at once.
            if (restart)
            {
                System.Diagnostics.Process.Start(Application.ExecutablePath);
            }
            return 0;
        }
    }
}
