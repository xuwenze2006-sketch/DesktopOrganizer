[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$project = Join-Path $repositoryRoot 'DesktopOrganizer.csproj'
$releaseRoot = Join-Path $repositoryRoot 'release'
$output = Join-Path $releaseRoot 'win-x64'
$publishId = [Guid]::NewGuid().ToString('N')
$staging = Join-Path $releaseRoot "win-x64.staging-$publishId"
$backup = Join-Path $releaseRoot "win-x64.backup-$publishId"

function Assert-PublishPath {
    param([Parameter(Mandatory)][string]$Path)

    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath -ne $releaseRoot -and
        -not $fullPath.StartsWith($releaseRoot + [IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "Publish output must be inside $releaseRoot"
    }

    $ancestor = $fullPath
    while ($ancestor.Length -ge $repositoryRoot.Length) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Publish output must not traverse a reparse point: $ancestor"
            }
        }
        $ancestor = Split-Path -Parent $ancestor
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK was not found. Install .NET 10 SDK and retry.'
}
if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
    throw "Project not found: $project"
}
Assert-PublishPath $output
Assert-PublishPath $staging
Assert-PublishPath $backup
New-Item -ItemType Directory -Path $staging | Out-Null

# Keep SDK discovery anchored to this checkout's global.json.
Set-Location -LiteralPath $repositoryRoot
Write-Host 'Building DesktopOrganizer for Windows x64...'
Write-Host "Staging output: $staging"
# Keep audit-data failures visible without blocking local packaging. Both the
# MSBuild switch and NuGet property are needed when CI enables TreatWarningsAsErrors.
# Known vulnerabilities (NU1901-NU1904) and all other warnings remain errors.
& dotnet publish $project `
    -c Release `
    -f net10.0-windows `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true `
    -p:PublishTrimmed=false `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -warnaserror `
    -warnNotAsError:NU1900 `
    -p:WarningsNotAsErrors=NU1900 `
    -o $staging
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit $LASTEXITCODE). Previous output is unchanged. Staging: $staging"
}
if (-not (Test-Path -LiteralPath (Join-Path $staging 'DesktopOrganizer.exe') -PathType Leaf)) {
    throw "Publish produced no DesktopOrganizer.exe. Previous output is unchanged. Staging: $staging"
}

Assert-PublishPath $output
Assert-PublishPath $staging
Assert-PublishPath $backup
$hadPreviousOutput = Test-Path -LiteralPath $output
if ($hadPreviousOutput) {
    # Rename the complete old package; never delete it or merge packages.
    [IO.Directory]::Move($output, $backup)
}
try {
    [IO.Directory]::Move($staging, $output)
}
catch {
    $activationError = $_
    if ($hadPreviousOutput) {
        try {
            [IO.Directory]::Move($backup, $output)
        }
        catch {
            throw "Activation and rollback failed. Previous package: $backup; new package: $staging. Activation: $activationError Rollback: $_"
        }
    }
    throw "Activation failed; previous output restored if present. New package: $staging. $activationError"
}

Write-Host "Published executable: $(Join-Path $output 'DesktopOrganizer.exe')"
if ($hadPreviousOutput) {
    Write-Host "Previous package retained: $backup"
}
