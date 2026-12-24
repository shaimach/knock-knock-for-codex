param([switch]$Test, [switch]$WindowTest)
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $PSScriptRoot 'CodexPermissionAlert.exe'
$sources = @('ApprovalLog.cs', 'PermissionAlert.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$options = @('/nologo', '/optimize+', '/warnaserror+', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll')
$options += '/win32icon:' + (Join-Path $PSScriptRoot 'CodexKnockKnock.ico')
if (!$Test -and !$WindowTest) {
    & $csc @options /target:winexe "/out:$out" @sources
    if ($LASTEXITCODE) { throw 'Could not compile the alert.' }
    Write-Output "Built $out"
}
if ($Test -or $WindowTest) {
    $temp = Join-Path ([IO.Path]::GetTempPath()) ("PermissionAlertTests-" + [guid]::NewGuid() + '.exe')
    try {
        & $csc @options /target:exe /main:CodexPermissionAlert.Tests "/out:$temp" @sources (Join-Path $PSScriptRoot 'tests\Tests.cs')
        if ($LASTEXITCODE) { throw 'Could not compile tests.' }
        if ($WindowTest) { & $temp --window } else { & $temp }
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
