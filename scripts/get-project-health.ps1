# Read-only inventory. Byte counts are logical lengths, not reclaimable disk space.
[CmdletBinding()]
param(
    [ValidateRange(1, 1000000)][int]$MinimumLines = 800,
    [ValidateRange(1, 2147483647)][long]$MinimumDuplicateBytes = 1MB,
    [ValidateRange(0, 2147483647)][long]$MaxHashBytes = 512MB,
    [switch]$Json
)

$ErrorActionPreference = 'Stop'
$root = [IO.DirectoryInfo]::new($PSScriptRoot).Parent
if ($root.Attributes -band [IO.FileAttributes]::ReparsePoint -or
    ([IO.DirectoryInfo]::new($PSScriptRoot).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    -not [IO.File]::Exists((Join-Path $root.FullName 'DesktopOrganizer.slnx'))) {
    throw 'Run this script from the scripts folder of a regular DesktopOrganizer checkout.'
}

$prefix = $root.FullName + '\'
$pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
$pending.Push($root)
$known = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$areas = @{}
$artifactAreas = @{}
$verificationFiles = @{}
$large = [Collections.Generic.List[object]]::new()
$candidates = [Collections.Generic.List[object]]::new()
$docs = [Collections.Generic.List[object]]::new()
$skipped = [Collections.Generic.List[object]]::new()
$broken = [Collections.Generic.List[object]]::new()
$duplicates = [Collections.Generic.List[object]]::new()
$guideIssues = [Collections.Generic.List[object]]::new()

function Add-SkippedPath([string]$Path, [string]$Reason) {
    $skipped.Add([pscustomobject]@{ Path = $Path; Reason = $Reason })
}

# Visit one level at a time. Do not follow file symlinks or directory junctions.
while ($pending.Count) {
    $directory = $pending.Pop()
    try {
        $directory.Refresh()
        if ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Changed directory' }
        $children = $directory.GetFileSystemInfos()
    }
    catch {
        if ($directory -eq $root) { throw }
        Add-SkippedPath $directory.FullName.Substring($prefix.Length).Replace('\', '/') 'Cannot enumerate'
        continue
    }
    foreach ($item in $children) {
        $path = $item.FullName.Substring($prefix.Length).Replace('\', '/')
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            Add-SkippedPath $path 'Link'
            continue
        }
        if ($item.Name -eq 'userdata') {
            Add-SkippedPath $path 'User data'
            continue
        }
        [void]$known.Add($path)
        $area = $path.Split('/')[0]
        if ($item -is [IO.DirectoryInfo]) {
            $pending.Push($item)
        } elseif ($path -notmatch '/') { $area = '.' }
        if (-not $areas.ContainsKey($area)) {
            $areas[$area] = [pscustomobject]@{ Path = $area; Files = 0; Bytes = 0L }
        }
        if ($item -is [IO.DirectoryInfo]) { continue }
        try {
            $bytes = $item.Length
            $areas[$area].Files++
            $areas[$area].Bytes += $bytes
            if ($area -eq 'artifacts') {
                $bucket = if ($path -match '^(artifacts/[^/]+)/') { $Matches[1] } else { 'artifacts/.' }
                if (-not $artifactAreas.ContainsKey($bucket)) {
                    $artifactAreas[$bucket] = [pscustomobject]@{ Path = $bucket; Files = 0; Bytes = 0L }
                }
                $artifactAreas[$bucket].Files++
                $artifactAreas[$bucket].Bytes += $bytes
                if ($bucket -eq 'artifacts/verification') { $verificationFiles[$path] = $bytes }
            }
            if ($path -match '^(src/.+\.(cs|xaml)|App\.xaml(\.cs)?)$') {
                $lines = [IO.File]::ReadAllLines($item.FullName).Length
                if ($lines -ge $MinimumLines) { $large.Add([pscustomobject]@{ Path = $path; Lines = $lines }) }
            } elseif ($path -match '^(README\.md|docs/[^/]+\.md)$') {
                $docs.Add($item)
            } elseif ($bytes -ge $MinimumDuplicateBytes -and
                $path -match '^artifacts/((build|publish|verification|handoff)/|[^/]+\.zip$)') {
                $candidates.Add([pscustomobject]@{ Path = $path; Bytes = $bytes })
            }
        } catch { Add-SkippedPath $path 'Cannot read' }
    }
}

# Classify only conventional .NET outputs with matching project, restore and build markers.
# Never read historical file lists or follow the absolute paths recorded inside them.
$buildFolders = @{}
$pairedOutputs = @{}
$configPattern = '((?:Debug|Release)/net\d+\.\d+[\w.-]*(?:/win-[\w-]+)?)'
foreach ($path in $verificationFiles.Keys) {
    if (-not $verificationFiles[$path]) { continue }
    if ($path -match ('^(artifacts/verification/[^/]+(?:/.*)?)/obj/' + $configPattern + '/([^/]+\.csproj)\.FileListAbsolute\.txt$')) {
        $project, $config, $name = $Matches[1], $Matches[2], $Matches[3]
        if ($verificationFiles["$project/$name"] -and $verificationFiles["$project/obj/project.assets.json"] -and
            $verificationFiles["$project/obj/$name.nuget.dgspec.json"]) {
            $buildFolders["$project/obj/$config"] = $true
        }
    } elseif ($path -match ('^(artifacts/verification/[^/]+(?:/.*)?)/bin/' + $configPattern + '/([^/]+)\.deps\.json$')) {
        $project, $config, $assembly = $Matches[1], $Matches[2], $Matches[3]
        if ($verificationFiles["$project/bin/$config/$assembly.dll"] -and
            $verificationFiles["$project/obj/$config/$assembly.dll"]) {
            $pairedOutputs["$project/bin/$config"] = "$project/obj/$config"
        }
    }
}
foreach ($bin in $pairedOutputs.Keys) {
    if ($buildFolders[$pairedOutputs[$bin]]) { $buildFolders[$bin] = $true }
}

$verification = @{}
foreach ($path in $verificationFiles.Keys) {
    $task = if ($path -match '^(artifacts/verification/[^/]+)/') { $Matches[1] } else { 'artifacts/verification/.' }
    if (-not $verification.ContainsKey($task)) {
        $verification[$task] = [pscustomobject]@{
            Path = $task; Files = 0; Bytes = 0L; BuildBytes = 0L; OtherBytes = 0L; BuildFolders = @()
        }
    }
    $row = $verification[$task]
    $row.Files++
    $row.Bytes += $verificationFiles[$path]
    if ($path -match '^(.+?)(?:/(?:R2R|refint|ref))?/[^/]+\.(?:dll|exe|pdb|resources)$' -and
        $buildFolders[$Matches[1]]) {
        $row.BuildBytes += $verificationFiles[$path]
        $folder = $Matches[1]
        if ($row.BuildFolders -notcontains $folder) { $row.BuildFolders += $folder }
    } else {
        $row.OtherBytes += $verificationFiles[$path]
    }
}
foreach ($row in $verification.Values) { $row.BuildFolders = @($row.BuildFolders | Sort-Object) }

# Resolve ordinary inline Markdown links against the inventory only. Never probe external paths.
$checked = 0
foreach ($doc in $docs) {
    $source = $doc.FullName.Substring($prefix.Length).Replace('\', '/')
    try { $markdown = [IO.File]::ReadAllText($doc.FullName) }
    catch { Add-SkippedPath $source 'Cannot read'; continue }
    # The three maintenance guides use simple pipe tables and literal project paths.
    # Ignore fenced examples, which may intentionally refer to old or fictional locations.
    $markdown = $markdown -replace '(?ms)^\s*(~~~|```).*?^\s*\1[ \t]*\r?$', ''
    if ($source -in 'README.md', 'docs/SOURCE_LAYOUT.md', 'docs/MAINTENANCE.md') {
        $width = 0
        foreach ($line in ($markdown -split '\r?\n')) {
            if ($line.StartsWith('|') -and $line.EndsWith('|')) {
                $cells = $line.Split('|').Length - 2
                if (-not $width) { $width = $cells }
                if ($cells -ne $width) {
                    $guideIssues.Add([pscustomobject]@{ Source = $source; Problem = 'Table width'; Reference = $line.Split('|')[1].Trim() })
                }
            } else { $width = 0 }
            foreach ($match in [regex]::Matches($line, '`((?:src|scripts|tests)/[\w./-]+\.(?:cs|xaml|ps1))`')) {
                $ref = $match.Groups[1].Value
                if (-not $known.Contains($ref)) {
                    $guideIssues.Add([pscustomobject]@{ Source = $source; Problem = 'Missing file'; Reference = $ref })
                }
            }
        }
    }
    $markdown = $markdown -replace '`[^`\r\n]*`', ''
    foreach ($link in [regex]::Matches($markdown, '\]\(\s*(?:<([^>]+)>|([^\s)]+))')) {
        $url = ($link.Groups[1].Value + $link.Groups[2].Value).Split([char[]]'#?')[0]
        if (-not $url -or $url -match '^([a-z][a-z0-9+.-]*:|[\\/])') { continue }
        try {
            $target = [Uri]::UnescapeDataString($url)
            if ([IO.Path]::IsPathRooted($target)) { continue }
            $full = [IO.Path]::GetFullPath([IO.Path]::Combine($doc.DirectoryName, $target)).TrimEnd('\')
            if ($full -eq $root.FullName) { continue }
            if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
                Add-SkippedPath "$source -> $url" 'Outside project'
                continue
            }
            $relative = $full.Substring($prefix.Length).Replace('\', '/')
        } catch { Add-SkippedPath "$source -> $url" 'Invalid link'; continue }
        if (-not $known.Contains($relative)) {
            if ($skipped.Where({ $relative -eq $_.Path -or $relative.StartsWith($_.Path + '/', [StringComparison]::OrdinalIgnoreCase) }, 'First').Count) { continue }
            $broken.Add([pscustomobject]@{ Source = $source; Target = $url })
        }
        $checked++
    }
}

# Hash only whole same-size groups, largest first, within the requested I/O budget.
$budget = $MaxHashBytes
$deferred = 0
$sizes = $candidates | Group-Object Bytes | Where-Object Count -gt 1 | Sort-Object { [long]$_.Name } -Descending
foreach ($size in $sizes) {
    $cost = [long]$size.Name * $size.Count
    if ($cost -gt $budget) { $deferred += $size.Count; continue }
    $budget -= $cost
    $hashes = foreach ($file in $size.Group) {
        $stream = $null
        try {
            # Recheck the path before opening. A build may have replaced a candidate since enumeration.
            $item = [IO.FileInfo]::new(($prefix + $file.Path))
            $parent = $item.Directory
            while ($parent -and $parent.FullName -ne $root.FullName) {
                if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Changed directory' }
                $parent = $parent.Parent
            }
            if (-not $parent -or $item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Changed file' }
            $stream = [IO.File]::Open($item.FullName, 'Open', 'Read', 'Read')
            if ($stream.Length -ne $file.Bytes) {
                Add-SkippedPath $file.Path 'Size changed'
                continue
            }
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $digest = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
            finally { $sha.Dispose() }
            [pscustomobject]@{ Path = $file.Path; SHA256 = $digest }
        } catch { Add-SkippedPath $file.Path ("Cannot hash: " + $_.Exception.GetBaseException().GetType().Name) }
        finally { if ($null -ne $stream) { $stream.Dispose() } }
    }
    foreach ($group in ($hashes | Group-Object SHA256 | Where-Object Count -gt 1)) {
        $duplicates.Add([pscustomobject]@{
            BytesEach = [long]$size.Name
            SHA256 = $group.Name
            Paths = @($group.Group.Path | Sort-Object)
        })
    }
}

$report = [pscustomobject]@{
    Areas = @($areas.Values | Sort-Object -Property @{Expression='Bytes'; Descending=$true}, Path)
    ArtifactAreas = @($artifactAreas.Values | Sort-Object -Property @{Expression='Bytes'; Descending=$true}, Path)
    VerificationTasks = @($verification.Values | Sort-Object -Property @{Expression='Bytes'; Descending=$true}, Path)
    LargeSources = @($large | Sort-Object -Property @{Expression='Lines'; Descending=$true}, Path)
    GuideIssues = @($guideIssues | Sort-Object Source, Reference)
    LinksChecked = $checked
    BrokenLinks = @($broken | Sort-Object Source, Target)
    DuplicateArtifacts = $duplicates.ToArray()
    DeferredHashFiles = $deferred
    Skipped = @($skipped | Sort-Object Path)
}
if ($Json) { $report | ConvertTo-Json -Depth 5; return }

'Project folders (logical bytes, excluding skipped paths)'
$report.Areas | Format-Table -AutoSize
'Breakdown of artifacts (already included above)'
$report.ArtifactAreas | Format-Table -AutoSize
'Largest verification tasks (top 10 by size, BuildBytes is an estimate)'
$report.VerificationTasks | Select-Object -First 10 | Format-Table Path, Files, Bytes, BuildBytes, OtherBytes -AutoSize -Wrap
"Source files with at least $MinimumLines lines"
$report.LargeSources | Format-Table -AutoSize
"Relative links checked: $checked. Missing: $($broken.Count)"
$report.BrokenLinks | Format-Table -AutoSize -Wrap
"Guide issues: $($guideIssues.Count)"
$report.GuideIssues | Format-Table -AutoSize -Wrap
"Same-content artifact groups: $($duplicates.Count). Files deferred by hash budget: $deferred"
foreach ($duplicate in $duplicates) { "$($duplicate.BytesEach) bytes each: $($duplicate.Paths -join ' | ')" }
"Skipped paths: $($skipped.Count)"
$report.Skipped | Format-Table -AutoSize -Wrap
