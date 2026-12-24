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
                    pids.Add(p.Id, p.StartTime.ToUniversalTime());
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

    internal sealed class Indicator : Form
    {
        public const string Heading = "Codex needs your permission";
        private readonly Timer pulse = new Timer { Interval = 50 };
        private readonly Stopwatch phase = new Stopwatch();
        private readonly Font title = new Font("Segoe UI", 22, FontStyle.Bold);
        private readonly Font detail = new Font("Segoe UI", 18);
        private int pending;
        private readonly int padding;
        public event EventHandler OpenRequested;

        public Indicator()
        {
            Text = Heading;
            AccessibleName = Heading;
            AccessibleRole = AccessibleRole.PushButton;
            FormBorderStyle = FormBorderStyle.None;
            // Measure the original layout at the current DPI before doubling its geometry.
            using (var baseTitle = new Font(title.FontFamily, title.Size / 2, title.Style))
            using (var baseDetail = new Font(detail.FontFamily, detail.Size / 2, detail.Style))
            {
                Size heading = TextRenderer.MeasureText(Heading, baseTitle);
                int inset = Math.Max(12, heading.Height * 2 / 3);
                padding = 2 * inset;
                ClientSize = new Size(2 * (heading.Width + 2 * inset),
                    2 * (heading.Height + TextRenderer.MeasureText(Subtitle, baseDetail).Height + 2 * inset + 3));
            }
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(245, 94, 39);
            Cursor = Cursors.Hand;
            pulse.Tick += delegate { Invalidate(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return p;
            }
        }

        public void SetPending(int count)
        {
            if (count == pending) return;
            pending = count;
            if (count == 0)
            {
                pulse.Stop();
                phase.Reset();
                Hide();
                return;
            }
            AccessibleDescription = Subtitle;
            if (!Visible)
            {
                Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(work.Right - Width - padding / 2, work.Top + padding / 2);
                Show();
                phase.Restart();
                pulse.Start();
            }
            Invalidate();
        }

        private string Subtitle
        {
            get { return pending + (pending == 1 ? " approval pending" : " approvals pending") + "  \u00b7  Open Codex"; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            double wave = (1 - Math.Cos(phase.Elapsed.TotalSeconds * 2 * Math.PI / 3)) / 2;
            e.Graphics.Clear(BackgroundAt(wave));
            Color ink = Color.FromArgb(26, 23, 18);
            int border = 2 * Math.Max(3, Height / 40);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle,
                ink, border, ButtonBorderStyle.Solid, ink, border, ButtonBorderStyle.Solid,
                ink, border, ButtonBorderStyle.Solid, ink, border, ButtonBorderStyle.Solid);
            int h = TextRenderer.MeasureText(Heading, title).Height;
            TextRenderer.DrawText(e.Graphics, Heading, title, new Point(padding, padding), ink);
            TextRenderer.DrawText(e.Graphics, Subtitle, detail, new Point(padding, padding + h + 6), ink);
        }

        internal static Color BackgroundAt(double wave)
        {
            return Color.FromArgb(245 + (int)(10 * wave), 94 + (int)(148 * wave), 39 + (int)(76 * wave));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE: MA_NOACTIVATE
            base.WndProc(ref m);
        }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && OpenRequested != null) OpenRequested(this, EventArgs.Empty);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { pulse.Dispose(); title.Dispose(); detail.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class AlertContext : ApplicationContext
    {
        private readonly Indicator indicator = new Indicator();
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
            indicator.OpenRequested += delegate { OpenCodex(); };
            menu.Items.Add("Open Codex", null, delegate { OpenCodex(); });
            menu.Items.Add("Exit Knock Knock for Codex", null, delegate { ExitThread(); });
            indicator.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray = new NotifyIcon { Icon = indicator.Icon, ContextMenuStrip = menu,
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
                indicator.SetPending(count);
                tray.Text = count == 0 ? "Knock Knock for Codex: watching" :
                    String.Format("Knock Knock for Codex: {0} pending", count);
            }
            catch (IOException) { if (!exiting) tray.Text = "Knock Knock for Codex: waiting for readable logs"; }
            catch (UnauthorizedAccessException) { if (!exiting) tray.Text = "Knock Knock for Codex: cannot read logs"; }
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
                indicator.Dispose();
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
