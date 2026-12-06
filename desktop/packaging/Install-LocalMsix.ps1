#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$MsixPath = (Join-Path $PSScriptRoot '..\..\release\local\PersonalStudyDesk.msix'),
    [string]$CerPath = (Join-Path $PSScriptRoot '..\..\release\local\PersonalStudyDesk-Local.cer')
)

$ErrorActionPreference = 'Stop'
$msix = [IO.Path]::GetFullPath($MsixPath)
$cer = [IO.Path]::GetFullPath($CerPath)
if (-not (Test-Path -LiteralPath $msix)) { throw "找不到安装包：$msix" }

$principal = New-Object System.Security.Principal.WindowsPrincipal(
    [System.Security.Principal.WindowsIdentity]::GetCurrent())
$isAdmin = $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    $arguments = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -MsixPath "{1}" -CerPath "{2}"' -f `
        $PSCommandPath, $msix, $cer
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $arguments
    Write-Host '已请求管理员权限，请在弹出窗口中确认安装。'
    return
}

if (Test-Path -LiteralPath $cer) {
    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cer)
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store(
        'TrustedPeople', [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
    $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    try {
        $existing = @($store.Certificates | Where-Object { $_.Thumbprint -eq $certificate.Thumbprint })
        if ($existing.Count -eq 0) {
            $store.Add($certificate)
            Write-Host '已把本地证书加入「受信任人」（本地计算机）。'
        }
    } finally {
        $store.Close()
    }
}

Get-Process PersonalWorkbench -ErrorAction SilentlyContinue | Stop-Process -Force
Add-AppxPackage -Path $msix -ForceApplicationShutdown

$package = Get-AppxPackage -Name 'PersonalStudyDesk.Local'
if ($null -eq $package) { throw '安装命令完成，但没有找到 PersonalStudyDesk.Local。请查看系统事件日志。' }
[pscustomobject]@{
    Package = $package.PackageFullName
    Version = $package.Version
    InstallLocation = $package.InstallLocation
    Status = $package.Status
} | Format-List
Write-Host '安装完成。'
if ($Host.Name -eq 'ConsoleHost') { Read-Host '按 Enter 关闭' | Out-Null }
