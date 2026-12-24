[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [switch]$Apply,
    [switch]$PermanentlyDelete,
    [ValidateNotNullOrEmpty()][string[]]$BuildTask
)

$ErrorActionPreference = "Stop"
$repositoryRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))

if (-not (Test-Path -LiteralPath (Join-Path $repositoryRoot ".git") -PathType Container)) {
    throw "Run this script from the existing DesktopOrganizer main checkout."
}
$gitRoot = & git -C $repositoryRoot rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath($gitRoot) -ne $repositoryRoot) {
    throw "The script directory does not belong to the repository root."
}
$branch = & git -C $repositoryRoot branch --show-current
if ($LASTEXITCODE -ne 0 -or $branch -ne "main") {
    throw "Workspace cleanup is only supported on main."
}

# Explicit build locations only. Never scan artifacts or release for cleanup.
$relativePaths = @(
    "bin", "obj",
    "tests/DesktopOrganizer.Tests/bin", "tests/DesktopOrganizer.Tests/obj",
    "artifacts/build/bin", "artifacts/build/obj"
)
if ($PSBoundParameters.ContainsKey('BuildTask')) {
    if ($PermanentlyDelete) { throw "Named builds are recycle only." }
    $relativePaths = @(foreach ($name in ($BuildTask | Sort-Object -Unique)) {
        if ($name -notmatch '\A[a-z0-9][a-z0-9_-]{0,99}\z' -or $name -in 'bin', 'obj') {
            throw "Invalid build task: $name"
        }
        "artifacts/build/$name"
    })
}

function Assert-TaskBuildOutput([string]$Path) {
    # Check only explicitly selected --artifacts-path outputs, after the link check.
    $entries = @(Get-ChildItem -LiteralPath $Path -Force)
    if ($entries.Count -ne 2 -or $entries.Name -notcontains 'bin' -or $entries.Name -notcontains 'obj' -or
        ($entries | Where-Object { -not $_.PSIsContainer })) {
        throw "Unexpected task contents: $Path"
    }
    foreach ($entry in $entries) {
        foreach ($project in Get-ChildItem -LiteralPath $entry.FullName -Force) {
            if (-not $project.PSIsContainer -or
                $project.Name -notmatch '^DesktopOrganizer(\.Tests|_[a-z0-9]+_wpftmp)?$') {
                throw "Unexpected project output: $($project.FullName)"
            }
        }
    }
    $output = Join-Path $Path 'obj/DesktopOrganizer'
    $assets = Join-Path $output 'project.assets.json'
    if (-not (Test-Path -LiteralPath $assets -PathType Leaf)) { throw "Project restore record missing: $assets" }
    $restore = (Get-Content -LiteralPath $assets -Encoding UTF8 -Raw | ConvertFrom-Json).project.restore
    if ($restore.projectPath -ne (Join-Path $repositoryRoot 'DesktopOrganizer.csproj') -or
        ([string]$restore.outputPath).TrimEnd('\') -ne $output) {
        throw "Project restore record does not match this checkout and task: $assets"
    }
}

function Get-CheckedBuildDirectory {
    param([string]$RelativePath)

    $fullPath = [IO.Path]::GetFullPath((Join-Path $repositoryRoot $RelativePath))
    if (-not $fullPath.StartsWith($repositoryRoot + [IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "Build output must be inside the repository: $fullPath"
    }

    # Check ancestors before enumeration so junctions cannot redirect cleanup.
    $ancestor = $fullPath
    while ($ancestor.Length -ge $repositoryRoot.Length) {
        $item = Get-Item -LiteralPath $ancestor -Force -ErrorAction SilentlyContinue
        if ($null -ne $item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Cleanup must not traverse a link or junction: $ancestor"
        }
        $ancestor = Split-Path -Parent $ancestor
    }
    if (-not (Test-Path -LiteralPath $fullPath)) {
        if ($BuildTask) { throw "Build task does not exist: $RelativePath" }
        return
    }
    if (-not (Test-Path -LiteralPath $fullPath -PathType Container)) {
        throw "Expected a build directory: $fullPath"
    }

    $trackedFiles = @(& git -C $repositoryRoot ls-files -- $RelativePath)
    if ($LASTEXITCODE -ne 0 -or $trackedFiles.Count -gt 0) {
        throw "Cannot clean a directory containing tracked files: $RelativePath"
    }
    & git -C $repositoryRoot check-ignore -q -- ($RelativePath + "/")
    if ($LASTEXITCODE -ne 0) { throw "Build directory is not ignored: $RelativePath" }

    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    $pending.Push($fullPath)
    [long]$bytes = 0
    [long]$files = 0
    while ($pending.Count -gt 0) {
        foreach ($entry in Get-ChildItem -LiteralPath $pending.Pop() -Force) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Build directory contains a link or junction: $($entry.FullName)"
            }
            if ($entry.PSIsContainer) { $pending.Push($entry.FullName) }
            else { $bytes += $entry.Length; $files++ }
        }
    }
    if ($BuildTask) { Assert-TaskBuildOutput $fullPath }
    [pscustomobject]@{ Path = $RelativePath; FullPath = $fullPath; Files = $files; Bytes = $bytes }
}

# Validate every target before removing any target.
$targets = @($relativePaths | ForEach-Object { Get-CheckedBuildDirectory $_ })
if ($targets.Count -eq 0) {
    Write-Host "No build caches to clean."
    return
}
$targets | Select-Object Path, Files, @{Name = "MiB"; Expression = { [math]::Round($_.Bytes / 1MB, 2) }} |
    Format-Table -AutoSize -Wrap | Out-Host
Write-Host ("Total: {0} directories, {1} files, {2:N2} MiB." -f $targets.Count,
    ($targets | Measure-Object Files -Sum).Sum, (($targets | Measure-Object Bytes -Sum).Sum / 1MB))

if (-not $Apply) {
    Write-Host "Preview only. Use -Apply to recycle the listed directories."
    return
}

# Refuse to delete the output directory of a running application or test host.
$processes = @(Get-CimInstance Win32_Process)
foreach ($target in $targets) {
    foreach ($process in $processes) {
        if ($process.ExecutablePath -and $process.ExecutablePath.StartsWith(
                $target.FullPath + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw "A process is running from $($target.Path). Close it before cleanup."
        }
        if ($process.Name -in @("dotnet.exe", "MSBuild.exe", "testhost.exe") -and
            $process.CommandLine -and ($process.CommandLine.IndexOf(
                $repositoryRoot, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                $process.CommandLine -match 'DesktopOrganizer(?:\.Tests)?\.(?:slnx|csproj)')) {
            throw "A project build or test process is still running. Wait for it before cleanup."
        }
    }
}

if (-not $PermanentlyDelete) { Add-Type -AssemblyName Microsoft.VisualBasic }
$action = if ($PermanentlyDelete) {
    "Permanently delete rebuildable build cache"
} else {
    "Move rebuildable build cache to Recycle Bin"
}
[long]$removedBytes = 0
foreach ($target in $targets) {
    if ($PSCmdlet.ShouldProcess($target.FullPath, $action)) {
        # Recheck after preview/process inspection, immediately before removal.
        $checked = Get-CheckedBuildDirectory $target.Path
        if ($null -ne $checked) {
            if ($PermanentlyDelete) {
                Remove-Item -LiteralPath $checked.FullPath -Recurse -Force
            } else {
                [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory(
                    $checked.FullPath,
                    [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
                    [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin,
                    [Microsoft.VisualBasic.FileIO.UICancelOption]::ThrowException)
            }
            $removedBytes += $checked.Bytes
        }
    }
}
if ($PermanentlyDelete) {
    Write-Host ("Permanently deleted {0:N2} MiB of build cache files (logical size)." -f ($removedBytes / 1MB))
} else {
    Write-Host ("Moved {0:N2} MiB of build caches to Recycle Bin; disk space is not released." -f ($removedBytes / 1MB))
}
