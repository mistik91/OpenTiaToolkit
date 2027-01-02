# Called with the exact two-pass inventory already checked by Test-ScopedHardwareInventory.
# The single supported experiment is a 32-bit DI in slot 7, input bytes 120 through 123.
[CmdletBinding()]
param([Parameter(Mandatory)][object[]]$Rows)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$issues = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
function Block-Scope([string]$reason) { [void]$issues.Add($reason) }
function Format-Record($record) { ConvertTo-Json -InputObject $record -Depth 32 -Compress }

# Exact observable layout of the qualified public ET 200MP example, including
# controller physical path, rack, generated children, PN number and address owners.
$profile = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Et200MpScope.json') -Raw | ConvertFrom-Json
$remaining = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($record in $profile) { $remaining.Add((Format-Record $record), $record[0]) }
$inputStart = 120
$lengthBits = 32
$selected = 'MainPLC','Remote1'
$outside = [Collections.Generic.List[object]]::new()
$inside = [Collections.Generic.List[object]]::new()
$devices = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$observed = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$peerControllers = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$peerNodes = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$peerItems = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$peerDevices = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$controllerParents = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$peerCpus = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$peerArticle = 'OrderNumber:6ES7 511-1FK01-0AB0/V2.9'
$peerInterfaces = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$expectedSizes = @{ device=3; item=5; node=6; controller=3; member=4; io=6; candidate=7; protection=5; subnet=2 }

foreach ($r in $Rows) {
    $kind = $r[0]
    if ($expectedSizes[$kind] -ne $r.Count) { throw 'Malformed inventory record.' }
    if ($kind -eq 'subnet') {
        $inScope = $r[1] -eq 'SeedPN'
    } else {
        $direct = $kind -in 'device','candidate','protection'
        $logical = if ($direct) { $r[1] } else { $r[1][0] }
        # The first experiment only qualifies root and ungrouped collections.
        if ($logical[0] -cnotin 'root','ungrouped') {
            Block-Scope 'unsupportedGroup'
            $outside.Add($r)
            continue
        }
        $device = $logical[1]
        $inScope = $device -in $selected
        if ($kind -eq 'device') {
            [void]$devices.Add($device)
            if ($r[2] -match '^System:.*Proxy') { Block-Scope 'proxy' }
        } elseif (!$direct) {
            $physical = $r[1][1]
            if ($physical[0] -cne $device) { Block-Scope 'unresolvedPhysicalOwner' }
            if ($kind -eq 'item') {
                [void]$observed.Add($device)
                if (!$paths.Add((Format-Record $physical))) { Block-Scope 'ambiguousPhysicalPath' }
            }
        }
    }

    if ($kind -eq 'io' -and !($r[2] -ceq 'Diagnosis' -and $r[4] -eq 0)) {
        if ($r[2] -cnotin 'Input','Output' -or $r[3] -lt 0 -or $r[4] -le 0 -or $r[5].Count -ne 1) {
            Block-Scope 'unresolvedAddress'
        }
        if ($r[2] -ceq 'Input' -and ([long]$r[3] * 8) -lt ($inputStart * 8 + $lengthBits) -and
            ([long]$r[3] * 8 + $r[4]) -gt ($inputStart * 8)) {
            Block-Scope 'inputOverlap'
        }
    }
    if ($inScope) {
        $inside.Add($r)
        if ($kind -eq 'protection' -and ($r[3] -cne 'NoAccess' -or $r[4] -cne 'WithoutPassword')) {
            Block-Scope 'protectedOrUnknown'
        }
        if ($kind -eq 'candidate' -and ($r[6] -isnot [bool] -or !$r[6])) {
            Block-Scope 'slotNotConfirmed'
        }
        if (!$remaining.Remove((Format-Record $r))) { Block-Scope "unexpected:$kind" }
        continue
    }

    # Restrict the initial positive fixture to disconnected peers. Never infer
    # independence from a different display name, system number or IP alone.
    $outside.Add($r)
    switch ($kind) {
        'device' { [void]$peerDevices.Add($device) }
        'item' {
            [void]$peerItems.Add((Format-Record $r[1]))
            if ($r[3] -ceq $peerArticle -and $r[2] -eq 1) {
                if (!$peerCpus.Add((Format-Record $physical))) { Block-Scope 'ambiguousPeerCpu' }
            } elseif ($null -ne $r[3] -and $r[3] -cne 'OrderNumber:6ES7 590-1***0-0AA0') {
                Block-Scope 'unsupportedPeerHardware'
            }
        }
        'node' {
            if ($null -ne $r[3]) { Block-Scope 'connectedPeer' }
            if (!$peerNodes.Add((Format-Record $r[1]))) { Block-Scope 'duplicatePeerNode' }
        }
        'controller' {
            if ($null -ne $r[2]) { Block-Scope 'connectedPeer' }
            if (!$peerControllers.Add((Format-Record $r[1]))) { Block-Scope 'duplicatePeerController' }
            if (!$peerInterfaces.Add($device)) { Block-Scope 'ambiguousPeerController' }
            if ($physical.Count -lt 3) { Block-Scope 'unverifiedPeerCpu' }
            else {
                $parent = $physical[0..($physical.Count - 2)]
                [void]$controllerParents.Add((Format-Record $parent))
                if ($parent[-1][2] -cne $peerArticle) { Block-Scope 'unverifiedPeerCpu' }
            }
        }
        'member' { Block-Scope 'externalConnector' }
        'protection' { Block-Scope 'additionalStandardController' }
        'candidate' { Block-Scope 'additionalStation' }
        'io' { Block-Scope 'externalAddressDependency' }
        'subnet' { Block-Scope 'additionalSubnet' }
    }
}
if ($peerDevices.Count -gt 1 -or !$peerCpus.SetEquals($controllerParents)) { Block-Scope 'unverifiedPeerCpu' }
if (!$peerDevices.SetEquals($peerInterfaces) -or !$peerControllers.SetEquals($peerNodes) -or
    !$peerNodes.IsSubsetOf($peerItems)) { Block-Scope 'unverifiedPeerInterface' }
foreach ($kind in $remaining.Values) { Block-Scope "missingOrChanged:$kind" }
if (!$devices.SetEquals($observed)) { Block-Scope 'incompleteTree' }

function Get-ProjectionHash($records) {
    $text = Format-Record $records
    $bytes = [Text.Encoding]::UTF8.GetBytes($text)
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}
[pscustomobject]@{
    Profile = 'ET200MP-ST-DI32'
    QualifiedForExperiment = $issues.Count -eq 0
    ApplyAvailable = $false
    Controller = 'MainPLC'
    Station = 'Remote1'
    Slot = 7
    InputStart = $inputStart
    LengthBits = $lengthBits
    ScopeRows = $inside.Count
    Blockers = @($issues | Sort-Object)
    ScopeSha256 = Get-ProjectionHash $inside
    OutsideSha256 = Get-ProjectionHash $outside
    OutsideRows = $outside.Count
}
