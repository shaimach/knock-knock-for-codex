param([ValidateRange(5,300)][int]$Seconds = 60, [string]$InsightsDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class AlertWindowProbe {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern IntPtr FindWindow(string className, string title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
'@
if ($InsightsDirectory) {
    $desktop = Join-Path $InsightsDirectory 'Axe.Windows.Desktop.dll'
    $assembly = [Reflection.Assembly]::LoadFrom($desktop)
    $automation = [Activator]::CreateInstance([Type]::GetTypeFromCLSID([guid]'FF48DBA4-60EF-4201-AA87-54103EEF594E'))
    $fromHandle = $assembly.GetType('UIAutomationClient.IUIAutomation').GetMethod('ElementFromHandle')
    $inspect = $assembly.GetType('Axe.Windows.Desktop.UIAutomation.DesktopElement').GetConstructors()[0]
}
$root = [Windows.Automation.AutomationElement]::RootElement
$names = 'Approve','Approve for session','Decline' | ForEach-Object {
    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $_)
}
$buttons = [Windows.Automation.OrCondition]::new([Windows.Automation.Condition[]]$names)
$end = [DateTime]::UtcNow.AddSeconds($Seconds)
$previous = $null
while ([DateTime]::UtcNow -lt $end) {
    $windows = $root.FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition)
    $owners = foreach ($w in $windows) {
        try {
            $process = Get-Process -Id $w.Current.ProcessId -ErrorAction Stop
            if ($process.Name -notin 'ChatGPT','Codex','ShellHost','ShellExperienceHost','explorer') { continue }
            $class = $w.Current.ClassName
            if ($process.Name -eq 'explorer' -and $class -notmatch 'Toast|Notification') { continue }
            $found = $w.FindAll([Windows.Automation.TreeScope]::Descendants, $buttons)
            $labels = @($found | ForEach-Object { $_.Current.Name } | Sort-Object -Unique)
            if ($labels.Count -or $process.Name -in 'ChatGPT','Codex') {
                $handle = $w.Current.NativeWindowHandle
                if ($InsightsDirectory -and $handle) {
                    $raw = $fromHandle.Invoke($automation, @([IntPtr]::new($handle)))
                    $element = $inspect.Invoke(@($raw, $false, $true))
                    if ($element.ProcessId) { $class = '{0}/pid={1}' -f $element.ClassName,$element.ProcessId }
                }
                '{0}/{1}/{2} [{3}]' -f $process.Name, $class, $handle, ($labels -join ', ')
            }
        } catch [Windows.Automation.ElementNotAvailableException] { }
          catch [Microsoft.PowerShell.Commands.ProcessCommandException] { }
    }
    $hwnd = [AlertWindowProbe]::FindWindow($null, 'Codex needs your permission')
    $visible = [AlertWindowProbe]::IsWindowVisible($hwnd)
    $state = "indicator=$visible foreground=$([AlertWindowProbe]::GetForegroundWindow()) windows=$($owners -join ' | ')"
    if ($state -ne $previous) { Write-Output "$([DateTime]::UtcNow.ToString('HH:mm:ss.fff')) $state"; $previous = $state }
    Start-Sleep -Milliseconds 300
}
