[CmdletBinding()]
param([switch]$Check)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'

# Only explicit levels are visited. Never descend into userdata or follow links.
function Get-PlainEntries([string]$Directory) {
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { return }
    if ((Get-Item -LiteralPath $Directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing to traverse a link: $Directory"
    }
    Get-ChildItem -LiteralPath $Directory -Force | Where-Object {
        -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    }
}

function New-IndexEntry($category, $folder, $file, $version, $revision, $hasUserData) {
    $relativePath = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
    [pscustomobject]@{
        Kind = $category
        FolderCreatedUtc = $folder.CreationTimeUtc.ToString('o')
        FileModifiedUtc = $file.LastWriteTimeUtc.ToString('o')
        Label = $folder.Name
        ProductVersion = $version
        ArchiveRevisionHint = $revision
        HasUserData = $hasUserData
        HashFile = $relativePath
        Bytes = $file.Length
        SHA256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
}

if ($Check) {
    $index = Join-Path $artifacts 'backup-index.csv'
    foreach ($path in $root, $artifacts, $index) {
        if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing to traverse a link: $path"
        }
    }
    $rows = @(Import-Csv -LiteralPath $index -Encoding UTF8)
    if (-not $rows.Count) { throw 'Backup index is empty.' }
    $fields = 'Kind', 'FolderCreatedUtc', 'FileModifiedUtc', 'Label', 'ProductVersion',
              'ArchiveRevisionHint', 'HasUserData', 'HashFile', 'Bytes', 'SHA256'
    foreach ($field in $fields) {
        if ($rows[0].PSObject.Properties.Name -notcontains $field) { throw "Missing index column: $field" }
    }
    # CSV paths are untrusted lookup keys. Never open them or resolve them on disk.
    $indexed = @{}
    $duplicates = @{}
    foreach ($row in $rows) {
        if ([string]::IsNullOrWhiteSpace($row.HashFile)) { throw 'Empty HashFile in backup index.' }
        if ($indexed.ContainsKey($row.HashFile)) { $duplicates[$row.HashFile] = $true }
        else { $indexed[$row.HashFile] = $row }
    }
}

$current = @(foreach ($area in Get-PlainEntries $artifacts) {
    if (-not $area.PSIsContainer -or $area.Name -notin 'backups', 'handoff', 'verification') { continue }
    foreach ($folder in Get-PlainEntries $area.FullName) {
        if (-not $folder.PSIsContainer -or $folder.Name -eq 'userdata') { continue }
        $entries = @(Get-PlainEntries $folder.FullName)
        if ($area.Name -eq 'backups') {
            $program = $entries | Where-Object { $_.PSIsContainer -and $_.Name -eq 'program' }
            if (-not $program) { continue }
            $files = @(Get-PlainEntries $program.FullName | Where-Object { -not $_.PSIsContainer })
            $binary = $files | Where-Object Name -eq 'DesktopOrganizer.dll'
            if (-not $binary) { $binary = $files | Where-Object Name -eq 'DesktopOrganizer.exe' }
            if (-not $binary) { continue }
            $data = $entries | Where-Object { $_.PSIsContainer -and $_.Name -eq 'userdata' }
            $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($binary.FullName).ProductVersion
            New-IndexEntry 'backups' $folder $binary $version $null ([bool]$data)
            continue
        }

        $files = @($entries | Where-Object { -not $_.PSIsContainer })
        $version = $null
        if ($area.Name -eq 'verification') {
            if ($files.Name -notcontains 'package-manifest.json') { continue }
            $meta = $files | Where-Object Name -eq 'version.json'
            if ($meta) {
                $version = (Get-Content -LiteralPath $meta.FullName -Raw -Encoding UTF8 | ConvertFrom-Json).productVersion
            }
        }
        foreach ($zip in $files) {
            if ($zip.Name -match '^DesktopOrganizer-(?:local-)?([0-9a-f]{7,40})-win-x64\.zip$') {
                New-IndexEntry $area.Name $folder $zip $version $Matches[1] $null
            }
        }
    }
})

if (-not $Check) { $current; return }

$added = [Collections.Generic.List[string]]::new()
$changed = foreach ($entry in $current) {
    $previous = $indexed[$entry.HashFile]
    if (-not $previous) { $added.Add($entry.HashFile); continue }
    $indexed.Remove($entry.HashFile)
    $differences = @(foreach ($field in $fields) {
        if ([string]$previous.$field -cne [string]$entry.$field) { $field }
    })
    if ($differences.Count) {
        [pscustomobject]@{ HashFile = $entry.HashFile; Fields = $differences }
    }
}
$missing = @($indexed.psbase.Keys | Sort-Object)
$repeated = @($duplicates.psbase.Keys | Sort-Object)
[pscustomobject]@{
    Matches = -not ($added.Count -or $missing.Count -or $changed -or $repeated.Count)
    IndexedCount = $rows.Count
    CurrentCount = $current.Count
    Added = @($added | Sort-Object)
    Missing = $missing
    Changed = @($changed | Sort-Object HashFile)
    Duplicates = $repeated
}
