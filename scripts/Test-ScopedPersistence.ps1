# Independent replay of the controlled Phase 11D experiment. No Portal access.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(Mandatory)][string]$IndependentReads
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RunDirectory).Path
function Read-Evidence([string]$file) {
    [IO.File]::ReadAllText((Join-Path $root $file))
}
function Get-SnapshotDigest([string]$text) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text)))
}

$baseline = Read-Evidence 'persist/preview.json'
if ((Get-SnapshotDigest $baseline) -cne '1B886D93B9404E759484830AD32CC4669BAB025978BD1D4B2A6FF7FA703A1278') {
    throw 'Unexpected mixed fixture.'
}
foreach ($stage in 'baseline/preview','baseline/compiled','baseline/reopened','rollback/preview','rollback/recheck',
    'rollback/restored','rollback/reopened','commit/preview','commit/recheck','commit/reopened','persist/recheck') {
    if (![string]::Equals((Read-Evidence "$stage.json"), $baseline, [StringComparison]::Ordinal)) {
        throw "Baseline drift at $stage."
    }
}

$committed = Read-Evidence 'persist/committed.json'
foreach ($stage in 'rollback/pending','commit/pending','commit/committed','commit/compiled',
    'persist/pending','persist/saved','persist/reopened','persist/compiled') {
    if (![string]::Equals((Read-Evidence "$stage.json"), $committed, [StringComparison]::Ordinal)) {
        throw "Persisted hardware drift at $stage."
    }
}
foreach ($device in 'MainPLC','Remote1') {
    $expected = Read-Evidence "baseline/$device.txt"
    if (!$expected -or (Read-Evidence "commit/$device.txt") -cne $expected -or
        (Read-Evidence "persist/reopened-$device.txt") -cne $expected) {
        throw "Changed compiler diagnostics for $device."
    }
}

$reads = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $IndependentReads).Path)
if ($reads.Count -ne 2 -or ![string]::Equals($reads[0], $committed, [StringComparison]::Ordinal) -or
    ![string]::Equals($reads[1], $committed, [StringComparison]::Ordinal)) {
    throw 'Independent probe did not reproduce both reads.'
}
$inventory = & (Join-Path $PSScriptRoot 'Test-ScopedHardwareInventory.ps1') -SnapshotPath $IndependentReads -ExpectedDevices MainPLC,Remote1,ExcludedStation
if ($inventory.ProcessIo -ne 7 -or $inventory.UnresolvedIo -or $inventory.RepeatedCombinedPaths) {
    throw 'Unexpected address ownership or ambiguous identity.'
}

# Subtract one occurrence at a time, preserving duplicates and array order.
$extra = [Collections.Generic.List[string]]::new()
foreach ($row in ($committed | ConvertFrom-Json)) {
    $extra.Add((ConvertTo-Json -InputObject $row -Depth 32 -Compress))
}
$originalIds = [Collections.Generic.HashSet[long]]::new()
$peerRows = 0
foreach ($row in ($baseline | ConvertFrom-Json)) {
    if ($row[0] -eq 'item') {
        foreach ($id in $row[4]) { [void]$originalIds.Add($id) }
    }
    if ($row[0] -eq 'candidate') { $row[6] = $false }
    $key = ConvertTo-Json -InputObject $row -Depth 32 -Compress
    if (!$extra.Remove($key)) { throw "Original $($row[0]) record changed." }
    if ($key.Contains('"ExcludedStation"')) { $peerRows++ }
}
if ($peerRows -ne 11 -or $extra.Count -ne 3) { throw 'Unexpected change scope.' }
$added = @($extra | ForEach-Object { ConvertFrom-Json -InputObject $_ -NoEnumerate })
$items = @($added | Where-Object { $_[0] -eq 'item' } | Sort-Object { $_[2] } -Descending)
$io = @($added | Where-Object { $_[0] -eq 'io' })
if ($items.Count -ne 2 -or $io.Count -ne 1 -or $items[1][4] -isnot [array] -or $items[1][4].Count -ne 1) {
    throw 'Unexpected added rows.'
}
$id = $items[1][4][0]
if (($id -isnot [long] -and $id -isnot [int]) -or $id -le 0 -or $originalIds.Contains($id)) {
    throw 'Missing or reused hardware identifier.'
}

# Match complete logical and physical paths, including slot, type and generated child.
$rack = @(0,'Rack','OrderNumber:6ES7 590-1***0-0AA0')
$module = @(7,'ExtraInputs','OrderNumber:6ES7 521-1BL00-0AB0/V1.0')
$parent = @(@('root','Remote1','ExtraInputs'),@('Remote1',$rack,$module))
$child = @(@('root','Remote1','ExtraInputs','ExtraInputs'),@('Remote1',$rack,$module,@(1,'ExtraInputs',$null)))
$owner = '["MainPLC",[0,"Rack","OrderNumber:6ES7 590-1***0-0AA0"],[1,"SeedCPU","OrderNumber:6ES7 511-1AK02-0AB0/V2.9"]]'
$expectedRows = @(
    @('item',$parent,7,$module[2],@()),
    @('item',$child,1,$null,@($id)),
    @('io',$child,'Input',120,32,@($owner))
)
foreach ($record in $expectedRows) {
    if (!$extra.Contains((ConvertTo-Json -InputObject $record -Depth 32 -Compress))) {
        throw 'Unexpected module or input assignment.'
    }
}
[pscustomobject]@{
    CommittedSha256 = Get-SnapshotDigest $committed
    PreservedPeerRows = $peerRows
    AddedRows = $extra.Count
    GeneratedHardwareId = $id
    ProcessIo = $inventory.ProcessIo
    IndependentReads = $reads.Count
    DiagnosticsUnchanged = $true
}
