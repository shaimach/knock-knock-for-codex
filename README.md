# Knock Knock for Codex

Double-click **KnockKnockForCodex.exe** to start the Windows tray utility. When Codex requests approval, a small topmost window appears on the monitor containing the pointer. Its background cycles from orange to yellow and back every three seconds. Click it to bring Codex forward. Make the decision in Codex or its Windows banner. Right-click the tray icon and choose **Exit Knock Knock for Codex** to quit.

## Start automatically on Windows

Copy `KnockKnockForCodex.exe` into `%LOCALAPPDATA%\Programs\Knock Knock for Codex`. Press **Win + R**, enter `shell:startup`, and create a shortcut there named **Knock Knock for Codex** pointing to the installed executable. Double-click the shortcut to start it now. The orange question-mark icon beside the clock shows that the helper is running. Windows starts it again each time you sign in, and it watches for approvals whenever the Codex desktop app opens.

To update, exit the helper from its tray menu, replace the installed executable, and launch the shortcut. To turn off automatic startup, remove the shortcut from `shell:startup`.

## How the detector works

The helper reads desktop diagnostics for the running `OpenAI.Codex_2p2nqsd0c76g0` package. At startup it replays the current launch's records, then checks for additions roughly every 750 ms. It groups files by desktop launch UUID and correlates requests by method and request ID across rotations and conversations. An answer removes one request. A successful turn interruption clears requests belonging to that conversation that preceded the interruption. Dismissing or clicking a notification does not itself resolve a request.

These diagnostics depend on the Codex desktop version. On version `26.1215.5372.0`, the December 23 sample had openings for 15 of 23 command responses. An approval can go undetected when Codex omits the opening record, and a missing resolution can leave the indicator visible. The helper recognizes command, file-change and permission-grant requests. Filesystem and network grants share the permission-grant event type. Live coverage for those grants and cancellation is unverified.

When a phone answers a request, the desktop response record can be missing. For chats with outstanding requests the helper also reads turn lifecycle records in the local Codex sessions folder. It clears the request when its own turn finishes or aborts. If the turn cannot be identified, the helper continues waiting for a desktop resolution.

## Build and test

Run these commands in PowerShell on 64-bit Windows with .NET Framework 4.x. Exit any running copy before rebuilding the executable.

```powershell
.\build.ps1
.\build.ps1 -Test
.\build.ps1 -WindowTest
```

The window test briefly displays the real indicator, checks its foreground and topmost behavior, and samples pixels to verify that the background changes while the border stays steady. Detector tests cover concurrent chats, different decisions, banner dismissal, cancellation, partial writes, and rotation. Replaying a real overlapping pair from December 24 produced pending counts of 1, 2, 1, and 0.

For a live inspection, run the following in Windows PowerShell while the helper is active. It reports changes in indicator visibility, foreground window handle, and the windows exposing approval controls. To use an installed copy of Accessibility Insights, add `-InsightsDirectory` with the directory containing `Axe.Windows.Desktop.dll`.

```powershell
.\tests\Observe-Desktop.ps1 -Seconds 90
```

To repeat the acceptance check, keep typing in another app as two chats request permission. Dismiss one Windows banner, answer the other request, then cancel the remaining turn. The count should stay at two after dismissal, fall to one after the answer, and disappear after cancellation. Repeat with Codex focused and minimized, and exercise a file grant and a network grant separately.

## License

The project source code is licensed under the [Apache License 2.0](LICENSE). OpenAI’s names and logos are trademarks of their respective owner.
