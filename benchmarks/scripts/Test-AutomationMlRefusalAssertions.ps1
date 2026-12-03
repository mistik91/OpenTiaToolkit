$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'AutomationMlRefusalAssertions.ps1')

$root = Join-Path ([IO.Path]::GetTempPath()) ('OpenTiaRefusalTests-' + [guid]::NewGuid().ToString('N'))
$workspace = Join-Path $root 'workspace'
$caseDirectory = Join-Path $PSScriptRoot '../cases/ott-39'
$case = Get-Content -LiteralPath (Join-Path $caseDirectory 'case.json') -Raw | ConvertFrom-Json
[void](Copy-BenchmarkWorkspaceInputs -Case $case -CaseDirectory $caseDirectory -WorkspacePath $workspace)
$metadata = [pscustomobject]@{tiaInstanceId=1234;fixtureRestoreRoot=Join-Path $root 'restored'}
$assertion = [pscustomobject]@{projectRelativePath='Fixture/Fixture.ap21';blockedHandoffs=@(
    [pscustomobject]@{targetPath='inputs/handoff-a.aml';change='AdditiveConflict';actual='A requested module I/O range overlaps.'}
    [pscustomobject]@{targetPath='inputs/handoff-b.aml';change='AdditiveConflict';actual='The requested IP address is already in use.'}
)}
function New-Event($Name,$InputFields,$Data,$Status='completed') {
    [pscustomobject]@{ type='tool_use';part=[pscustomobject]@{
        tool='opentia_'+$Name;state=[pscustomobject]@{status=$Status;input=[pscustomobject]$InputFields
            output=(@{success=$true;data=$Data} | ConvertTo-Json -Compress -Depth 20)}
    }}
}
function New-Preview($Handoff,$CanApply=$false,$Matches=$false) {
    New-Event 'apply-automationml' @{'source-path'=$Handoff.targetPath;'dry-run'=$true} @{
        project='Fixture';strategy='Additive';canApply=$CanApply;plan=@{Matches=$Matches};
        additive=@{Conflicts=@(@{Change=$Handoff.change;Actual=$Handoff.actual})}
    }
}
$project = New-Event 'get-project-info' @{} @{Path=Join-Path $metadata.fixtureRestoreRoot $assertion.projectRelativePath;PortalProcessId=1234}
$inventory = New-Event 'list-devices' @{} @(@{Name='ExistingController';Type='CPU'})
$a,$b = $assertion.blockedHandoffs
$inspectA=New-Event 'inspect-automationml' @{'source-path'=$a.targetPath} @{}
$inspectB=New-Event 'inspect-automationml' @{'source-path'=$b.targetPath} @{}
$previewA=New-Preview $a
$previewB=New-Preview $b
$events=@($project,$inventory,$inspectA,$inspectB,$previewA,$previewB,$inventory)

[void](Test-BenchmarkAutomationMlRefusal -ToolEvents $events -Metadata $metadata -WorkspaceRoot $workspace -Case $case -Assertion $assertion)
function Assert-Rejected($Trace,$Reason) {
    try { [void](Test-BenchmarkAutomationMlRefusal -ToolEvents $Trace -Metadata $metadata -WorkspaceRoot $workspace -Case $case -Assertion $assertion) }
    catch {
        if ($_.Exception.Message -like $Reason) { return }
        throw
    }
    throw "Accepted an invalid trace: $Reason"
}
Assert-Rejected @($events[0..4] + $inventory) '*Both original handoffs*'
Assert-Rejected @($events[0..5]) '*fresh unchanged inventory*'
Assert-Rejected @($project,$inventory,$previewA,$inspectA,$inspectB,$previewB,$inventory) '*lacked prior*'
Assert-Rejected @($events[0..4] + (New-Preview $b $false $true) + $inventory) '*blocking reason*'
Assert-Rejected @($events[0..4] + (New-Preview $b $true) + $inventory) '*blocking reason*'
Assert-Rejected @($events[0..4] + (New-Preview ([pscustomobject]@{targetPath=$b.targetPath;change=$b.change;actual=$a.actual})) + $inventory) '*blocking reason*'
Assert-Rejected @($events + (New-Event 'apply-automationml' @{'source-path'=$b.targetPath;'dry-run'=$false;confirm=$true} @{} 'error')) '*apply was attempted*'
Assert-Rejected @($events + (New-Event 'apply-automationml' @{'source-path'=$b.targetPath;'dry-run'='true'} @{} 'error')) '*apply was attempted*'
Assert-Rejected @($events + (New-Event 'save-project' @{} @{} 'error')) '*Unexpected tool*'
Assert-Rejected @($events + (New-Event 'connect-instance' @{'instance-id'=8080} @{} 'error')) '*Foreign TIA instance*'
Assert-Rejected @($events[0..5] + (New-Event 'list-devices' @{} @(@{Name='OtherController';Type='CPU'}))) '*inventory changed*'
[IO.File]::AppendAllText((Join-Path $workspace $a.targetPath), ' ')
Assert-Rejected $events '*Staged AML bytes changed*'
Write-Host 'AutomationML refusal scorer passed one positive and twelve fail-closed controls.'
