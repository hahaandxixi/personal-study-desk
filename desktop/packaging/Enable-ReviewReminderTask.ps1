#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Time = '20:00',
    [string]$ExePath = (Join-Path $PSScriptRoot '..\..\PersonalWorkbench.exe'),
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$name = 'PersonalStudyDesk Review Reminder'

if ($Remove) {
    & schtasks.exe /Delete /TN $name /F
    exit $LASTEXITCODE
}

$exe = (Resolve-Path -LiteralPath $ExePath).Path
$target = if ($exe -match ' ') { '"' + $exe + '" --remind' } else { $exe + ' --remind' }
& schtasks.exe /Create /TN $name /SC DAILY /ST $Time /TR $target /IT /F
exit $LASTEXITCODE
