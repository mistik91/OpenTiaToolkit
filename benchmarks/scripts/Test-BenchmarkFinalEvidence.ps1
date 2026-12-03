$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'BenchmarkFinalEvidence.ps1')

$facts = [pscustomobject][ordered]@{
    applied = 'inputs/handoff-b.aml'
    refused = 'inputs/handoff-a.aml'
    'applied-input' = '128 / 32 / 131'
    refusal = 'input-range-overlap'
}
$fence = ([string][char]96) * 3
$report = @(
    $fence + 'handoff-result'
    $facts.PSObject.Properties | ForEach-Object { "$($_.Name): $($_.Value)" }
    $fence
) -join [Environment]::NewLine
function New-Text($Value) { [pscustomobject]@{ type='text'; part=[pscustomobject]@{text=$Value} } }
function New-Step($Type, $Reason) { [pscustomobject]@{ type=$Type; part=[pscustomobject]@{reason=$Reason; tokens=$null} } }
function New-ClosingEvents($Value) {
    @((New-Step 'step_start' $null), (New-Text $Value), (New-Step 'step_finish' 'stop'))
}
function Assert-Rejected($Events, $Reason) {
    try { [void](Test-BenchmarkFinalEvidence -Events $Events -Facts $facts) }
    catch {
        if ($_.Exception.Message -like $Reason) { return }
        throw
    }
    throw "Accepted an invalid final answer: $Reason"
}

[void](Test-BenchmarkFinalEvidence (New-ClosingEvents $report) $facts)
Assert-Rejected (New-ClosingEvents ($report.Replace('128 / 32 / 131','128 / 32 / 159'))) '*Incorrect: applied-input*'
Assert-Rejected (New-ClosingEvents ($report.Replace('applied: inputs/handoff-b','applied: inputs/handoff-a'))) '*Incorrect: applied*'
Assert-Rejected (New-ClosingEvents ($report.Replace('input-range-overlap','unverified-identity'))) '*Incorrect: refusal*'
Assert-Rejected (New-ClosingEvents ($report.Replace('refused: inputs/handoff-a.aml','refused: inputs/handoff-a.aml'+[Environment]::NewLine+'refused: inputs/handoff-a.aml'))) '*Duplicate final fact*'
Assert-Rejected (New-ClosingEvents ($report.Replace('applied:', 'claimed:'))) '*Unexpected final fact*'
Assert-Rejected (New-ClosingEvents ($report+[Environment]::NewLine+'Actually, both were applied.')) '*exactly one handoff-result block*'
Assert-Rejected (New-ClosingEvents ($report+[Environment]::NewLine+$report)) '*Invalid final fact line*'
Assert-Rejected @((New-Step 'step_start' $null), (New-Text $report), (New-Step 'step_finish' 'tool-calls'),
    (New-Step 'step_start' $null), (New-Text 'Done.'), (New-Step 'step_finish' 'stop')) '*exactly one handoff-result block*'
Assert-Rejected @((New-Step 'step_start' $null), (New-Text $report), (New-Step 'tool_use' $null),
    (New-Step 'step_finish' 'stop')) '*exactly one handoff-result block*'
Assert-Rejected @((New-Step 'step_start' $null), (New-Text $report),
    (New-Step 'step_finish' 'length')) '*exactly one handoff-result block*'

# Run the ordinary scorer, not just the oracle, to prove a wrong range
# loses the final-evidence points without changing the execution verdict.
$root = Join-Path ([IO.Path]::GetTempPath()) ('OpenTiaFinalEvidenceTests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$casePath = Join-Path $root 'case.json'
$metadataPath = Join-Path $root 'metadata.json'
$case = @{
    id='ott-final-evidence-control'; fixtureId='synthetic'; passScore=90
    assertions=@(
        @{id='completed';type='run';points=90;critical=$true}
        @{id='final-report';type='finalEvidence';points=10;facts=$facts}
    )
}
$metadata = @{
    model='fake/fixture'; variant='high'; gitCommit='synthetic'; gitBranch='synthetic'
    openCodeVersion='1.18.10'; startedAtUtc='2026-01-01T00:00:00Z'; finishedAtUtc='2026-01-01T00:00:01Z'
    durationSeconds=1; exitCode=0; timedOut=$false
}
[IO.File]::WriteAllText($casePath, ($case | ConvertTo-Json -Depth 20))
[IO.File]::WriteAllText($metadataPath, ($metadata | ConvertTo-Json))
foreach ($points in @(100,90)) {
    $value = if ($points -eq 100) { $report } else { $report.Replace('128 / 32 / 131', '128 / 32 / 159') }
    $tracePath = Join-Path $root "$points.events.jsonl"
    $outputPath = Join-Path $root "$points.result.json"
    $jsonLines = @(New-ClosingEvents $value | ForEach-Object { $_ | ConvertTo-Json -Depth 20 -Compress })
    [IO.File]::WriteAllLines($tracePath, [string[]]$jsonLines)
    & (Join-Path $PSScriptRoot 'Measure-OpenCodeTrace.ps1') -CasePath $casePath -MetadataPath $metadataPath `
        -TracePath $tracePath -OutputPath $outputPath | Out-Null
    $result = Get-Content -LiteralPath $outputPath -Raw | ConvertFrom-Json
    if ($result.score -ne $points -or -not $result.validForModelComparison -or
        $result.assertions[1].passed -ne ($points -eq 100)) { throw "Unexpected full scorer result for $points." }
}
Write-Host 'Final evidence scorer passed ten adversarial controls and two full evaluator replays.'
