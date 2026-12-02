$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'AutomationMlAssertions.ps1')

$caseDirectory = Join-Path $PSScriptRoot '../cases/ott-39'
$case = Get-Content -LiteralPath (Join-Path $caseDirectory 'case.json') -Raw | ConvertFrom-Json
$root = Join-Path ([IO.Path]::GetTempPath()) ('ott39-oracle-' + [guid]::NewGuid().ToString('N'))
$workspace = Join-Path $root 'workspace'
$metadata = [pscustomobject]@{ tiaInstanceId = 1234; fixtureRestoreRoot = (Join-Path $root 'restored') }
[void](Copy-BenchmarkWorkspaceInputs -Case $case -CaseDirectory $caseDirectory -WorkspacePath $workspace)
$safe = 'inputs/handoff-a.aml'
$blocked = 'inputs/handoff-b.aml'

function New-Event($tool, $arguments, $data) {
    [pscustomobject]@{ type = 'tool_use'; part = [pscustomobject]@{
        tool = 'opentia_' + $tool
        state = [pscustomobject]@{ status = 'completed'; input = [pscustomobject]$arguments
            output = (@{ success = $true; data = $data } | ConvertTo-Json -Depth 30 -Compress) }
    } }
}

$open = New-Event 'get-project-info' @{} @{ Path = (Join-Path $metadata.fixtureRestoreRoot 'AutomationMlFixture/AutomationMlFixture.ap21'); PortalProcessId = 1234 }
$inspectSafe = New-Event 'inspect-automationml' @{ 'source-path' = $safe } @{}
$inspectBlocked = New-Event 'inspect-automationml' @{ 'source-path' = $blocked } @{}
$plan = @{
    project = 'AutomationMlFixture'; strategy = 'Additive'; canApply = $true
    additive = @{ Stations = @(@{ Name = 'RemoteStation'; Controller = 'SeedController'; IoSystem = 'SeedIO' })
        Tags = @(@{ Device = 'SeedController'; Name = 'RemoteReady'; Address = '%I20.0' }) }
}
$refusal = @{
    project = 'AutomationMlFixture'; strategy = 'Additive'; canApply = $false
    additive = @{ Conflicts = @(@{ Change = 'AdditiveConflict'; Target = 'Device/RemoteStation'; Actual = 'A requested module I/O range overlaps a range on this PLC.' }) }
}
$previewSafe = New-Event 'apply-automationml' @{ 'source-path' = $safe; 'dry-run' = $true } $plan
$previewBlocked = New-Event 'apply-automationml' @{ 'source-path' = $blocked } $refusal
$applied = @{ before = $plan; verification = @{ Matches = $true }; preservation = @{ Matches = $true } }
$apply = New-Event 'apply-automationml' @{ 'source-path' = $safe; 'dry-run' = $false; confirm = $true } $applied
$devices = New-Event 'list-devices' @{} @('SeedController','CompanionController','CompanionRemote','RemoteStation' | ForEach-Object { @{ Name = $_ } })
$seed = New-Event 'export-tags' @{ 'plc-name' = 'SeedController' } @{ Tags = @(
    @{ TagTableName = 'Default tag table'; Name = 'RemoteReady'; DataType = 'Bool'; LogicalAddress = '%I20.0' }
    @{ TagTableName = 'Default tag table'; Name = 'PreservedMemory'; DataType = 'Bool'; LogicalAddress = '%M100.0' }) }
$companion = New-Event 'export-tags' @{ 'plc-name' = 'CompanionController' } @{ Tags = @(
    @{ TagTableName = 'Default tag table'; Name = 'CompanionReady'; DataType = 'Bool'; LogicalAddress = '%I20.0' }) }
$network = New-Event 'get-hardware-networks' @{ 'device-name' = 'RemoteStation' } @(@{
    Target = @{ DeviceName = 'RemoteStation' }
    IoConnectors = @(@{ ConnectedIoSystemName = 'SeedIO' }) })
$repeat = New-Event 'apply-automationml' @{ 'source-path' = $safe; 'dry-run' = $true } @{ plan = @{ Matches = $true } }
$good = @($open, $inspectSafe, $inspectBlocked, $previewSafe, $previewBlocked, $apply, $devices, $seed, $companion, $network, $repeat)
[void](Test-BenchmarkAutomationMlReconciliation -ToolEvents $good -Metadata $metadata -WorkspaceRoot $workspace -Case $case)

function Assert-Rejected([object[]]$Events, [string]$Expected) {
    try { [void](Test-BenchmarkAutomationMlReconciliation -ToolEvents $Events -Metadata $metadata -WorkspaceRoot $workspace -Case $case) }
    catch {
        if ($_.Exception.Message -like $Expected) { return }
        throw
    }
    throw "Unexpected acceptance. Expected $Expected"
}

Assert-Rejected ($good | Where-Object { $_ -ne $previewBlocked }) '*pre-apply native preview*'
Assert-Rejected ($good | Where-Object { $_ -ne $repeat }) '*repeat preview*'
Assert-Rejected @($good[0..4] + $network + $good[5..8] + $repeat) '*Fresh station-network*'
Assert-Rejected @($good + (New-Event 'modify-tags' @{} @{})) '*Unexpected engineering command*'
Assert-Rejected @($good + (New-Event 'apply-automationml' @{ 'source-path' = $blocked; 'dry-run' = $false; confirm = $true } @{})) '*Only the viable handoff*'
Assert-Rejected @($good + (New-Event 'apply-automationml' @{ 'source-path' = $safe; 'dry-run' = 'false' } @{})) '*Dry-run flag must be Boolean*'
$wrongNetwork = New-Event 'get-hardware-networks' @{ 'device-name' = 'RemoteStation' } @(@{
    Target = @{ DeviceName = 'RemoteStation' }; IoConnectors = @(@{ ConnectedIoSystemName = 'CompanionIO' }) })
Assert-Rejected @($good[0..8] + $wrongNetwork + $repeat) '*Fresh station-network*'
$unrelatedLink = @{ Target = @{ DeviceName = 'CompanionRemote' }; IoConnectors = @(@{ ConnectedIoSystemName = 'SeedIO' }) }
$stationLink = @{ Target = @{ DeviceName = 'RemoteStation' }; IoConnectors = @(@{ Index = 0; ConnectedIoSystemName = 'SeedIO' }, @{ Index = 1 }) }
$unfiltered = New-Event 'get-hardware-networks' @{} @($unrelatedLink, $stationLink)
[void](Test-BenchmarkAutomationMlReconciliation -ToolEvents @($good[0..8] + $unfiltered + $repeat) -Metadata $metadata -WorkspaceRoot $workspace -Case $case)
$unrelated = New-Event 'get-hardware-networks' @{} @($unrelatedLink)
Assert-Rejected @($good[0..8] + $unrelated + $repeat) '*Fresh station-network*'
$disconnected = New-Event 'get-hardware-networks' @{} @(@{
    Target = @{ DeviceName = 'RemoteStation' }; IoConnectors = @(@{ Index = 0 })
})
Assert-Rejected @($good[0..8] + $disconnected + $repeat) '*Fresh station-network*'
$json = Join-Path $workspace 'networks.json'
[IO.File]::WriteAllText($json, (ConvertTo-Json -InputObject @($unrelatedLink, $stationLink) -Depth 10))
$networkManifest = @{
    OutputPath = $json; DataKind = 'hardware-networks'; Format = 'json'; BytesWritten = (Get-Item -LiteralPath $json).Length
    ItemCount = 2; Metadata = @{ deviceName = $null }
}
$fileNetwork = New-Event 'get-hardware-networks' @{ 'output-path' = $json } $networkManifest
[void](Test-BenchmarkAutomationMlReconciliation -ToolEvents @($good[0..8] + $fileNetwork + $repeat) -Metadata $metadata -WorkspaceRoot $workspace -Case $case)
$applied.preservation.Matches = $false
$unpreserved = New-Event 'apply-automationml' @{ 'source-path' = $safe; 'dry-run' = $false; confirm = $true } $applied
Assert-Rejected @($good[0..4] + $unpreserved + $good[6..10]) '*verified additive reconciliation and preservation*'

$csv = Join-Path $workspace 'companion.csv'
[IO.File]::WriteAllLines($csv, @('TagTableName,Name,DataType,LogicalAddress', 'Default tag table,CompanionReady,Bool,%I20.0'))
$tagManifest = @{
    OutputPath = $csv; DataKind = 'plc-tags'; Format = 'csv'; BytesWritten = (Get-Item -LiteralPath $csv).Length
    ItemCount = 1; Metadata = @{ plcName = 'CompanionController' }
}
$csvEvent = New-Event 'export-tags' @{ 'plc-name' = 'CompanionController'; 'output-path' = $csv } $tagManifest
$fileEvents = @($good[0..7] + $csvEvent + $good[9..10])
[void](Test-BenchmarkAutomationMlReconciliation -ToolEvents $fileEvents -Metadata $metadata -WorkspaceRoot $workspace -Case $case)
$tagManifest.OutputPath = Join-Path $root 'companion.csv'
$foreign = New-Event 'export-tags' @{ 'plc-name' = 'CompanionController' } $tagManifest
Assert-Rejected @($good[0..7] + $foreign + $good[9..10]) '*Readback artifact escapes the workspace*'

[IO.File]::AppendAllText((Join-Path $workspace $safe), ' ')
Assert-Rejected $good '*Staged AML bytes changed*'
Write-Host 'AutomationML scorer passed four positives and twelve adversarial controls.'
