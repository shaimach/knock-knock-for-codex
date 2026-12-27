[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $PSScriptRoot 'KnockKnockForCodex.exe'
$sources = @('ApprovalLog.cs', 'KnockKnockClient.cs', 'PermissionAlert.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$options = @('/nologo', '/optimize+', '/warnaserror+', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll')
$options += '/win32icon:' + (Join-Path $PSScriptRoot 'KnockKnockForCodex.ico')
if (!$Test) {
    & $csc @options /target:winexe "/out:$out" @sources
    if ($LASTEXITCODE) { throw 'Could not compile the alert.' }
    Write-Output "Built $out"
}
else {
    $temp = Join-Path ([IO.Path]::GetTempPath()) ("PermissionAlertTests-" + [guid]::NewGuid() + '.exe')
    try {
        & $csc @options /target:exe /main:KnockKnockForCodex.Tests "/out:$temp" @sources (Join-Path $PSScriptRoot 'tests\Tests.cs')
        if ($LASTEXITCODE) { throw 'Could not compile tests.' }
        & $temp
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
