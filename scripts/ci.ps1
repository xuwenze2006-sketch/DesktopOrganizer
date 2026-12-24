[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [ValidatePattern('\A[a-z0-9]+(?:-[a-z0-9]+)+\z')]
    [string]$RuntimeIdentifier = "win-x64",

    [switch]$SkipPublish,
    [switch]$LocalTests,

    [ValidatePattern('\A(?:[0-9]+-[0-9]+|[0-9a-f]{32})\z')]
    [string]$ReportId = [Guid]::NewGuid().ToString("N")
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repositoryRoot "DesktopOrganizer.slnx"
$appProject = Join-Path $repositoryRoot "DesktopOrganizer.csproj"
$testProject = Join-Path $repositoryRoot "tests\DesktopOrganizer.Tests\DesktopOrganizer.Tests.csproj"
$artifacts = Join-Path $repositoryRoot "artifacts"
$publishDirectory = Join-Path $artifacts "publish\$RuntimeIdentifier"
$archivePath = Join-Path $artifacts "DesktopOrganizer-$RuntimeIdentifier.zip"
$hashPath = Join-Path $artifacts "DesktopOrganizer-$RuntimeIdentifier.sha256"

function Invoke-DotNet {
    param(
        [Parameter(Mandatory)]
        [string[]]$Arguments
    )

    Write-Host "dotnet $($Arguments -join ' ')" -ForegroundColor Cyan
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet command failed with exit code $LASTEXITCODE."
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK was not found. Install .NET 10 SDK and retry."
}

$sdkVersionLines = & dotnet --version
$sdkVersionOutput = @($sdkVersionLines) | Select-Object -First 1
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace([string]$sdkVersionOutput)) {
    throw "Unable to query the installed .NET SDK version."
}

[string]$sdkVersion = ([string]$sdkVersionOutput).Trim()
if (-not $sdkVersion.StartsWith("10.", [StringComparison]::Ordinal)) {
    throw "DesktopOrganizer requires .NET 10 SDK. Current SDK: '$sdkVersion'."
}

foreach ($requiredFile in @($solution, $appProject, $testProject)) {
    if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) {
        throw "Required file not found: $requiredFile"
    }
}

function Assert-CiOutputPath {
    param([Parameter(Mandatory)][string]$Path)

    $fullPath = [IO.Path]::GetFullPath($Path)
    $artifactRoot = [IO.Path]::GetFullPath($artifacts)
    if (-not $fullPath.StartsWith($artifactRoot + [IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "CI output must be inside the artifacts directory: $fullPath"
    }

    # Never follow directory junctions or symbolic links outside the output area.
    $ancestor = $fullPath
    while ($ancestor.Length -ge $artifactRoot.Length) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "CI output must not traverse a reparse point: $ancestor"
            }
        }
        $ancestor = Split-Path -Parent $ancestor
    }
}

# Include empty directories. Never follow links or use paths supplied by a manifest.
function Get-CiTree([string]$Root) {
    foreach ($entry in Get-ChildItem -LiteralPath $Root -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Unexpected link in CI output: $($entry.FullName)"
        }
        $entry
        if ($entry.PSIsContainer) { Get-CiTree $entry.FullName }
    }
}

# A Windows PowerShell child can inherit a PowerShell 7 module path without Get-FileHash.
function Get-CiFileHash([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
        finally { $stream.Dispose() }
    }
    finally { $sha.Dispose() }
}

function Get-CiManifest([string]$Root, [array]$Entries) {
    [string[]]$lines = foreach ($entry in $Entries) {
        $name = $entry.FullName.Substring($Root.Length + 1)
        if ($name -ceq $manifestName) { continue }
        $hash = if ($entry.PSIsContainer) { "DIR" } else {
            Get-CiFileHash $entry.FullName
        }
        "$hash  $name"
    }
    [Array]::Sort($lines, [StringComparer]::Ordinal)
    return [string]::Join([Environment]::NewLine, $lines)
}

function Remove-VerifiedCiBackup([string]$Root) {
    Assert-CiOutputPath $Root
    $manifest = Join-Path $Root $manifestName
    Assert-CiOutputPath $manifest
    if (-not [IO.File]::Exists($manifest)) { return }
    $entries = @(Get-CiTree $Root)
    # Require all expected old deliverables, even if a manifest exists.
    foreach ($name in $RuntimeIdentifier, [IO.Path]::GetFileName($archivePath), [IO.Path]::GetFileName($hashPath)) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $name))) { return }
    }
    $current = Get-CiManifest $Root $entries
    if (-not [string]::Equals($current, [IO.File]::ReadAllText($manifest), [StringComparison]::Ordinal)) {
        return
    }

    # Delete only the enumerated entries. A late addition prevents removing its parent.
    [Array]::Reverse($entries)
    foreach ($entry in $entries) {
        Assert-CiOutputPath $entry.FullName
        if ($entry.PSIsContainer) { [IO.Directory]::Delete($entry.FullName, $false) }
        else { [IO.File]::Delete($entry.FullName) }
    }
    [IO.Directory]::Delete($Root, $false)
}

function Move-CiEntry([string]$From, [string]$To, [bool]$Directory) {
    Assert-CiOutputPath $From
    Assert-CiOutputPath $To
    if ($Directory) { [IO.Directory]::Move($From, $To) }
    else { [IO.File]::Move($From, $To) }
}

function Install-CiPackage {
    $lockPath = Join-Path $artifacts "ci-$RuntimeIdentifier.lock"
    Assert-CiOutputPath $lockPath
    $lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
    $undo = [Collections.Stack]::new()
    try {
        New-Item -ItemType Directory -Path $backup | Out-Null
        foreach ($target in $publishDirectory, $archivePath, $hashPath, $manifestPath) {
            $name = [IO.Path]::GetFileName($target)
            $directory = $target -eq $publishDirectory
            $source = Join-Path $staging $name
            if (Test-Path -LiteralPath $target) {
                if ((Get-Item -LiteralPath $target -Force).PSIsContainer -ne $directory) {
                    throw "Unexpected CI output type: $target"
                }
                $saved = Join-Path $backup $name
                Move-CiEntry $target $saved $directory
                $undo.Push(@($saved, $target, $directory))
            }
            Move-CiEntry $source $target $directory
            $undo.Push(@($target, $source, $directory))
        }
    }
    catch {
        $failure = $_
        $errors = while ($undo.Count) {
            $step = $undo.Pop()
            try { Move-CiEntry @step }
            catch { $_.Exception.Message }
        }
        if ($errors) { throw "CI activation failed: $failure. Recovery required in $backup and $staging. $errors" }
        throw "CI activation failed, previous outputs restored. Staging: $staging. $failure"
    }
    finally { $lock.Dispose() }
}

Set-Location -LiteralPath $repositoryRoot
Write-Host "Using .NET SDK $sdkVersion" -ForegroundColor Green
Invoke-DotNet -Arguments @(
    "restore", $solution,
    "--nologo"
)

Invoke-DotNet -Arguments @(
    "build", $solution,
    "--configuration", $Configuration,
    "--no-restore",
    "--nologo",
    "-warnaserror"
)

$testArguments = @(
    "test", $testProject,
    "--configuration", $Configuration,
    "--no-build",
    "--no-restore",
    "--nologo"
)
if ($LocalTests) {
    $testArguments += @("--logger", "console;verbosity=normal")
} else {
    # Only this invocation owns this new directory. Never clear earlier results.
    $testResults = Join-Path $artifacts "test-results\$ReportId"
    Assert-CiOutputPath $testResults
    New-Item -ItemType Directory -Path $testResults | Out-Null
    $testArguments += @(
        "--logger", "trx;LogFileName=DesktopOrganizer.Tests.trx",
        "--results-directory", $testResults,
        "--collect", "XPlat Code Coverage"
    )
}
Invoke-DotNet -Arguments $testArguments

if ($LocalTests -or $SkipPublish) {
    Write-Host "Build and tests completed. Publish was skipped." -ForegroundColor Green
    exit 0
}

Invoke-DotNet -Arguments @(
    "restore", $appProject,
    "--runtime", $RuntimeIdentifier,
    "-p:Configuration=$Configuration",
    "-p:SelfContained=true",
    "-p:PublishSingleFile=true",
    "-p:PublishReadyToRun=true",
    "-p:PublishTrimmed=false",
    "--nologo"
)

# Prepare all deliverables on the same volume, without touching the active package.
$manifestName = "DesktopOrganizer-$RuntimeIdentifier.ci-files"
$manifestPath = Join-Path $artifacts $manifestName
$id = [Guid]::NewGuid().ToString("N")
$staging = Join-Path $artifacts "ci-staging-$RuntimeIdentifier-$id"
$backup = Join-Path $artifacts "ci-previous-$RuntimeIdentifier-$id"
foreach ($path in $staging, $backup, $publishDirectory, $archivePath, $hashPath, $manifestPath) {
    Assert-CiOutputPath $path
}
$package = Join-Path $staging $RuntimeIdentifier
$zip = Join-Path $staging ([IO.Path]::GetFileName($archivePath))
$checksums = Join-Path $staging ([IO.Path]::GetFileName($hashPath))
New-Item -ItemType Directory -Path $staging | Out-Null
New-Item -ItemType Directory -Path $package | Out-Null
Write-Host "CI staging: $staging"
Invoke-DotNet -Arguments @(
    "publish", $appProject,
    "--configuration", $Configuration,
    "--framework", "net10.0-windows",
    "--runtime", $RuntimeIdentifier,
    "--self-contained", "true",
    "--no-restore",
    "--nologo",
    "-warnaserror",
    "-p:PublishSingleFile=true",
    "-p:PublishReadyToRun=true",
    "-p:PublishTrimmed=false",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "--output", $package
)

$executable = Join-Path $package "DesktopOrganizer.exe"
Assert-CiOutputPath $executable
if (-not (Test-Path -LiteralPath $executable -PathType Leaf) -or (Get-Item -LiteralPath $executable -Force).Length -eq 0) {
    throw "Publish completed without producing DesktopOrganizer.exe."
}

# Check descendants before the archiver reads them.
$null = Get-CiTree $package
foreach ($path in $checksums, (Join-Path $staging $manifestName)) {
    Assert-CiOutputPath $path
    if (Test-Path -LiteralPath $path) { throw "Unexpected staging file: $path" }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($package, $zip)
$exeHash = Get-CiFileHash $executable
$zipHash = Get-CiFileHash $zip
$hashLines = @(
    "$exeHash  artifacts/publish/$RuntimeIdentifier/DesktopOrganizer.exe",
    "$zipHash  artifacts/DesktopOrganizer-$RuntimeIdentifier.zip"
)
[IO.File]::WriteAllLines($checksums, $hashLines, [Text.UTF8Encoding]::new($false))
$inventory = Get-CiManifest $staging @(Get-CiTree $staging)
[IO.File]::WriteAllText((Join-Path $staging $manifestName), $inventory)

Assert-CiOutputPath $publishDirectory
[IO.Directory]::CreateDirectory((Split-Path -Parent $publishDirectory)) | Out-Null
Install-CiPackage
# Cleanup failure must never roll back a successful activation.
try {
    [IO.Directory]::Delete($staging, $false)
    if ([IO.Directory]::GetFileSystemEntries($backup).Length) { Remove-VerifiedCiBackup $backup }
    else { [IO.Directory]::Delete($backup, $false) }
    if (Test-Path -LiteralPath $backup) { Write-Warning "Previous CI output retained: $backup" }
}
catch { Write-Warning "CI cleanup skipped in $backup or $staging. $_" }

Write-Host "Build, tests and publish completed successfully." -ForegroundColor Green
Write-Host "Executable: $(Join-Path $publishDirectory 'DesktopOrganizer.exe')"
Write-Host "Archive:    $archivePath"
Write-Host "Checksums:  $hashPath"
