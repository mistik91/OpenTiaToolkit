# Offline regression cases for the fixed Phase 11B qualification profile.
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$test = Join-Path $PSScriptRoot 'Test-ScopedHardwareInventory.ps1'
$profile = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'test-assets/Et200MpScope.json') -Raw
$peer = @'
[
 ["device",["root","Peer"],"System:Device.S71500"],
 ["item",[["root","Peer","CPU"],["Peer",[1,"CPU","OrderNumber:6ES7 511-1FK01-0AB0/V2.9"]]],1,"OrderNumber:6ES7 511-1FK01-0AB0/V2.9",[]],
 ["item",[["root","Peer","CPU","X1"],["Peer",[1,"CPU","OrderNumber:6ES7 511-1FK01-0AB0/V2.9"],[32768,"X1",null]]],32768,null,[]],
 ["node",[["root","Peer","CPU","X1"],["Peer",[1,"CPU","OrderNumber:6ES7 511-1FK01-0AB0/V2.9"],[32768,"X1",null]]],"X1",null,"192.168.0.1","255.255.255.0"],
 ["controller",[["root","Peer","CPU","X1"],["Peer",[1,"CPU","OrderNumber:6ES7 511-1FK01-0AB0/V2.9"],[32768,"X1",null]]],null]
]
'@
$path = [IO.Path]::GetTempFileName()
function Test-Scenario([scriptblock]$change, [string]$blocker = '') {
    $rows = @($profile | ConvertFrom-Json) + @($peer | ConvertFrom-Json)
    $byKind = @{}
    foreach ($row in $rows) {
        if ($row[0] -eq 'io' -and $row[2] -ne 'Input') { continue }
        $byKind[$row[0]] = $row
    }
    . $change
    $line = ConvertTo-Json -InputObject $rows -Compress -Depth 32
    [IO.File]::WriteAllLines($path, [string[]]@($line,$line))
    $result = (& $test -SnapshotPath $path -ExpectedDevices MainPLC,Remote1,Peer -QualifyEt200Mp).Qualification
    if ($result.ApplyAvailable -or $result.QualifiedForExperiment -ne ($blocker -eq '') -or
        ($blocker -and $blocker -notin $result.Blockers)) {
        throw "Unexpected result for $change. Expected '$blocker', got $($result.Blockers)"
    }
    return $result
}
try {
    $initial = Test-Scenario {}
    $different = Test-Scenario { $byKind.node[4] = '192.168.0.2' }
    if ($initial.ScopeSha256 -ne $different.ScopeSha256 -or $initial.OutsideSha256 -eq $different.OutsideSha256) {
        throw 'The outside inventory must be independently comparable.'
    }
    Test-Scenario { $byKind.protection[4] = 'WithPassword' } 'protectedOrUnknown' | Out-Null
    Test-Scenario { $byKind.candidate[6] = $false } 'slotNotConfirmed' | Out-Null
    Test-Scenario { $byKind.candidate[5] = 6 } 'unexpected:candidate' | Out-Null
    Test-Scenario { $byKind.node[3] = 'SeedPN' } 'connectedPeer' | Out-Null
    Test-Scenario { $byKind.controller[2] = @('SeedIO',100) } 'connectedPeer' | Out-Null
    Test-Scenario { $rows = $rows[0..($rows.Count-2)] } 'unverifiedPeerInterface' | Out-Null
    Test-Scenario { $byKind.member[2] = @('SeedIO',101) } 'unexpected:member' | Out-Null
    Test-Scenario { $rows += ,$byKind.item } 'ambiguousPhysicalPath' | Out-Null
    Test-Scenario { $rows += ,$byKind.protection } 'unexpected:protection' | Out-Null
    Test-Scenario { $byKind.io[5] = @() } 'unresolvedAddress' | Out-Null
    Test-Scenario { $byKind.io[5] = @('another owner') } 'unexpected:io' | Out-Null
    Test-Scenario { $byKind.io[2] = 'Input'; $byKind.io[3] = 119; $byKind.io[4] = 9 } 'inputOverlap' | Out-Null
    Test-Scenario { $byKind.io[2] = 'Input'; $byKind.io[3] = 123 } 'inputOverlap' | Out-Null
    Test-Scenario { $byKind.candidate[2][2][2] = 'Unsupported' } 'unexpected:candidate' | Out-Null
    Test-Scenario { $byKind.io[3] = 119; $byKind.io[4] = 8 } 'unexpected:io' | Out-Null
    Test-Scenario { $rows = @($rows | Where-Object { $_[0] -ne 'protection' }) } 'missingOrChanged:protection' | Out-Null
    Test-Scenario { $byKind.protection[3] = $null } 'protectedOrUnknown' | Out-Null
    Test-Scenario { $byKind.candidate[6] = 'true' } 'slotNotConfirmed' | Out-Null
    Test-Scenario { $rows = @($rows | Where-Object { $_[0] -ne 'item' -or $_[3] -notlike '*511-1FK01*' }) } 'unverifiedPeerCpu' | Out-Null
    Test-Scenario { $byKind.item[3] = 'Unknown' } 'unsupportedPeerHardware' | Out-Null
    Test-Scenario { $byKind.controller[1][1][1][1] = 'OtherCPU' } 'unverifiedPeerCpu' | Out-Null
    '23 scoped qualification cases passed.'
}
finally { Remove-Item -LiteralPath $path }
