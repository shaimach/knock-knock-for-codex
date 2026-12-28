# Knock Knock for Codex

Run [**KnockKnock.exe**](https://github.com/shaimach/knock-knock) and **KnockKnockForCodex.exe**. The watcher detects Codex approval requests. The shared [**Knock Knock**](https://knockknock.machnes.org) tray app displays “Codex needs your permission” with the pending count. Click **Open Codex** to bring Codex forward. The alert stays visible until the requests are answered or canceled. To dismiss a stuck alert, click **×**. It stays dismissed until the pending count changes.

The watcher's own tray icon shows its status. Right-click it and choose **Exit Knock Knock for Codex** to stop watching and clear the Codex alert.

## Manual installation

> **Want Codex to install it for you?** Paste the ready-made install prompt from [knockknock.machnes.org/#install](https://knockknock.machnes.org/#install).

1. Install the shared [**Knock Knock**](https://github.com/shaimach/knock-knock/blob/main/README.md#manual-installation) tray app ([`KnockKnock.exe`](https://github.com/shaimach/knock-knock/raw/main/KnockKnock.exe)) into `%LOCALAPPDATA%\Programs\Knock Knock` and add it to `shell:startup`.
2. Download [`KnockKnockForCodex.exe`](https://github.com/shaimach/knock-knock-for-codex/raw/main/KnockKnockForCodex.exe) (or build it with `.\build.ps1`) and place it in `%LOCALAPPDATA%\Programs\Knock Knock for Codex`.
3. Press **Win + R**, enter `shell:startup`, and create a shortcut named **Knock Knock for Codex** pointing to `%LOCALAPPDATA%\Programs\Knock Knock for Codex\KnockKnockForCodex.exe`.
4. Double-click both shortcuts to start them now. The orange door-knocker and question-mark icons beside the clock show that both apps are running. Windows starts them again each time you sign in, and the watcher monitors for approvals whenever the Codex desktop app opens.

To update the watcher, exit it from its tray menu, replace the installed executable, and launch the shortcut. To turn off automatic startup for the watcher, remove its shortcut from `shell:startup`.

## How the detector works

The helper reads desktop diagnostics for the running `OpenAI.Codex_2p2nqsd0c76g0` package. At startup it replays the current launch's records, then checks for additions roughly every 750 ms. It groups files by desktop launch UUID and correlates requests by method and request ID across rotations and conversations. An answer removes one request. A successful turn interruption clears requests belonging to that conversation that preceded the interruption. Dismissing or clicking a notification does not itself resolve a request.

These diagnostics depend on the Codex desktop version. On version `26.1215.5372.0`, the December 23 sample had openings for 15 of 23 command responses. An approval can go undetected when Codex omits the opening record, and a missing resolution can leave the indicator visible. The helper recognizes command, file-change and permission-grant requests. Filesystem and network grants share the permission-grant event type. Live coverage for those grants and cancellation is unverified.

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
