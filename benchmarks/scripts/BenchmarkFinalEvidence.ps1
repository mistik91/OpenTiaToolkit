function Get-BenchmarkClosingAnswer {
    param([object[]]$Events)

    $stop = -1
    for ($i = $Events.Count - 1; $i -ge 0; $i--) {
        if ($Events[$i].type -ne 'step_finish') { continue }
        if ($Events[$i].part.reason -ceq 'stop') { $stop = $i }
        break
    }
    if ($stop -lt 1) { return '' }

    $start = $stop - 1
    while ($start -ge 0 -and $Events[$start].type -notin @('step_start','step_finish','tool_use')) { $start-- }
    $parts = @(for ($i = $start + 1; $i -lt $stop; $i++) {
        if ($Events[$i].type -ceq 'text') { [string]$Events[$i].part.text }
    })
    return ($parts -join [Environment]::NewLine).Trim()
}

function Assert-BenchmarkFinalEvidenceDefinition {
    param([object]$Facts)

    if ($Facts -isnot [pscustomobject]) { throw 'Final evidence requires 1-20 named facts.' }
    $entries = @($Facts.PSObject.Properties)
    if ($entries.Count -lt 1 -or $entries.Count -gt 20) {
        throw 'Final evidence requires 1-20 named facts.'
    }
    foreach ($entry in $entries) {
        if ($entry.Name -cnotmatch '^[a-z][a-z0-9-]*$' -or
            $entry.Value -isnot [string] -or $entry.Value.Length -gt 160 -or
            [string]::IsNullOrWhiteSpace($entry.Value) -or
            $entry.Value -cne $entry.Value.Trim() -or $entry.Value -match '[\r\n]') {
            throw 'Final evidence expects lower-case fact names and single-line string values.'
        }
    }
}

function Test-BenchmarkFinalEvidence {
    param([object[]]$Events, [object]$Facts)

    Assert-BenchmarkFinalEvidenceDefinition $Facts
    $answer = Get-BenchmarkClosingAnswer $Events
    # Literal single-fence format avoids accepting duplicated or contradictory final claims.
    $fence = ([string][char]96) * 3
    $pattern = '\A' + $fence + 'handoff-result\r?\n(?<body>[\s\S]+?)\r?\n' + $fence + '\z'
    $match = [regex]::Match($answer, $pattern)
    if (-not $match.Success) { throw 'Final response must contain exactly one handoff-result block and no other text.' }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $wrong = [Collections.Generic.List[string]]::new()
    foreach ($line in ($match.Groups['body'].Value -split '\r?\n')) {
        if ($line -cnotmatch '^(?<key>[a-z][a-z0-9-]*): (?<value>\S(?:[^\r\n]*\S)?)$') { throw 'Invalid final fact line.' }
        $key = $Matches.key
        $value = $Matches.value
        $expected = $Facts.PSObject.Properties[$key]
        if ($null -eq $expected) { throw "Unexpected final fact '$key'." }
        if (-not $seen.Add($key)) { throw "Duplicate final fact '$key'." }
        if ($value -cne $expected.Value) { $wrong.Add($key) }
    }
    $missing = @($Facts.PSObject.Properties.Name | Where-Object { -not $seen.Contains($_) })
    if ($wrong.Count -or $missing.Count) {
        throw "Final facts disagree with the fixture or are missing. Incorrect: $($wrong -join ', '); missing: $($missing -join ', ')."
    }
    return "Verified all $($seen.Count) closing facts against the fixture."
}
