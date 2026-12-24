using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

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
            state.Observe(Line(9, ack + "null"));
            Check(state.Pending == 0, "Last cancellation did not clear");
        }
        private static void Rotation()
        {
            string root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            string dir = Path.Combine(root, DateTime.UtcNow.ToString("yyyy/MM/dd"));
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
                File.WriteAllText(rotated, Open(5, "a", 1, "fileChange") + "\n");
                Check(logs.Poll(processes) == 1, "Truncated file was skipped");
                Check(logs.Poll(new Dictionary<int, DateTime>()) == 0, "Exited app kept a pending request");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void PhoneApproval()
        {
            string root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            string day = Path.Combine(root, DateTime.UtcNow.ToString("yyyy/MM/dd"));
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
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        private static void Window()
        {
            using (var indicator = new Indicator())
            {
                IntPtr before = GetForegroundWindow();
                indicator.SetPending(2);
                Application.DoEvents();
                using (var originalTitle = new Font("Segoe UI", 11, FontStyle.Bold))
                using (var originalDetail = new Font("Segoe UI", 9))
                {
                    Size original = TextRenderer.MeasureText(Indicator.Heading, originalTitle);
                    int pad = Math.Max(12, original.Height * 2 / 3);
                    int subtitle = TextRenderer.MeasureText("2 approvals pending  ·  Open Codex", originalDetail).Height;
                    Check(indicator.ClientSize == new Size(2 * (original.Width + 2 * pad),
                        2 * (original.Height + subtitle + 2 * pad + 3)), "Alert dimensions must double at the current DPI");
                    Console.WriteLine("Alert client size: " + indicator.ClientSize);
                }
                int flags = GetWindowLong(indicator.Handle, -20);
                Check(indicator.Visible && (flags & 8) != 0 && (flags & 0x08000000) != 0,
                    "Window must be visible, topmost and nonactivating");
                Check(GetForegroundWindow() == before, "Showing the indicator took keyboard focus");
                using (var pixels = new Bitmap(indicator.Width, indicator.Height))
                {
                    indicator.DrawToBitmap(pixels, indicator.ClientRectangle);
                    Color start = pixels.GetPixel(indicator.Width - 10, indicator.Height / 2);
                    Color edge = pixels.GetPixel(1, 1);
                    System.Threading.Thread.Sleep(1350);
                    Application.DoEvents();
                    indicator.DrawToBitmap(pixels, indicator.ClientRectangle);
                    Color peak = pixels.GetPixel(indicator.Width - 10, indicator.Height / 2);
                    Check(peak.G > start.G + 80, "The background did not pulse from orange to yellow");
                    Check(pixels.GetPixel(1, 1) == edge, "Border should remain steady");
                }
                indicator.SetPending(1);
                Check(indicator.Visible, "One pending must stay visible");
                indicator.SetPending(0);
                Check(!indicator.Visible, "Last answer must hide the window");
                Console.WriteLine("Window check used foreground HWND " + before);
            }
        }
        [STAThread]
        private static void Main(string[] args)
        {
            Decisions();
            Cancellation();
            Rotation();
            PhoneApproval();
            if (Array.IndexOf(args, "--window") >= 0) Window();
            Console.WriteLine("Passed " + checks + " checks.");
        }
    }
}
