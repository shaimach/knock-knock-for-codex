# Knock Knock for Codex

Run [**KnockKnock.exe**](https://github.com/shaimach/knock-knock) and **KnockKnockForCodex.exe**. The watcher detects Codex approval requests. The shared [**Knock Knock**](https://knockknock.machnes.org) tray app displays “Codex needs your permission” with the pending count. Click **Open Codex** to bring Codex forward. The alert stays visible until the requests are answered or canceled. To dismiss a stuck alert, click **×**. It stays dismissed until the pending count changes.

The watcher's own tray icon shows its status. Right-click it and choose **Exit Knock Knock for Codex** to stop watching and clear the Codex alert.

## Manual installation

> **Want Codex to install it for you?** Paste the ready-made install prompt from [knockknock.machnes.org/#install](https://knockknock.machnes.org/#install).

1. Install the shared [**Knock Knock**](https://github.com/shaimach/knock-knock/blob/main/README.md#manual-installation) tray app ([`KnockKnock.exe`](https://github.com/shaimach/knock-knock/raw/main/KnockKnock.exe)) into `%LOCALAPPDATA%\Programs\Knock Knock` and add it to `shell:startup`.
2. Download [`KnockKnockForCodex.exe`](https://github.com/shaimach/knock-knock-for-codex/raw/main/KnockKnockForCodex.exe) (or build it with `.\build.ps1`) and place it in `%LOCALAPPDATA%\Programs\Knock Knock for Codex`.
3. Press **Win + R**, enter `shell:startup`, and create a shortcut named **Knock Knock for Codex** pointing to `%LOCALAPPDATA%\Programs\Knock Knock for Codex\KnockKnockForCodex.exe`.
4. Double-click both shortcuts to start them now. The orange door-knocker and question-mark icons beside the clock show that both apps are running. Windows starts them again each time you sign in, and the watcher monitors for approvals whenever the Codex desktop app opens.
5. Enable Codex debug logging for your Windows user so the watcher can detect the host's approval requests while you work in another app. Debug logs can include command text and request parameters. Run this in PowerShell:

   ```powershell
   [Environment]::SetEnvironmentVariable('CODEX_MAX_LOG_LEVEL', 'debug', 'User')
   ```

6. Fully quit ChatGPT Desktop and reopen it from the Start menu so it picks up the setting.
7. Ask Codex to wait five seconds and issue one harmless read-only command that requires your approval. Switch to your browser during the wait. Look for the pulsing **Codex needs your permission** alert while the browser still has focus. Answer the request and confirm the alert clears.

To update the watcher, exit it from its tray menu, replace the installed executable, and launch the shortcut. To turn off automatic startup for the watcher, remove its shortcut from `shell:startup`.

## How the detector works

The helper reads desktop diagnostics for the running `OpenAI.Codex_2p2nqsd0c76g0` package. At startup it replays the current launch's records, then checks for additions roughly every 750 ms. It groups files by desktop launch UUID and correlates requests by method and request ID across rotations and conversations. An answer removes one request. A successful turn interruption clears requests belonging to that conversation that preceded the interruption. Dismissing or clicking a notification does not itself resolve a request.

With debug logging enabled, the watcher reads the host's `Received server request` record before the desktop app decides whether to show a notification. It also recognizes the desktop notification record as a fallback. A later notification for the same host request leaves the count unchanged. In a background command-approval test on desktop package `26.1218.6710.0`, the watcher published the alert in 1.93 seconds. The desktop notification record arrived about six minutes after the request. These diagnostic formats depend on the Codex desktop version. The watcher also recognizes file-change and permission-grant requests. Live verification covered a command approval.

When a phone answers a request, the desktop response record can be missing. For chats with outstanding requests the helper also reads turn lifecycle records in the local Codex sessions folder. It clears the request when its own turn finishes or aborts. If the turn cannot be identified, the helper continues waiting for a desktop resolution.

On each change to a positive count the watcher atomically replaces `%LOCALAPPDATA%\KnockKnock\alerts\codex.json`. Zero pending requests, a Codex exit, or a graceful watcher exit clears the file. The alert includes the watcher PID so Knock Knock can remove it after a crash. To test in a separate directory, set `KNOCK_KNOCK_ALERTS_DIR` for both processes before starting them.

## Build and test

Run these commands in PowerShell on 64-bit Windows with .NET Framework 4.x. Exit any copy running directly from the build directory before rebuilding.

```powershell
.\build.ps1
.\build.ps1 -Test
```

The tests use a temporary alerts directory to check the JSON contract, atomic replacement, retries, dismissal, and cleanup. Detector tests cover concurrent chats, different decisions, banner dismissal, cancellation, partial writes, and rotation.

For a live inspection, run the following in Windows PowerShell while both tray apps are active. It reports the shared window title, foreground window handle, and windows exposing approval controls. To use an installed copy of Accessibility Insights, add `-InsightsDirectory` with the directory containing `Axe.Windows.Desktop.dll`.

```powershell
.\tests\Observe-Desktop.ps1 -Seconds 90
```

To repeat the acceptance check, keep typing in another app as two chats request permission. Dismiss one Windows banner, answer the other request, then cancel the remaining turn. The count should stay at two after dismissal, fall to one after the answer, and disappear after cancellation. Repeat with Codex focused and minimized, and exercise a file grant and a network grant separately.

## License

The project source code is licensed under the [Apache License 2.0](LICENSE). OpenAI’s names and logos are trademarks of their respective owner.
