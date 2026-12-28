Set-StrictMode -Version Latest

function Resolve-LhmFullPath {
    param([Parameter(Mandatory)][string]$Path)

    return [System.IO.Path]::GetFullPath($Path)
}

function Resolve-LhmSettingPath {
    # A configured path may name environment variables. It is stored as written
    # and expanded on every run, so it survives a change of drive.
    param([Parameter(Mandatory)][string]$Path)

    $expanded = [System.Environment]::ExpandEnvironmentVariables($Path)
    if ($expanded -match '%[^%\\/]+%') {
        throw "Path names an environment variable that is not set: $Path"
    }

    return Resolve-LhmFullPath -Path $expanded
}

function Get-LhmStoredPath {
    # The text to store: a path with variables as written, any other as a full path.
    param([Parameter(Mandatory)][string]$Path)

    $resolved = Resolve-LhmSettingPath -Path $Path
    if ($Path -notmatch '%[^%\\/]+%') {
        return $resolved
    }

    # The task runs as SYSTEM, which has no user-level variables.
    foreach ($match in [regex]::Matches($Path, '%([^%\\/]+)%')) {
        $name = $match.Groups[1].Value
        $machineValue = [System.Environment]::GetEnvironmentVariable($name, 'Machine')
        if ([string]::IsNullOrWhiteSpace($machineValue) -and $name -notin @('SystemRoot', 'SystemDrive', 'ProgramData', 'ProgramFiles')) {
            throw "Path names '$name', which is not a machine-level variable; the task runs as SYSTEM: $Path"
        }
        if (-not [string]::IsNullOrWhiteSpace($machineValue) -and
            [System.Environment]::ExpandEnvironmentVariables($machineValue).TrimEnd('\') -ine [string][System.Environment]::GetEnvironmentVariable($name).TrimEnd('\')) {
            throw "Variable '$name' differs between this session and the machine; the task runs as SYSTEM: $Path"
        }
    }

    return $Path.TrimEnd('\')
}

function Get-LhmLogTaskAction {
    param(
        [Parameter(Mandatory)][string]$StoredRuntimeDirectory,
        [Parameter(Mandatory)][string]$StoredPowerShellExecutable
    )

    $runtime = $StoredRuntimeDirectory.TrimEnd('\')
    return [pscustomobject]@{
        Execute = $StoredPowerShellExecutable
        Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$runtime\Invoke-LhmLogManagement.ps1`" -ConfigPath `"$runtime\log-management.json`""
        WorkingDirectory = $runtime
    }
}

function Get-LhmSafeMachineName {
    param([Parameter(Mandatory)][string]$MachineName)

    $safe = $MachineName.Trim()
    foreach ($character in [System.IO.Path]::GetInvalidFileNameChars()) {
        $safe = $safe.Replace([string]$character, '_')
    }

    $safe = $safe.Replace('/', '_').Replace('\', '_')
    $safe = $safe -replace '^[. ]+|[. ]+$', ''
    if ([string]::IsNullOrWhiteSpace($safe)) {
        throw 'MachineName must contain at least one filesystem-safe character.'
    }

    return $safe
}

function Resolve-LhmChildPath {
    param(
        [Parameter(Mandatory)][string]$Parent,
        [Parameter(Mandatory)][string]$Child
    )

    $parentPath = Resolve-LhmFullPath -Path $Parent
    $candidate = Resolve-LhmFullPath -Path (Join-Path $parentPath $Child)
    $prefix = $parentPath
    if (-not $prefix.EndsWith([string][System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::Ordinal)) {
        $prefix += [System.IO.Path]::DirectorySeparatorChar
    }

    if (-not $candidate.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Resolved child path escapes its parent: $candidate"
    }

    return $candidate
}

function Get-LhmStreamSha256 {
    param([Parameter(Mandatory)][System.IO.Stream]$Stream)

    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha256.ComputeHash($Stream)
        return ([System.BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Get-LhmFileSha256 {
    param([Parameter(Mandatory)][string]$Path)

    $stream = [System.IO.File]::Open($Path,
                                    [System.IO.FileMode]::Open,
                                    [System.IO.FileAccess]::Read,
                                    [System.IO.FileShare]::Read)
    try {
        return Get-LhmStreamSha256 -Stream $stream
    }
    finally {
        $stream.Dispose()
    }
}

function Test-LhmFileReady {
    param([Parameter(Mandatory)][string]$Path)

    try {
        $stream = [System.IO.File]::Open($Path,
                                        [System.IO.FileMode]::Open,
                                        [System.IO.FileAccess]::Read,
                                        [System.IO.FileShare]::None)
        $stream.Dispose()
        return $true
    }
    catch [System.IO.IOException] {
        return $false
    }
    catch [System.UnauthorizedAccessException] {
        return $false
    }
}

function Test-LhmZipArchive {
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$ExpectedEntryName,
        [Nullable[long]]$ExpectedLength,
        [string]$ExpectedHash
    )

    try {
        Add-Type -AssemblyName System.IO.Compression -ErrorAction SilentlyContinue
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
        $archive = [System.IO.Compression.ZipFile]::OpenRead($Path)
        try {
            if ($archive.Entries.Count -ne 1) {
                return [pscustomobject]@{ Valid = $false; Reason = 'entry-count'; EntryName = $null; Length = $null; Hash = $null }
            }

            $entry = $archive.Entries[0]
            if ($ExpectedEntryName -and $entry.FullName -cne $ExpectedEntryName) {
                return [pscustomobject]@{ Valid = $false; Reason = 'entry-name'; EntryName = $entry.FullName; Length = $entry.Length; Hash = $null }
            }

            if ($null -ne $ExpectedLength -and $entry.Length -ne [long]$ExpectedLength) {
                return [pscustomobject]@{ Valid = $false; Reason = 'entry-length'; EntryName = $entry.FullName; Length = $entry.Length; Hash = $null }
            }

            $entryStream = $entry.Open()
            try {
                $hash = Get-LhmStreamSha256 -Stream $entryStream
            }
            finally {
                $entryStream.Dispose()
            }

            if ($ExpectedHash -and $hash -cne $ExpectedHash.ToLowerInvariant()) {
                return [pscustomobject]@{ Valid = $false; Reason = 'entry-hash'; EntryName = $entry.FullName; Length = $entry.Length; Hash = $hash }
            }

            return [pscustomobject]@{ Valid = $true; Reason = 'verified'; EntryName = $entry.FullName; Length = $entry.Length; Hash = $hash }
        }
        finally {
            $archive.Dispose()
        }
    }
    catch {
        return [pscustomobject]@{ Valid = $false; Reason = ('unreadable: ' + $_.Exception.Message); EntryName = $null; Length = $null; Hash = $null }
    }
}

function New-LhmLogResult {
    param(
        [Parameter(Mandatory)][string]$Action,
        [Parameter(Mandatory)][string]$Status,
        [string]$Source,
        [string]$Destination,
        [string]$Message
    )

    return [pscustomobject]@{
        Action = $Action
        Status = $Status
        Source = $Source
        Destination = $Destination
        Message = $Message
    }
}

function Remove-LhmVerifiedSourceFile {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][long]$ExpectedLength,
        [Parameter(Mandatory)][string]$ExpectedHash
    )

    $pending = $Path + '.pending-delete-' + [guid]::NewGuid().ToString('N')
    try {
        Move-Item -LiteralPath $Path -Destination $pending
    }
    catch {
        return [pscustomobject]@{ Removed = $false; Reason = ('locked at removal point: ' + $_.Exception.Message) }
    }

    $currentLength = ([System.IO.FileInfo]::new($pending)).Length
    $currentHash = $null
    if ($currentLength -eq $ExpectedLength) {
        $currentHash = Get-LhmFileSha256 -Path $pending
    }

    if ($currentLength -ne $ExpectedLength -or $currentHash -cne $ExpectedHash.ToLowerInvariant()) {
        try {
            Move-Item -LiteralPath $pending -Destination $Path
            return [pscustomobject]@{ Removed = $false; Reason = 'source changed after verification; source restored' }
        }
        catch {
            return [pscustomobject]@{ Removed = $false; Reason = ('source changed after verification; restore failed: ' + $_.Exception.Message) }
        }
    }

    Remove-Item -LiteralPath $pending -Force
    return [pscustomobject]@{ Removed = $true; Reason = 'verified' }
}
