using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace KnockKnockForCodex
{
    internal sealed class ApprovalHistory
    {
        private enum Action { TurnStart, Open, Answer, Interrupt, InterruptResult, TurnEnd }
        private sealed class Entry
        {
            public DateTimeOffset Time;
            public Action Action;
            public string Id, Conversation, Method, Turn;
            public bool Success, FromHost;
        }

        private readonly List<Entry> entries = new List<Entry>();
        // Read only the leading lifecycle fields, never text from a message or tool output.
        private static readonly Regex Lifecycle = new Regex(
            "^\\{\"timestamp\":\"([^\"]+)\",(?:\"ordinal\":[0-9]+,)?\"type\":\"event_msg\",\"payload\":\\{\"type\":\"(task_started|task_complete|turn_aborted)\",(?:\"root_turn_id\":(?:null|\"[^\"\\\\]+\"),)?(?:\"turn_attribution\":\\{)?\"turn_id\":\"([^\"\\\\]+)\"",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);
        public void ObserveLifecycle(string conversation, string line)
        {
            Match m = Lifecycle.Match(line);
            DateTimeOffset time;
            if (!m.Success || !DateTimeOffset.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out time)) return;
            entries.Add(new Entry { Time = time, Conversation = conversation, Turn = m.Groups[3].Value,
                Action = m.Groups[2].Value == "task_started" ? Action.TurnStart : Action.TurnEnd });
            dirty = true;
        }
        private static readonly Regex Header = new Regex(
            @"^(\S+) info (?:\[electron-message-handler\] )?(\[desktop-notifications\] received approval|\[host-app-server-manager\] Sending server response|\[host-app-server-manager\] Sending turn interrupt|\[AppServerConnection\] response_routed) ",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // The host logs these fields in sorted order. Anchor the match before params so
        // command arguments and nested tool payloads cannot masquerade as an approval.
        private static readonly Regex HostRequest = new Regex(
            @"^(\S+) debug \[host-app-server-manager\] Received server request id=([^\s]+) method=(item/(?:commandExecution|fileChange|permissions)/requestApproval) params=(?=\{)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static string Field(string fields, string name)
        {
            int start = fields.IndexOf(" " + name + "=", StringComparison.Ordinal);
            if (start < 0) return null;
            start += name.Length + 2;
            int end = fields.IndexOf(' ', start);
            return fields.Substring(start, (end < 0 ? fields.Length : end) - start);
        }

        private static string Method(string kind)
        {
            switch (kind)
            {
                case "commandExecution": return "item/commandExecution/requestApproval";
                case "fileChange": return "item/fileChange/requestApproval";
                case "permissionRequest": return "item/permissions/requestApproval";
                default: return null;
            }
        }

        public void Observe(string line)
        {
            Match request = HostRequest.Match(line);
            if (request.Success)
            {
                DateTimeOffset time;
                if (!DateTimeOffset.TryParse(request.Groups[1].Value,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) return;
                var opened = new Entry { Action = Action.Open, FromHost = true, Time = time,
                    Id = request.Groups[2].Value, Method = request.Groups[3].Value };
                // The tail retains a bounded prefix. A long command can truncate params,
                // but its method and ID are already sufficient to open and match a response.
                string parameters = line.Substring(request.Length);
                try
                {
                    var hostFields = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(parameters);
                    object value;
                    if (hostFields.TryGetValue("threadId", out value)) opened.Conversation = value as string;
                    if (hostFields.TryGetValue("turnId", out value)) opened.Turn = value as string;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                entries.Add(opened);
                dirty = true;
                return;
            }
            // Most desktop records describe unrelated traffic.
            if (!line.Contains("received approval ") && !line.Contains("Sending server response ") &&
                !line.Contains("Sending turn interrupt ") && !line.Contains("method=turn/interrupt")) return;
            Match match = Header.Match(line);
            var entry = new Entry();
            if (!match.Success || !DateTimeOffset.TryParse(match.Groups[1].Value,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out entry.Time)) return;
            string fields = line.Substring(match.Length - 1);
            switch (match.Groups[2].Value)
            {
                case "[desktop-notifications] received approval":
                    entry.Action = Action.Open;
                    entry.Method = Method(Field(fields, "kind"));
                    entry.Id = Field(fields, "requestId");
                    entry.Conversation = Field(fields, "conversationId");
                    entry.Turn = Field(fields, "turnId");
                    if (entry.Method == null || String.IsNullOrEmpty(entry.Id) ||
                        String.IsNullOrEmpty(entry.Conversation)) return;
                    break;
                case "[host-app-server-manager] Sending server response":
                    entry.Action = Action.Answer;
                    entry.Method = Field(fields, "method");
                    entry.Id = Field(fields, "id");
                    if (String.IsNullOrEmpty(entry.Id) || (entry.Method != Method("commandExecution") &&
                        entry.Method != Method("fileChange") && entry.Method != Method("permissionRequest"))) return;
                    break;
                case "[host-app-server-manager] Sending turn interrupt":
                    entry.Action = Action.Interrupt;
                    entry.Conversation = Field(fields, "threadId");
                    entry.Turn = Field(fields, "turnId");
                    break;
                default:
                    if (Field(fields, "method") != "turn/interrupt") return;
                    entry.Action = Action.InterruptResult;
                    entry.Conversation = Field(fields, "conversationId");
                    entry.Success = Field(fields, "errorCode") == "null" && Field(fields, "hadPending") == "true";
                    break;
            }
            if ((entry.Action == Action.Interrupt || entry.Action == Action.InterruptResult) &&
                (String.IsNullOrEmpty(entry.Conversation) || entry.Conversation == "null")) return;
            entries.Add(entry);
            dirty = true;
        }

        private bool dirty;
        private int count;
        public string[] PendingConversations { get; private set; }
        public int Pending
        {
            get
            {
                if (!dirty) return count;
                var requests = new Dictionary<string, Entry>();
                var interrupts = new Dictionary<string, Entry>();
                var turns = new Dictionary<string, HashSet<string>>();
                var requestTurns = new Dictionary<string, string>();
                var hostRequests = new HashSet<string>(entries.Where(e => e.FromHost)
                    .Select(e => e.Method + "/" + e.Id));
                var uiOpenings = entries.Where(e => e.Action == Action.Open && !e.FromHost)
                    .ToLookup(e => e.Method + "/" + e.Id);
                // Separate writers can flush in either order, even across polling cycles.
                foreach (Entry e in entries.OrderBy(x => x.Time).ThenBy(x => x.Action))
                {
                    string key = e.Method + "/" + e.Id;
                    switch (e.Action)
                    {
                        case Action.TurnStart:
                            if (!turns.ContainsKey(e.Conversation)) turns[e.Conversation] = new HashSet<string>();
                            turns[e.Conversation].Add(e.Turn);
                            break;
                        case Action.Open:
                            // The UI can deliver its notification after a decision or turn end.
                            // Once the host supplies the opening, only use the UI as a fallback.
                            if (!e.FromHost && hostRequests.Contains(key)) break;
                            if (e.FromHost && e.Conversation == null)
                            {
                                Entry ui = uiOpenings[key].FirstOrDefault();
                                if (ui != null) e.Conversation = ui.Conversation;
                            }
                            requests[key] = e;
                            HashSet<string> active;
                            requestTurns[key] = e.Turn ?? (e.Conversation != null && turns.TryGetValue(e.Conversation, out active) &&
                                active.Count == 1 ? active.First() : null);
                            break;
                        case Action.TurnEnd:
                            if (turns.ContainsKey(e.Conversation)) turns[e.Conversation].Remove(e.Turn);
                            foreach (string id in requests.Where(r => r.Value.Conversation == e.Conversation &&
                                requestTurns[r.Key] == e.Turn).Select(r => r.Key).ToArray()) requests.Remove(id);
                            break;
                        case Action.Answer: requests.Remove(key); break;
                        case Action.Interrupt: interrupts[e.Conversation] = e; break;
                        case Action.InterruptResult:
                            Entry sent;
                            if (!interrupts.TryGetValue(e.Conversation, out sent)) break;
                            interrupts.Remove(e.Conversation);
                            if (!e.Success) break;
                            foreach (string id in requests.Where(r => r.Value.Conversation == e.Conversation &&
                                r.Value.Time <= sent.Time && (r.Value.Turn == null || r.Value.Turn == sent.Turn))
                                .Select(r => r.Key).ToArray()) requests.Remove(id);
                            break;
                    }
                }
                count = requests.Count;
                PendingConversations = requests.Values.Select(e => e.Conversation).Distinct().ToArray();
                dirty = false;
                return count;
            }
        }
    }

    // Maintain byte offsets, including incomplete UTF-8 records, without locking the writer.
    internal sealed class LogTail
    {
        private long offset;
        private readonly MemoryStream prefix = new MemoryStream();
        private const int MaxPrefix = 16 * 1024;

        public void Read(string path, Action<string> observe, byte[] buffer)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            {
                long end = stream.Length;
                if (end < offset) { offset = 0; prefix.SetLength(0); }
                stream.Position = offset;
                while (offset < end)
                {
                    int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, end - offset));
                    if (n == 0) break;
                    int start = 0;
                    while (start < n)
                    {
                        int newline = Array.IndexOf(buffer, (byte)10, start, n - start);
                        int stop = newline < 0 ? n : newline;
                        int keep = Math.Min(stop - start, MaxPrefix - (int)prefix.Length);
                        prefix.Write(buffer, start, keep);
                        if (newline >= 0)
                        {
                            observe(Encoding.UTF8.GetString(prefix.GetBuffer(), 0, (int)prefix.Length)
                                .TrimEnd('\r').TrimStart('\uFEFF'));
                            prefix.SetLength(0);
                        }
                        start = stop + 1;
                    }
                    offset += n;
                }
            }
        }
    }

    internal sealed class DesktopLogs
    {
        private static readonly Regex Name = new Regex(
            @"^codex-desktop-(?<session>[0-9a-fA-F-]{36})-(?<pid>[0-9]+)-.*\.log$", RegexOptions.IgnoreCase);
        private sealed class Session
        {
            public readonly ApprovalHistory History = new ApprovalHistory();
            public readonly Dictionary<string, LogTail> Files = new Dictionary<string, LogTail>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Rollouts = new Dictionary<string, string>();
            public readonly Dictionary<string, DateTime> NextLookup = new Dictionary<string, DateTime>();
        }
        private readonly string root;
        private readonly Dictionary<string, Session> sessions = new Dictionary<string, Session>();
        private readonly byte[] buffer = new byte[65536];
        private HashSet<int> previousPids = new HashSet<int>();
        private bool retryDiscovery;

        private readonly string rolloutRoot;
        public DesktopLogs(string root, string rolloutRoot = null) { this.root = root; this.rolloutRoot = rolloutRoot; }

        private void ReadPendingTurns(Session session)
        {
            if (rolloutRoot == null || session.History.Pending == 0) return;
            foreach (string chat in session.History.PendingConversations)
            {
                Guid id;
                if (!Guid.TryParseExact(chat, "D", out id)) continue;
                try
                {
                    string path;
                    if (!session.Rollouts.TryGetValue(chat, out path))
                    {
                        DateTime next;
                        if (session.NextLookup.TryGetValue(chat, out next) && next > DateTime.UtcNow) continue;
                        session.NextLookup[chat] = DateTime.UtcNow.AddSeconds(30);
                        path = Directory.EnumerateFiles(rolloutRoot, "rollout-*-" + chat + ".jsonl",
                            SearchOption.AllDirectories).FirstOrDefault();
                        if (path == null) continue;
                        session.Rollouts[chat] = path;
                        session.Files[path] = new LogTail();
                    }
                    session.Files[path].Read(path, line => session.History.ObserveLifecycle(chat, line), buffer);
                }
                catch (FileNotFoundException) { session.Rollouts.Remove(chat); }
                catch (IOException) { } // Rollout history is optional; desktop responses still apply.
                catch (UnauthorizedAccessException) { }
            }
        }

        public int Poll(Dictionary<int, DateTime> processes)
        {
            if (processes.Count == 0)
            {
                sessions.Clear();
                previousPids.Clear();
                return 0;
            }
            bool full = !previousPids.SetEquals(processes.Keys) || sessions.Count == 0 || retryDiscovery;
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
            var files = new List<string>();
            if (full)
                files.AddRange(Directory.GetFiles(root, "codex-desktop-*.log", SearchOption.AllDirectories));
            else
            {
                foreach (var day in new[] { DateTime.UtcNow.Date, DateTime.Today }.SelectMany(
                    d => new[] { d, d.AddDays(-1) }).Distinct())
                {
                    string dir = Path.Combine(root, day.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
                    if (Directory.Exists(dir)) files.AddRange(Directory.GetFiles(dir, "codex-desktop-*.log"));
                }
            }

            // Electron and its host manager share a launch UUID, but write under different PIDs.
            var active = new HashSet<string>();
            foreach (string path in files)
            {
                var m = Name.Match(Path.GetFileName(path));
                DateTime started;
                int pid;
                if (m.Success && Int32.TryParse(m.Groups["pid"].Value, out pid) &&
                    processes.TryGetValue(pid, out started) && File.GetLastWriteTimeUtc(path) >= started.AddSeconds(-2))
                    active.Add(m.Groups["session"].Value);
            }
            if (!full && active.Any(id => !sessions.ContainsKey(id)))
            {
                retryDiscovery = true;
                return Poll(processes);
            }
            if (full)
            {
                foreach (string old in sessions.Keys.Except(active).ToArray()) sessions.Remove(old);
                foreach (string id in active)
                    if (!sessions.ContainsKey(id)) sessions.Add(id, new Session());
            }
            previousPids = new HashSet<int>(processes.Keys);
            retryDiscovery = false;
            bool unreadable = false;
            foreach (string path in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var m = Name.Match(Path.GetFileName(path));
                Session session;
                if (!m.Success || !sessions.TryGetValue(m.Groups["session"].Value, out session)) continue;
                LogTail tail;
                if (!session.Files.TryGetValue(path, out tail)) session.Files[path] = tail = new LogTail();
                try { tail.Read(path, session.History.Observe, buffer); }
                catch (FileNotFoundException) { } // Rotated between enumeration and open.
                catch (DirectoryNotFoundException) { }
                catch (IOException) { unreadable = true; }
                catch (UnauthorizedAccessException) { unreadable = true; }
            }
            if (unreadable)
            {
                retryDiscovery = true;
                throw new IOException("Some Codex log files are temporarily unreadable.");
            }
            foreach (Session session in sessions.Values) ReadPendingTurns(session);
            return sessions.Values.Sum(s => s.History.Pending);
        }
    }
}
