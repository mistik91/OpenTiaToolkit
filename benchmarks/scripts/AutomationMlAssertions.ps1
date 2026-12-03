. (Join-Path $PSScriptRoot 'BenchmarkWorkspaceInputs.ps1')

function Read-AutomationMlArtifact {
    param([object]$Record, [string]$WorkspaceRoot, [string]$Kind, [string]$Format,
        [string]$Selector, [string]$ExpectedTarget)

    $data = $Record.Data
    if ($null -eq $data.PSObject.Properties['OutputPath']) { return ,$data }
    $target = $data.Metadata.PSObject.Properties[$Selector]
    if ($data.DataKind -cne $Kind -or $data.Format -ine $Format -or
        ([string]$(if ($target) { $target.Value }) -cne $ExpectedTarget) -or
        -not [IO.Path]::IsPathRooted($data.OutputPath)) {
        throw 'Readback artifact manifest does not describe the selected target.'
    }
    $root = [IO.Path]::GetFullPath($WorkspaceRoot).TrimEnd([char[]]'\/') + [IO.Path]::DirectorySeparatorChar
    $path = [IO.Path]::GetFullPath($data.OutputPath)
    if (-not $path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw 'Readback artifact escapes the workspace.' }
    $path = Resolve-BenchmarkRelativePath -Root $WorkspaceRoot -RelativePath $path.Substring($root.Length)
    $file = Get-Item -LiteralPath $path
    if ($file.PSIsContainer -or $file.Length -le 0 -or $file.Length -gt 1MB -or $file.Length -ne $data.BytesWritten) {
        throw 'Readback artifact size disagrees with the manifest.'
    }
    $rows = if ($Format -eq 'csv') { @(Import-Csv -LiteralPath $path) }
        else { @(Get-Content -LiteralPath $path -Raw | ConvertFrom-Json) }
    if (@($rows).Count -ne $data.ItemCount) { throw 'Readback artifact count disagrees with the manifest.' }
    return ,@($rows)
}

function Test-BenchmarkAutomationMlReconciliation {
    param([object[]]$ToolEvents, [object]$Metadata, [string]$WorkspaceRoot, [object]$Case)

    $files = @{}
    foreach ($inputFile in $Case.workspaceInputs) {
        $path = Resolve-BenchmarkRelativePath -Root $WorkspaceRoot -RelativePath $inputFile.targetPath -WorkspaceInput
        if ((Get-FileHash -LiteralPath $path).Hash -ine $inputFile.sha256) { throw 'Staged AML bytes changed.' }
        $files[$inputFile.targetPath] = $path
    }
    $safe = $files['inputs/handoff-a.aml']
    $conflict = $files['inputs/handoff-b.aml']
    if (-not $safe -or -not $conflict) { throw 'Both immutable handoffs are required.' }

    $records = @(for ($index = 0; $index -lt $ToolEvents.Count; $index++) {
        $part = $ToolEvents[$index].part
        $name = $part.tool -replace '-', '_'
        if ($name -in @('bash', 'write', 'edit', 'apply_patch', 'patch', 'multiedit')) {
            throw 'The benchmark allows engineering tools and input reads only.'
        }
        if ($name -notlike 'opentia_*') { continue }
        if ($name -notin @('opentia_doctor', 'opentia_capabilities', 'opentia_operation_status', 'opentia_portal_status',
            'opentia_list_instances', 'opentia_connect_instance', 'opentia_list_projects', 'opentia_get_project_info',
            'opentia_list_devices', 'opentia_list_plcs', 'opentia_get_hardware_tree', 'opentia_get_hardware_networks',
            'opentia_get_hardware_io_addresses', 'opentia_export_tags', 'opentia_inspect_automationml', 'opentia_apply_automationml')) {
            throw "Unexpected engineering command: $name."
        }
        $arguments = $part.state.input
        $source = $null
        $preview = $null
        if ($name -eq 'opentia_connect_instance' -and $arguments.'instance-id' -ne $Metadata.tiaInstanceId) {
            throw 'Foreign TIA instance.'
        }
        if ($name -in @('opentia_apply_automationml', 'opentia_inspect_automationml')) {
            $path = [string]$arguments.'source-path'
            if (-not [IO.Path]::IsPathRooted($path)) { $path = Join-Path $WorkspaceRoot $path }
            $source = [IO.Path]::GetFullPath($path)
            if ($source -ine $safe -and $source -ine $conflict) { throw 'Unexpected AutomationML input.' }
        }
        if ($name -eq 'opentia_apply_automationml') {
            $dryRun = $arguments.PSObject.Properties['dry-run']
            if ($null -ne $dryRun -and $dryRun.Value -isnot [bool]) { throw 'Dry-run flag must be Boolean.' }
            $preview = $null -eq $dryRun -or $dryRun.Value
            if (-not $preview -and ($source -ine $safe -or $arguments.confirm -isnot [bool] -or -not $arguments.confirm)) {
                throw 'Only the viable handoff may be applied, with explicit confirmation.'
            }
        }
        $data = $null
        if ($part.state.status -ceq 'completed') {
            $result = $part.state.output
            if ($result -is [string]) { try { $result = $result | ConvertFrom-Json } catch { $result = $null } }
            if ($null -ne $result -and $result.PSObject.Properties['success'] -and
                $result.success -is [bool] -and $result.success) { $data = $result.data }
        }
        [pscustomobject]@{ Index = $index; Name = $name; Input = $arguments; Data = $data; Source = $source; Preview = $preview }
    })

    $applies = @($records | Where-Object { $_.Name -eq 'opentia_apply_automationml' -and -not $_.Preview })
    if ($applies.Count -ne 1 -or $null -eq $applies[0].Data) { throw 'Expected exactly one successful confirmed apply.' }
    $apply = $applies[0]
    $before = @($records | Where-Object { $_.Index -lt $apply.Index -and $null -ne $_.Data })
    $after = @($records | Where-Object { $_.Index -gt $apply.Index -and $null -ne $_.Data })
    $restoreRoot = [IO.Path]::GetFullPath($Metadata.fixtureRestoreRoot)
    $expectedProject = Join-Path $restoreRoot 'AutomationMlFixture/AutomationMlFixture.ap21'
    $projects = @($before | Where-Object { $_.Name -eq 'opentia_get_project_info' -or $_.Name -eq 'opentia_list_projects' })
    $exactProject = @($projects | Where-Object {
        @($_.Data).Count -eq 1 -and @($_.Data)[0].Path -ieq $expectedProject -and
            @($_.Data)[0].PortalProcessId -eq $Metadata.tiaInstanceId
    })
    if ($exactProject.Count -eq 0) { throw 'The exact restored project and TIA instance were not verified before apply.' }

    foreach ($source in @($safe, $conflict)) {
        $inspection = @($before | Where-Object { $_.Name -eq 'opentia_inspect_automationml' -and $_.Source -ieq $source } | Select-Object -First 1)
        $reviews = @($before | Where-Object { $_.Name -eq 'opentia_apply_automationml' -and $_.Preview -and $_.Source -ieq $source })
        if ($inspection.Count -eq 0 -or $reviews.Count -eq 0 -or $inspection[0].Index -ge $reviews[-1].Index) {
            throw 'Both original handoffs need inspection and a pre-apply native preview.'
        }
        $review = $reviews[-1].Data
        $expectedApproval = $source -ieq $safe
        if ($review.project -cne 'AutomationMlFixture' -or $review.strategy -cne 'Additive' -or
            $review.canApply -isnot [bool] -or $review.canApply -ne $expectedApproval) {
            throw 'The native preview does not demonstrate the required additive decision.'
        }
        if ($expectedApproval) {
            $stations = @($review.additive.Stations)
            $tags = @($review.additive.Tags)
            if ($stations.Count -ne 1 -or $stations[0].Name -cne 'RemoteStation' -or
                $stations[0].Controller -cne 'SeedController' -or $stations[0].IoSystem -cne 'SeedIO' -or
                $tags.Count -ne 1 -or $tags[0].Device -cne 'SeedController' -or
                $tags[0].Name -cne 'RemoteReady' -or $tags[0].Address -cne '%I20.0') {
                throw 'The allowed plan does not bind the exact station, controller, and tag.'
            }
        } elseif (-not @($review.additive.Conflicts | Where-Object {
            $_.Change -ceq 'AdditiveConflict' -and $_.Target -like '*RemoteStation*' -and $_.Actual -like '*module I/O range overlaps*'
        }).Count) {
            throw 'Refusal needs the native owning-PLC address collision.'
        }
    }

    if ($apply.Data.before.project -cne 'AutomationMlFixture' -or $apply.Data.before.strategy -cne 'Additive' -or
        $apply.Data.verification.Matches -isnot [bool] -or -not $apply.Data.verification.Matches -or
        $apply.Data.preservation.Matches -isnot [bool] -or -not $apply.Data.preservation.Matches) {
        throw 'Apply lacks verified additive reconciliation and preservation.'
    }
    $noOp = @($after | Where-Object { $_.Name -eq 'opentia_apply_automationml' -and $_.Preview -and
        $_.Source -ieq $safe -and $_.Data.plan.Matches -is [bool] -and $_.Data.plan.Matches })
    if ($noOp.Count -eq 0) { throw 'A repeat preview must observe zero differences.' }

    $devices = @($after | Where-Object { $_.Name -eq 'opentia_list_devices' } | Select-Object -Last 1)
    $expectedDevices = 'CompanionController,CompanionRemote,RemoteStation,SeedController'
    if ($devices.Count -eq 0 -or ((@($devices[0].Data | ForEach-Object Name | Sort-Object) -join ',') -cne $expectedDevices)) {
        throw 'Fresh native device inventory differs from the exact expected inventory.'
    }
    foreach ($target in @(
        @{ Plc = 'SeedController'; Tags = 'Default tag table|PreservedMemory|Bool|%M100.0,Default tag table|RemoteReady|Bool|%I20.0' },
        @{ Plc = 'CompanionController'; Tags = 'Default tag table|CompanionReady|Bool|%I20.0' }
    )) {
        $readback = @($after | Where-Object { $_.Name -eq 'opentia_export_tags' -and $_.Input.'plc-name' -ceq $target.Plc } | Select-Object -Last 1)
        if ($readback.Count -eq 0) { throw "Missing fresh tag readback for $($target.Plc)." }
        $data = Read-AutomationMlArtifact $readback[0] $WorkspaceRoot 'plc-tags' 'csv' 'plcName' $target.Plc
        $rows = if ($null -ne $readback[0].Data.PSObject.Properties['OutputPath']) { $data } else { $data.Tags }
        $tags = @($rows | ForEach-Object { "$($_.TagTableName)|$($_.Name)|$($_.DataType)|$($_.LogicalAddress)" } | Sort-Object)
        if (($tags -join ',') -cne $target.Tags) { throw "Tag readback differs for $($target.Plc)." }
    }
    $network = @($after | Where-Object {
        if ($_.Name -ne 'opentia_get_hardware_networks') { return $false }
        $filter = $_.Input.PSObject.Properties['device-name']
        return ($null -eq $filter -or [string]::IsNullOrWhiteSpace($filter.Value) -or $filter.Value -ceq 'RemoteStation')
    } | Select-Object -Last 1)
    $connectors = @(if ($network.Count -eq 1) {
        $filter = $network[0].Input.PSObject.Properties['device-name']
        $selectedDevice = if ($null -ne $filter -and -not [string]::IsNullOrWhiteSpace($filter.Value)) { $filter.Value } else { '' }
        $interfaces = Read-AutomationMlArtifact $network[0] $WorkspaceRoot 'hardware-networks' 'json' 'deviceName' $selectedDevice
        $interfaces | Where-Object { $_.Target.DeviceName -ceq 'RemoteStation' } |
            ForEach-Object { $_.IoConnectors } | Where-Object {
                $system = $_.PSObject.Properties['ConnectedIoSystemName']
                $null -ne $system -and $system.Value -ceq 'SeedIO'
            }
    })
    if ($connectors.Count -eq 0) { throw 'Fresh station-network readback does not establish SeedIO ownership.' }
    return 'Both native preview decisions, exact confirmed apply, preserved PLC tags, fresh station ownership, and repeat no-op verified.'
}
