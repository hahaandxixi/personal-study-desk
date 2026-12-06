#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$CandidatePath,
    [Parameter(Mandatory)] [ValidatePattern('\A[0-9A-Fa-f]{40}\z')] [string]$CertificateThumbprint,
    [Parameter(Mandatory)] [string]$TimestampUrl,
    [Parameter(Mandatory)] [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$codeSigningOid = '1.3.6.1.5.5.7.3.3'
$timeStampingOid = '1.3.6.1.5.5.7.3.8'

function Resolve-LocalExePath([string]$Path) {
    $provider = $null
    $drive = $null
    $resolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath(
        $Path, [ref]$provider, [ref]$drive)
    if ($provider.Name -ne 'FileSystem' -or $resolved -notmatch '\A[A-Z]:\\' -or
        [IO.Path]::GetExtension($resolved) -ne '.exe') {
        throw "Expected a local .exe path: $Path"
    }
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($resolved)).DriveType -eq 'Network') {
        throw "Expected a local drive: $Path"
    }
    return $resolved
}

function Test-CertificateEku($Certificate, [string]$Oid) {
    $extension = $Certificate.Extensions['2.5.29.37']
    return $null -ne $extension -and $Oid -in $extension.EnhancedKeyUsages.Value
}

function Assert-CertificateChain($Certificate, [string]$Oid, [string]$Purpose) {
    $chain = [System.Security.Cryptography.X509Certificates.X509Chain]::new()
    try {
        $policy = $chain.ChainPolicy
        $policy.RevocationMode = 'Online'
        $policy.RevocationFlag = 'ExcludeRoot'
        $policy.VerificationFlags = 'NoFlag'
        [void]$policy.ApplicationPolicy.Add([System.Security.Cryptography.Oid]::new($Oid))
        if (-not $chain.Build($Certificate)) {
            $status = $chain.ChainStatus.Status -join ', '
            throw "The $Purpose certificate did not pass Windows chain validation: $status"
        }
    } finally {
        $chain.Dispose()
    }
}

$candidate = Resolve-LocalExePath $CandidatePath
$output = Resolve-LocalExePath $OutputPath
if (-not [IO.File]::Exists($candidate)) {
    throw "Candidate executable was not found: $candidate"
}
if ($candidate -eq $output -or [IO.File]::Exists($output) -or [IO.Directory]::Exists($output)) {
    throw "Output must be a new, distinct path: $output"
}
$outputDirectory = [IO.Path]::GetDirectoryName($output)
if (-not [IO.Directory]::Exists($outputDirectory)) {
    throw "Output directory was not found: $outputDirectory"
}

# Set-AuthenticodeSignature uses a legacy Authenticode timestamp endpoint over HTTP.
$timestampUri = $null
if (-not [Uri]::TryCreate($TimestampUrl, [UriKind]::Absolute, [ref]$timestampUri) -or
    -not $timestampUri.IsWellFormedOriginalString() -or $timestampUri.Scheme -ne 'http' -or
    $timestampUri.UserInfo -or $timestampUri.Fragment) {
    throw 'Supply a trusted http:// Authenticode timestamp URL without credentials or a fragment.'
}

$certificate = Get-ChildItem -LiteralPath 'Cert:\CurrentUser\My' |
    Where-Object Thumbprint -eq $CertificateThumbprint
if ($null -eq $certificate) {
    throw "Certificate $CertificateThumbprint was not found in Cert:\CurrentUser\My."
}
if (-not $certificate.HasPrivateKey -or -not (Test-CertificateEku $certificate $codeSigningOid)) {
    throw 'The certificate must have a private key and the Code Signing EKU.'
}

Assert-CertificateChain $certificate $codeSigningOid 'signing'

# Reserve a new staging file beside the output so publishing stays on the same volume.
$stagedPath = [IO.Path]::Combine($outputDirectory, ".sign-$([Guid]::NewGuid().ToString('N')).exe")
$stagingHandle = [IO.File]::Open($stagedPath, [IO.FileMode]::CreateNew)
try {
    $stagingHandle.Dispose()
    [IO.File]::Copy($candidate, $stagedPath, $true)
    ([IO.FileInfo]::new($stagedPath)).IsReadOnly = $false

    $signed = Set-AuthenticodeSignature -LiteralPath $stagedPath -Certificate $certificate `
        -HashAlgorithm SHA256 -TimestampServer $timestampUri.AbsoluteUri
    if ($signed.Status -ne 'Valid') {
        throw "Authenticode signing failed: $($signed.StatusMessage)"
    }

    $signature = Get-AuthenticodeSignature -LiteralPath $stagedPath
    if ($signature.Status -ne 'Valid' -or $signature.SignatureType -ne 'Authenticode') {
        throw "Windows did not verify a valid embedded Authenticode signature: $($signature.StatusMessage)"
    }
    if ($signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
        throw 'The verified signer does not match the requested certificate.'
    }
    if ($null -eq $signature.TimeStamperCertificate -or
        -not (Test-CertificateEku $signature.TimeStamperCertificate $timeStampingOid)) {
        throw 'The signature must include a timestamp with the Time Stamping EKU.'
    }

    Assert-CertificateChain $signature.TimeStamperCertificate $timeStampingOid 'timestamp'

    [IO.File]::Move($stagedPath, $output)
    $stagedPath = $null
    $output
} finally {
    if ($stagedPath -and [IO.File]::Exists($stagedPath)) {
        ([IO.FileInfo]::new($stagedPath)).IsReadOnly = $false
        [IO.File]::Delete($stagedPath)
    }
}
