#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$ProjectPath,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$CandidatePath,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$OutputPath,

    [version]$Version = '1.0.0.0',

    [ValidateNotNullOrEmpty()]
    [string]$SdkToolsPath
)

$ErrorActionPreference = 'Stop'

if ($Version.Major -lt 1 -or $Version.Revision -lt 0 -or
    ($Version.Major, $Version.Minor, $Version.Build, $Version.Revision -gt [uint16]::MaxValue)) {
    throw 'Version must have four components from 0 to 65535 and a nonzero major version.'
}

$project = Get-Item -LiteralPath $ProjectPath -Force
if ($project -isnot [IO.DirectoryInfo]) {
    throw 'ProjectPath must be an existing file system directory.'
}
$candidate = Get-Item -LiteralPath $CandidatePath -Force
if ($candidate -isnot [IO.FileInfo] -or $candidate.Extension -ine '.exe') {
    throw 'CandidatePath must be an existing .exe file.'
}

$outputProvider = $null
$outputDrive = $null
$outputFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath(
    $OutputPath, [ref]$outputProvider, [ref]$outputDrive)
if ($outputProvider.Name -ne 'FileSystem' -or [IO.Path]::GetExtension($outputFile) -ine '.msix') {
    throw 'OutputPath must be a file system path ending in .msix.'
}
if (Test-Path -LiteralPath $outputFile) {
    throw "Output already exists: $outputFile"
}

if (-not $SdkToolsPath) {
    $SdkToolsPath = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin\10.0.19041.0\x64'
}
$makeAppx = Get-Item -LiteralPath (Join-Path $SdkToolsPath 'MakeAppx.exe')

$manifest = New-Object System.Xml.XmlDocument
$manifest.XmlResolver = $null
$manifest.Load((Join-Path $PSScriptRoot 'AppxManifest.xml'))
$namespaces = [Xml.XmlNamespaceManager]::new($manifest.NameTable)
$namespaces.AddNamespace('appx', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
$manifest.SelectSingleNode('/appx:Package/appx:Identity', $namespaces).SetAttribute('Version', $Version.ToString())

$projectFiles = @(
    'desktop\Conversation.xaml'
    'desktop\LocalTools.xaml'
    'desktop\Settings.xaml'
    'desktop\KnowledgeTree.xaml'
    'desktop\StudyHub.xaml'
    'desktop\Instructions.xaml'
    'desktop\WorkbenchTheme.xaml'
    'desktop\knowledge-nodes.json'
    'study_desk\study_pages.py'
)
$logoFiles = @(
    'Assets\Square44x44Logo.png'
    'Assets\Square150x150Logo.png'
    'Assets\StoreLogo.png'
)

$outputDirectory = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outputFile)).FullName
$stageName = 'workbench-msix-' + [guid]::NewGuid().ToString('N')
$stage = New-Item -ItemType Directory -Path (Join-Path $outputDirectory $stageName)
try {
    $payload = Join-Path $stage.FullName 'payload'
    $pendingPackage = Join-Path $stage.FullName 'pending.msix'
    [void][IO.Directory]::CreateDirectory((Join-Path $payload 'desktop'))
    [void][IO.Directory]::CreateDirectory((Join-Path $payload 'study_desk'))
    [void][IO.Directory]::CreateDirectory((Join-Path $payload 'Assets'))

    [IO.File]::Copy($candidate.FullName, (Join-Path $payload 'PersonalWorkbench.exe'))
    foreach ($file in $projectFiles) {
        [IO.File]::Copy((Join-Path $project.FullName $file), (Join-Path $payload $file))
    }
    foreach ($file in $logoFiles) {
        [IO.File]::Copy((Join-Path $PSScriptRoot $file), (Join-Path $payload $file))
    }
    [IO.File]::WriteAllText((Join-Path $payload 'workbench-home.txt'), $project.FullName, [Text.UTF8Encoding]::new($false))
    $manifest.Save((Join-Path $payload 'AppxManifest.xml'))

    # Keep MakeAppx's output outside the payload and publish only after a successful pack.
    & $makeAppx.FullName pack /d $payload /p $pendingPackage /no
    if ($LASTEXITCODE -ne 0) {
        throw "MakeAppx failed with exit code $LASTEXITCODE."
    }
    [IO.File]::Move($pendingPackage, $outputFile)
}
finally {
    $stageToRemove = Get-Item -LiteralPath $stage.FullName -Force
    if ($stageToRemove.Parent.FullName -ine $outputDirectory -or $stageToRemove.Name -ine $stageName) {
        throw "Unexpected staging directory: $($stageToRemove.FullName)"
    }
    Remove-Item -LiteralPath $stageToRemove.FullName -Recurse -Force
}

Write-Output $outputFile
