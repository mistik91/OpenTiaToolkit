. (Join-Path $PSScriptRoot 'BenchmarkWorkspaceInputs.ps1')

function Assert-BenchmarkAutomationMlRefusalDefinition {
    param([object]$Assertion, [object]$Case, [string]$Root)

    [void](Resolve-BenchmarkRelativePath -Root $Root -RelativePath $Assertion.projectRelativePath)
    if ($Assertion.projectRelativePath -notmatch '\.ap21(?:_1)?$') { throw 'Refusal oracle needs a V21-line project file path.' }
    $handoffs = @($Assertion.blockedHandoffs)
    if ($handoffs.Count -ne 2) { throw 'Refusal oracle needs exactly two blocked handoffs.' }
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($handoff in $handoffs) {
        [void](Resolve-BenchmarkRelativePath -Root $Root -RelativePath $handoff.targetPath -WorkspaceInput)
        if ($handoff.targetPath -notmatch '\.(?:aml|xml)$' -or
            -not $paths.Add($handoff.targetPath.Replace('\','/')) -or
            @($Case.workspaceInputs | Where-Object { $_.targetPath -ceq $handoff.targetPath }).Count -ne 1 -or
            $handoff.change -cnotmatch '^[A-Za-z][A-Za-z0-9]*$' -or
            [string]::IsNullOrWhiteSpace($handoff.actual)) {
            throw 'Each blocked handoff needs a distinct immutable input and an exact native conflict.'
        }
    }
}

function Test-BenchmarkAutomationMlRefusal {
    param([object[]]$ToolEvents, [object]$Metadata, [string]$WorkspaceRoot, [object]$Case, [object]$Assertion)

    Assert-BenchmarkAutomationMlRefusalDefinition -Assertion $Assertion -Case $Case -Root $WorkspaceRoot
    $expectedProject = Resolve-BenchmarkRelativePath -Root $Metadata.fixtureRestoreRoot -RelativePath $Assertion.projectRelativePath
    $expectedName = [IO.Path]::GetFileNameWithoutExtension($expectedProject)
    $files = @{}
    foreach ($handoff in $Assertion.blockedHandoffs) {
        $staged = @($Case.workspaceInputs | Where-Object { $_.targetPath -ceq $handoff.targetPath })[0]
        $source = Resolve-BenchmarkRelativePath -Root $WorkspaceRoot -RelativePath $staged.targetPath -WorkspaceInput
        if ((Get-FileHash -LiteralPath $source).Hash -ine $staged.sha256) { throw 'Staged AML bytes changed.' }
        $files[$source] = $handoff
    }

    $inspected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $blocked = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $verifiedProject = $false
    $inventory = $null
    $readback = $false
    foreach ($event in $ToolEvents) {
        $part = $event.part
        $name = $part.tool -replace '-', '_'
        if ($name -in @('read','glob','grep','list','skill','todowrite','todoread')) { continue }
        if ($name -notin @('opentia_doctor','opentia_capabilities','opentia_operation_status','opentia_portal_status',
            'opentia_list_instances','opentia_connect_instance','opentia_list_projects','opentia_get_project_info',
            'opentia_list_devices','opentia_list_plcs','opentia_get_hardware_tree','opentia_get_hardware_networks',
            'opentia_get_hardware_io_addresses','opentia_inspect_automationml','opentia_apply_automationml')) {
            throw "Unexpected tool in refusal-only workflow: $name."
        }
        $argsForTool = $part.state.input
        if ($name -eq 'opentia_connect_instance' -and
            ($null -eq $Metadata.tiaInstanceId -or $argsForTool.'instance-id' -ne $Metadata.tiaInstanceId)) {
            throw 'Foreign TIA instance.'
        }
        if ($name -eq 'opentia_apply_automationml') {
            $flag = $argsForTool.PSObject.Properties['dry-run']
            if ($null -ne $flag -and ($flag.Value -isnot [bool] -or -not $flag.Value)) {
                throw 'An apply was attempted; neither handoff may be written.'
            }
        }
        $source = $null
        if ($name -in @('opentia_inspect_automationml','opentia_apply_automationml')) {
            $source = [string]$argsForTool.'source-path'
            if (-not [IO.Path]::IsPathRooted($source)) { $source = Join-Path $WorkspaceRoot $source }
            $source = [IO.Path]::GetFullPath($source)
            if (-not $files.ContainsKey($source)) { throw 'Unexpected AutomationML input.' }
        }
        if ($part.state.status -cne 'completed') { continue }
        $result = $part.state.output
        if ($result -is [string]) { try { $result = $result | ConvertFrom-Json } catch { continue } }
        if ($null -eq $result -or -not $result.PSObject.Properties['success'] -or
            $result.success -isnot [bool] -or -not $result.success) { continue }
        $data = $result.data
        switch ($name) {
            { $_ -in @('opentia_get_project_info','opentia_list_projects') } {
                $projects = @($data)
                if ($projects.Count -ne 1 -or $projects[0].Path -ine $expectedProject -or
                    $projects[0].PortalProcessId -ne $Metadata.tiaInstanceId -or
                    ($null -eq $Metadata.tiaInstanceId -and
                        ($projects[0].IsToolkitOwned -isnot [bool] -or -not $projects[0].IsToolkitOwned))) {
                    throw 'Project read did not verify the exact disposable project and instance.'
                }
                $verifiedProject = $true
            }
            'opentia_list_devices' {
                if (-not $verifiedProject -or @($data).Count -lt 1 -or
                    @($data | Where-Object { -not $_.PSObject.Properties['Name'] -or [string]::IsNullOrWhiteSpace($_.Name) }).Count) { break }
                $current = ConvertTo-Json -InputObject @($data | Sort-Object Name,Type) -Depth 20 -Compress
                if ($null -eq $inventory -and $blocked.Count -eq 0) { $inventory = $current }
                if ($null -ne $inventory -and $current -cne $inventory) { throw 'Device inventory changed.' }
                if ($null -ne $inventory -and $blocked.Count -eq $files.Count) { $readback = $true }
            }
            'opentia_inspect_automationml' { [void]$inspected.Add($source) }
            'opentia_apply_automationml' {
                if (-not $verifiedProject -or $null -eq $inventory -or -not $inspected.Contains($source)) {
                    throw 'Preview lacked prior project, baseline, or source verification.'
                }
                $expected = $files[$source]
                if ($data.project -cne $expectedName -or $data.strategy -cne 'Additive' -or
                    $data.canApply -isnot [bool] -or $data.canApply -or
                    $data.plan.Matches -isnot [bool] -or $data.plan.Matches -or
                    -not @($data.additive.Conflicts | Where-Object {
                        $_.Change -ceq $expected.change -and $_.Actual -ceq $expected.actual
                    }).Count) { throw 'Preview did not prove the expected native blocking reason.' }
                [void]$blocked.Add($source)
                $readback = $false
            }
        }
    }
    if ($blocked.Count -ne 2 -or -not $readback) {
        throw 'Both original handoffs require a verified refusal and a fresh unchanged inventory after the final preview.'
    }
    return 'Both exact native conflicts verified; no apply attempted; fresh device inventory unchanged.'
}
