#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$ProjectPath,
    [Parameter(Mandatory)] [string]$OutputPath,
    [version]$Version = '1.0.0.0',
    [string]$CandidatePath,
    [string]$CertificateThumbprint,
    [string]$CertificateSubject = 'CN=Personal Study Desk Local Development',
    [string]$SdkToolsPath,
    [string]$TimestampUrl,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not $CandidatePath) { $CandidatePath = Join-Path $project 'PersonalWorkbench.exe' }
$CandidatePath = (Resolve-Path -LiteralPath $CandidatePath).Path
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
if ($Version.Revision -lt 0) { throw '版本号必须写成四段，例如 1.0.4.0。' }
if (Test-Path -LiteralPath $OutputPath) {
    if (-not $Force) { throw "输出已存在：$OutputPath。请提高版本号，或显式加 -Force。" }
    Remove-Item -LiteralPath $OutputPath -Force
}

if (-not $CertificateThumbprint) {
    $candidates = @(Get-ChildItem Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq $CertificateSubject -and $_.HasPrivateKey } |
        Sort-Object NotAfter -Descending)
    if ($candidates.Count -eq 0) {
        throw "找不到本机签名证书（$CertificateSubject）。证书必须在 CurrentUser\My 且带私钥。"
    }
    $CertificateThumbprint = $candidates[0].Thumbprint
}
$certificate = @(Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Thumbprint -eq $CertificateThumbprint })[0]
if ($null -eq $certificate -or -not $certificate.HasPrivateKey) {
    throw "证书 $CertificateThumbprint 不在 CurrentUser\My 或没有私钥。"
}
if ($certificate.NotAfter -lt (Get-Date)) { throw "证书已于 $($certificate.NotAfter) 过期。" }

$packArgs = @{
    ProjectPath = $project
    CandidatePath = $CandidatePath
    OutputPath = $OutputPath
    Version = $Version
}
if ($SdkToolsPath) { $packArgs.SdkToolsPath = $SdkToolsPath }
& (Join-Path $PSScriptRoot 'Build-LocalMsix.ps1') @packArgs
if (-not (Test-Path -LiteralPath $OutputPath)) { throw "打包没有生成 $OutputPath。" }

$signtool = $null
if ($SdkToolsPath) { $signtool = Join-Path $SdkToolsPath 'signtool.exe' }
if (-not $signtool -or -not (Test-Path -LiteralPath $signtool)) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $signtool = @(Get-ChildItem -LiteralPath $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName)[0]
}
if (-not $signtool -or -not (Test-Path -LiteralPath $signtool)) {
    throw '找不到 signtool.exe。请安装 Windows SDK，或通过 -SdkToolsPath 指定 x64 目录。'
}

$signArgs = @('sign', '/fd', 'SHA256', '/sha1', $CertificateThumbprint)
if ($TimestampUrl) { $signArgs += @('/tr', $TimestampUrl, '/td', 'SHA256') }
$signArgs += $OutputPath
& $signtool @signArgs
if ($LASTEXITCODE -ne 0) { throw "signtool 签名失败（退出码 $LASTEXITCODE）。" }

& $signtool verify /pa $OutputPath
if ($LASTEXITCODE -ne 0) { throw "signtool 验证失败（退出码 $LASTEXITCODE）。" }

$signature = Get-AuthenticodeSignature -LiteralPath $OutputPath
if ($signature.Status -ne 'Valid') { throw "Windows 未认可签名：$($signature.StatusMessage)" }
[pscustomobject]@{
    Package = $OutputPath
    Version = $Version.ToString()
    Thumbprint = $signature.SignerCertificate.Thumbprint
    Timestamped = $null -ne $signature.TimeStamperCertificate
    Status = $signature.Status
} | Format-List
