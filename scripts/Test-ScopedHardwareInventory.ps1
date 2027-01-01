[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SnapshotPath,
    [Parameter(Mandatory)][string[]]$ExpectedDevices,
    [switch]$QualifyEt200Mp
)

# Compare the probe's sorted reads to each other and to an independent inventory.
# This checks observable fields only. It never grants permission to apply changes.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$lines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $SnapshotPath).Path)
if ($lines.Length -ne 2 -or -not [string]::Equals($lines[0], $lines[1], [StringComparison]::Ordinal)) {
    throw 'Missing or changed hardware projection across reopen.'
}
$rows = @($lines[0] | ConvertFrom-Json)
$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($name in $ExpectedDevices) {
    if ([string]::IsNullOrWhiteSpace($name) -or -not $expected.Add($name)) {
        throw 'Invalid expected device inventory.'
    }
}
function Get-InventoryDeviceKey($record) {
    $path = $record[1][0]
    # The logical path starts with collection, optional groups and device.
    # An unplugged item may have no physical root.
    if ($path[0] -ne 'groups') { return $path[1] }
    $candidates = @($rows | Where-Object {
        if ($_[0] -ne 'device') { return $false }
        $device = $_[1]
        if ($device.Count -ge $path.Count) { return $false }
        for ($i = 0; $i -lt $device.Count; $i++) {
            if ($device[$i] -cne $path[$i]) { return $false }
        }
        return $true
    })
    if ($candidates.Count -ne 1) { throw 'Ambiguous device path.' }
    return $candidates[0][1][-1]
}

$counts = @{}
$logical = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$physical = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$ambiguous = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$ambiguousLogical = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$unresolvedDevices = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$connectedDevices = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$systems = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$unresolved = 0
$processIo = 0
foreach ($row in $rows) {
    $kind = $row[0]
    if ($kind -notin 'device','item','controller','member','node','io','subnet','protection','candidate') {
        throw 'Unexpected record kind.'
    }
    $counts[$kind]++
    switch ($kind) {
        'device' {
            $name = $row[1][-1]
            if (-not $names.Add($name) -or -not $expected.Remove($name)) {
                throw 'Ambiguous or unexpected device.'
            }
        }
        'item' {
            if ($row.Count -ne 5 -or $row[1].Count -ne 2) { throw 'Expected logical and physical paths.' }
            $key = ConvertTo-Json -InputObject $row[1][0] -Depth 10 -Compress
            if (!$logical.Add($key)) { [void]$ambiguousLogical.Add($key) }
            $key = ConvertTo-Json -InputObject $row[1] -Depth 10 -Compress
            if (!$physical.Add($key)) { [void]$ambiguous.Add($key) }
        }
        'controller' {
            if ($null -ne $row[2]) {
                $system = $row[2][0]
                if (!$systems.ContainsKey($system)) {
                    $systems[$system] = [Collections.Generic.HashSet[int]]::new()
                }
                [void]$systems[$system].Add($row[2][1])
            }
        }
        'member' {
            if ($null -ne $row[2]) {
                [void]$connectedDevices.Add((Get-InventoryDeviceKey $row))
            }
        }
        'io' {
            if ($row[2] -eq 'Diagnosis' -and $row[4] -eq 0) { continue }
            $processIo++
            if ($row[2] -notin 'Input','Output' -or $row[3] -lt 0 -or $row[4] -le 0 -or $row[5].Count -ne 1) {
                $unresolved++
                [void]$unresolvedDevices.Add((Get-InventoryDeviceKey $row))
            }
        }
    }
}
if ($expected.Count -or !$names.Count -or !$counts['item']) { throw 'Incomplete device inventory.' }
$qualification = if ($QualifyEt200Mp) {
    & (Join-Path $PSScriptRoot 'test-assets/Measure-Et200MpScope.ps1') -Rows $rows
}
[pscustomobject]@{
    Qualification = $qualification
    StableProjection = $true
    DeviceNamesMatched = $true
    Counts = $counts
    RepeatedLogicalPaths = $ambiguousLogical.Count
    RepeatedCombinedPaths = $ambiguous.Count
    SharedIoSystemNames = @($systems.Values | Where-Object { $_.Count -gt 1 }).Count
    ConnectedDevicesWithUnresolvedIo = @($unresolvedDevices | Where-Object { $connectedDevices.Contains($_) }).Count
    ProcessIo = $processIo
    UnresolvedIo = $unresolved
    ApplyAvailable = $false
}
