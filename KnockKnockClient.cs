using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace KnockKnockForCodex
{
    internal sealed class KnockKnockClient : IDisposable
    {
        private const uint MoveFileReplaceExisting = 1;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existingFile, string newFile, uint flags);

        private readonly string directory;
        private readonly string path;
        private readonly int ownerPid;
        private int lastPublishedCount = -1;

        public KnockKnockClient()
        {
            string configured = Environment.GetEnvironmentVariable("KNOCK_KNOCK_ALERTS_DIR");
            directory = String.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KnockKnock", "alerts")
                : Path.GetFullPath(configured);
            path = Path.Combine(directory, "codex.json");
            using (var process = Process.GetCurrentProcess()) ownerPid = process.Id;
        }

        public void SetPending(int count)
        {
            if (count == lastPublishedCount) return;
            if (count == 0)
            {
                Clear();
                return;
            }

            var alert = new
            {
                id = "codex",
                source = "codex",
                priority = 10,
                title = "Codex needs your permission",
                detail = count == 1 ? "1 approval pending" : count.ToString(CultureInfo.InvariantCulture) + " approvals pending",
                actionLabel = "Open Codex",
                activate = new
                {
                    packageFamily = CodexDesktop.Family,
                    aumid = CodexDesktop.Family + "!App",
                    processNames = new[] { "ChatGPT", "Codex" }
                },
                clearOnFocus = false,
                clearOnClick = false,
                ownerPid = this.ownerPid,
                updatedAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
            };

            Directory.CreateDirectory(directory);
            string temp = path + "." + ownerPid.ToString(CultureInfo.InvariantCulture) + ".tmp";
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(alert));
                if (!MoveFileEx(temp, path, MoveFileReplaceExisting))
                    throw new IOException("Could not publish the Codex alert.", new Win32Exception(Marshal.GetLastWin32Error()));
                lastPublishedCount = count;
            }
            finally { File.Delete(temp); }
        }

        public void Clear()
        {
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { }
            lastPublishedCount = 0;
        }

        public void Dispose()
        {
            try { Clear(); }
            catch (IOException e) { Trace.WriteLine(e); }
            catch (UnauthorizedAccessException e) { Trace.WriteLine(e); }
        }
    }
}
