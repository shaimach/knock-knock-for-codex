using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace KnockKnockForCodex
{
    internal static class Tests
    {
        private static int checks;
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }
        private static string Line(int second, string text)
        {
            return "2026-12-23T12:00:" + second.ToString("D2") + ".000Z info " + text;
        }
        private static string Open(int time, string thread, int id, string kind)
        {
            return Line(time, "[electron-message-handler] [desktop-notifications] received approval conversationId=" +
                thread + " kind=" + kind + " rendererWindowFocused=false requestId=" + id);
        }
        private static string Answer(int time, int id, string method, string response)
        {
            return Line(time, "[host-app-server-manager] Sending server response id=" + id +
                " method=item/" + method + "/requestApproval response=" + response);
        }
        private static void Decisions()
        {
            var state = new ApprovalHistory();
            foreach (string decision in new[] { "accept", "acceptForSession", "decline", "cancel" })
            {
                state = new ApprovalHistory();
                state.Observe(Open(0, "a", 5, "commandExecution"));
                state.Observe(Open(0, "a", 5, "commandExecution"));
                state.Observe(Open(1, "b", 6, "fileChange"));
                state.Observe(Line(2, "[desktop-notifications] notification dismissed notificationId=approval-local-5"));
                state.Observe(Line(2, "[desktop-notifications] notification action actionId=approve-session"));
                state.Observe(Line(2, "[AppServerConnection] response_routed method=turn/completed"));
                state.Observe(Answer(3, 5, "permissions", "{}"));
                Check(state.Pending == 2, "Unrelated responses, duplicates or banner actions changed pending state");
                state.Observe(Answer(4, 5, "commandExecution", "{\"decision\":\"" + decision + "\"}"));
                Check(state.Pending == 1, "First decision cleared both requests");
                state.Observe(Answer(6, 6, "fileChange", "{\"decision\":\"accept\"}"));
                Check(state.Pending == 0, "Last answer did not clear");
            }
            foreach (string permission in new[] { "{\"fileSystem\":{\"read\":[\"example\"]}}", "{\"network\":{\"enabled\":true}}" })
            {
                state = new ApprovalHistory();
                state.Observe(Open(0, "a", 7, "permissionRequest"));
                Check(state.Pending == 1, "Permission request did not open");
                state.Observe(Answer(1, 7, "permissions", "{\"scope\":\"turn\",\"permissions\":" + permission + "}"));
                Check(state.Pending == 0, "Permission grant did not clear");
            }
            state.Observe(Line(3, "[desktop-notifications] received approval conversationId=a kind=userInput requestId=8"));
            state.Observe(Line(4, "[desktop-notifications] show notification kind=reply"));
            Check(state.Pending == 0, "Ordinary conversation showed an alert");
        }
        private static void HostApprovals()
        {
            const string header = "2026-12-23T12:00:00Z debug [host-app-server-manager] Received server request id=13 method=item/";
            const string parameters = "/requestApproval params={\"threadId\":\"a\",\"turnId\":\"t\"}";
            foreach (string method in new[] { "commandExecution", "fileChange", "permissions" })
            {
                var history = new ApprovalHistory();
                history.Observe(header + method + parameters);
                Check(history.Pending == 1 && history.PendingConversations.Single() == "a",
                    "Host request must open before the desktop notification handler runs");
                string kind = method == "permissions" ? "permissionRequest" : method;
                history.Observe(Open(1, "a", 13, kind));
                Check(history.Pending == 1, "UI notification duplicated host approval");
                history.Observe(Answer(2, 13, method, "{}"));
                history.Observe(Open(3, "a", 13, kind));
                Check(history.Pending == 0, "Late UI notification reopened an answered host approval");
            }
            var oversized = new ApprovalHistory();
            oversized.Observe(header + "commandExecution/requestApproval params={\"command\":\"partial");
            Check(oversized.Pending == 1, "Truncated params lost an approval with a complete ID");
            oversized.Observe(Answer(3, 13, "commandExecution", "{}"));
            Check(oversized.Pending == 0, "Response did not clear a truncated request");
            oversized.Observe(header + "tool/call params={\"text\":\"method=item/fileChange/requestApproval\"}");
            Check(oversized.Pending == 0, "Unrelated tool payload was treated as an approval");
        }
        private static void Cancellation()
        {
            var state = new ApprovalHistory();
            string interrupt = "[host-app-server-manager] Sending turn interrupt callSite=interruptConversationSelf hostId=local reason=user-stop threadId=a turnId=t";
            string ack = "[AppServerConnection] response_routed conversationId=a hadPending=true method=turn/interrupt errorCode=";
            state.Observe(Open(0, "a", 1, "commandExecution"));
            state.Observe(Open(1, "b", 2, "commandExecution"));
            state.Observe(Line(2, interrupt));
            state.Observe(Line(3, ack + "error"));
            Check(state.Pending == 2, "Failed interruption cleared a request");
            state.Observe(Line(4, interrupt));
            state.Observe(Open(5, "a", 3, "commandExecution"));
            state.Observe(Line(6, ack + "null"));
            Check(state.Pending == 2, "Cancellation affected a different conversation or a later request");
            state.Observe(Answer(7, 2, "commandExecution", "{}"));
            state.Observe(Line(8, interrupt));
            state.Observe(Line(9, "[AppServerConnection] response_routed conversationId=a hadPending=true errorCode=null method=turn/interrupt"));
            Check(state.Pending == 0, "Last cancellation did not clear");
        }
        private static void Rotation()
        {
            string root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            string dir = Path.Combine(root, DateTime.UtcNow.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            try
            {
                string prefix = "codex-desktop-" + Guid.NewGuid() + "-";
                string file = Path.Combine(dir, prefix + "100-t0-i1-000000-0.log");
                string host = Path.Combine(dir, prefix + "101-t0-i1-000000-0.log");
                string stale = Path.Combine(dir, "codex-desktop-" + Guid.NewGuid() + "-90-t0-i1-000000-0.log");
                File.WriteAllText(stale, Open(0, "old-launch", 9, "commandExecution") + "\n");
                var processes = new Dictionary<int, DateTime> { { 100, DateTime.UtcNow.AddMinutes(-1) } };
                var logs = new DesktopLogs(root);
                File.WriteAllText(file, Open(1, "a", 1, "commandExecution") + "\n");
                Check(logs.Poll(processes) == 1, "Startup replay or app launch isolation failed");
                File.WriteAllText(host, Answer(3, 2, "commandExecution", "{}") + "\r\n");
                Check(logs.Poll(processes) == 1, "Unmatched response cleared request");
                File.AppendAllText(file, Open(2, "b", 2, "commandExecution") + "\n");
                Check(logs.Poll(processes) == 1, "Late opener resurrected an answered request");
                string rotated = Path.Combine(dir, prefix + "101-t0-i1-000000-1.log");
                string record = Answer(4, 1, "commandExecution", "{\"decision\":\"accept\"}") + new string(' ', 200);
                File.WriteAllText(rotated, record);
                Check(logs.Poll(processes) == 1, "Partial record was applied");
                File.AppendAllText(rotated, "\r\n");
                Check(logs.Poll(processes) == 0, "Cross-file answer after rotation was lost");
                File.AppendAllText(host, "2026-12-23T12:00:07Z debug [host-app-server-manager] Received server request " +
                    "id=13 method=item/commandExecution/requestApproval params={\"threadId\":\"b\",\"turnId\":\"t\"}\r\n");
                Check(logs.Poll(processes) == 1, "Host-only approval did not reach the poller");
                File.AppendAllText(host, Answer(8, 13, "commandExecution", "{}") + "\r\n");
                File.AppendAllText(file, Open(9, "b", 13, "commandExecution") + "\r\n");
                Check(logs.Poll(processes) == 0 && new DesktopLogs(root).Poll(processes) == 0,
                    "Late desktop notification reopened the request during polling or replay");
                File.WriteAllText(rotated, Open(5, "a", 1, "fileChange") + "\n");
                Check(logs.Poll(processes) == 1, "Truncated file was skipped");
                Check(logs.Poll(new Dictionary<int, DateTime>()) == 0, "Exited app kept a pending request");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void PhoneApproval()
        {
            string root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            string day = Path.Combine(root, DateTime.UtcNow.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(day);
            try
            {
                string chat = Guid.NewGuid().ToString();
                string rollout = Path.Combine(root, "rollout-test-" + chat + ".jsonl");
                string desktop = Path.Combine(day, "codex-desktop-" + Guid.NewGuid() + "-123-test.log");
                File.WriteAllText(desktop, Open(1, chat, 89, "commandExecution") + "\n" +
                    Open(2, "another-chat", 90, "commandExecution") + "\n");
                string record = "{\"timestamp\":\"2026-12-23T12:00:";
                string payload = ".000Z\",\"ordinal\":1,\"type\":\"event_msg\",\"payload\":{\"type\":\"";
                File.WriteAllText(rollout, record + "00" + payload +
                    "task_started\",\"turn_attribution\":{\"turn_id\":\"t\"},\"turn_id\":\"t\"}}\n");
                var logs = new DesktopLogs(root, root);
                var processes = new Dictionary<int, DateTime> { { 123, DateTime.UtcNow.AddMinutes(-1) } };
                Check(logs.Poll(processes) == 2, "A genuinely pending phone approval was hidden");
                File.AppendAllText(rollout, record + "03" + payload + "task_complete\",\"turn_id\":\"old\"}}\n");
                Check(logs.Poll(processes) == 2, "An unrelated turn cleared a pending request");
                File.AppendAllText(rollout, record + "04" + payload +
                    "task_complete\",\"root_turn_id\":\"t\",\"turn_id\":\"t\"}}\n");
                Check(logs.Poll(processes) == 1, "Missing desktop answer left the mobile approval on screen");
                Check(new DesktopLogs(root, root).Poll(processes) == 1, "Restart resurrected a finished turn");
            }
            finally { Directory.Delete(root, true); }
        }
        private static Dictionary<string, object> ReadAlert(string path)
        {
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdInfo { public ulong Volume; public Guid Id; }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle file,
            int informationClass, out FileIdInfo info, int size);

        private static Guid FileId(string path)
        {
            using (var file = File.OpenRead(path))
            {
                FileIdInfo info;
                if (!GetFileInformationByHandleEx(file.SafeFileHandle, 18 /* FileIdInfo */, out info, Marshal.SizeOf(typeof(FileIdInfo))))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                return info.Id;
            }
        }

        private static void PublishApprovals()
        {
            const string variable = "KNOCK_KNOCK_ALERTS_DIR";
            string previous = Environment.GetEnvironmentVariable(variable);
            string dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            string path = Path.Combine(dir, "codex.json");
            Environment.SetEnvironmentVariable(variable, dir);
            try
            {
                using (var client = new KnockKnockClient())
                {
                    client.SetPending(0); // First run, no alerts directory yet.
                    client.SetPending(1);
                    Check(File.Exists(path), "First approval did not create the alerts directory");
                }
                File.WriteAllText(path, "stale");
                using (var client = new KnockKnockClient())
                {
                    client.SetPending(0);
                    Check(!File.Exists(path), "Startup left a stale alert");
                    client.SetPending(1);
                    var alert = ReadAlert(path);
                    Check(alert.Count == 11 && (string)alert["id"] == "codex" && (string)alert["source"] == "codex" &&
                        (int)alert["priority"] == 10 && (string)alert["title"] == "Codex needs your permission" &&
                        (string)alert["detail"] == "1 approval pending" && (string)alert["actionLabel"] == "Open Codex",
                        "Unexpected alert fields");
                    var target = (Dictionary<string, object>)alert["activate"];
                    Check(target.Count == 3 && (string)target["packageFamily"] == "OpenAI.Codex_2p2nqsd0c76g0" &&
                        (string)target["aumid"] == "OpenAI.Codex_2p2nqsd0c76g0!App" &&
                        ((System.Collections.IEnumerable)target["processNames"]).Cast<string>().SequenceEqual(new[] { "ChatGPT", "Codex" }),
                        "Wrong Codex activation target");
                    using (var process = Process.GetCurrentProcess())
                        Check((int)alert["ownerPid"] == process.Id, "Wrong alert owner");
                    Check(!(bool)alert["clearOnFocus"] && !(bool)alert["clearOnClick"], "Activation would clear the alert");
                    DateTimeOffset updated;
                    Check(DateTimeOffset.TryParseExact((string)alert["updatedAtUtc"], "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out updated) && updated.Offset == TimeSpan.Zero, "Expected a UTC timestamp");

                    // Deny replacement to prove that a failed publication preserves the old file and is retried.
                    Guid originalId = FileId(path);
                    string originalJson = File.ReadAllText(path);
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        bool failed = false;
                        try { client.SetPending(2); }
                        catch (IOException) { failed = true; }
                        Check(failed && File.ReadAllText(path) == originalJson && Directory.GetFiles(dir).Length == 1,
                            "Locked replacement changed the old alert or left a temporary file");
                    }
                    client.SetPending(2);
                    Check(FileId(path) != originalId && (string)ReadAlert(path)["detail"] == "2 approvals pending",
                        "Count change did not replace the file atomically");
                    client.SetPending(1);
                    Check((string)ReadAlert(path)["detail"] == "1 approval pending", "Decreasing count did not update the detail");
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                        client.SetPending(1); // Any attempt to replace the file would fail.
                    File.Delete(path);
                    client.SetPending(1);
                    Check(!File.Exists(path), "An unchanged count resurrected a dismissed alert");
                    client.SetPending(2);
                    Check((string)ReadAlert(path)["detail"] == "2 approvals pending", "New count did not restore the dismissed alert");
                    client.SetPending(0);
                    Check(!File.Exists(path), "Zero count left an alert");
                    client.SetPending(1);
                }
                Check(Directory.GetFiles(dir).Length == 0, "Watcher exit left an alert or temporary file");
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, previous);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
        [STAThread]
        private static void Main()
        {
            Decisions();
            HostApprovals();
            Cancellation();
            Rotation();
            PhoneApproval();
            PublishApprovals();
            Console.WriteLine("Passed " + checks + " checks.");
        }
    }
}
