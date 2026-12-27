using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Knock Knock for Codex")]
[assembly: System.Reflection.AssemblyProduct("Knock Knock for Codex")]

namespace KnockKnockForCodex
{
    internal static class CodexDesktop
    {
        public const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackageFamilyName(IntPtr process, ref int length, StringBuilder name);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);

        public static Dictionary<int, DateTime> Processes(out IntPtr window)
        {
            window = IntPtr.Zero;
            var pids = new Dictionary<int, DateTime>();
            foreach (string name in new[] { "ChatGPT", "Codex" })
            foreach (var p in Process.GetProcessesByName(name))
            using (p)
            {
                try
                {
                    int length = 128;
                    var family = new StringBuilder(length);
                    if (GetPackageFamilyName(p.Handle, ref length, family) != 0 ||
                        !Family.Equals(family.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                    pids[p.Id] = p.StartTime.ToUniversalTime();
                    IntPtr main = p.MainWindowHandle;
                    if (main != IntPtr.Zero) window = main;
                }
                catch (Win32Exception) { } // Process exited or belongs to another user.
                catch (InvalidOperationException) { }
            }
            return pids;
        }

        public static void Open()
        {
            IntPtr window;
            Processes(out window);
            if (window != IntPtr.Zero)
            {
                if (IsIconic(window)) ShowWindowAsync(window, 9); // SW_RESTORE
                if (SetForegroundWindow(window)) return;
            }
            Process.Start("explorer.exe", @"shell:AppsFolder\" + Family + "!App");
        }
    }

    internal sealed class AlertContext : ApplicationContext
    {
        private readonly KnockKnockClient client = new KnockKnockClient();
        private readonly Icon icon;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly NotifyIcon tray;
        private readonly Timer poll = new Timer { Interval = 750 };
        private readonly DesktopLogs logs;
        private bool exiting;

        public AlertContext()
        {
            string codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (String.IsNullOrEmpty(codexHome))
                codexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            logs = new DesktopLogs(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages", CodexDesktop.Family, @"LocalCache\Local\Codex\Logs"), Path.Combine(codexHome, "sessions"));
            menu.Items.Add("Open Codex", null, delegate { OpenCodex(); });
            menu.Items.Add("Exit Knock Knock for Codex", null, delegate { ExitThread(); });
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray = new NotifyIcon { Icon = icon, ContextMenuStrip = menu,
                Text = "Knock Knock for Codex", Visible = true };
            poll.Tick += Poll;
            poll.Start();
        }
        private void OpenCodex()
        {
            try { CodexDesktop.Open(); }
            catch (Win32Exception) { tray.Text = "Knock Knock for Codex: could not open Codex"; }
        }

        private async void Poll(object sender, EventArgs args)
        {
            poll.Stop();
            try
            {
                int count = await Task.Run(delegate
                {
                    IntPtr unused;
                    return logs.Poll(CodexDesktop.Processes(out unused));
                });
                if (exiting) return;
                client.SetPending(count);
                tray.Text = count == 0 ? "Knock Knock for Codex: watching" :
                    String.Format("Knock Knock for Codex: {0} pending", count);
            }
            catch (Exception e)
            {
                Trace.WriteLine(e);
                if (!exiting) tray.Text = "Knock Knock for Codex: poll failed, retrying";
            }
            finally { if (!exiting) poll.Start(); }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                exiting = true;
                poll.Dispose();
                tray.Dispose();
                menu.Dispose();
                icon.Dispose();
                client.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var instance = new System.Threading.Mutex(true, @"Local\KnockKnockForCodex", out first))
            {
                if (!first) return;
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var context = new AlertContext()) Application.Run(context);
            }
        }
    }
}
