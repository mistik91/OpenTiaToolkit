param(
    [Parameter(Mandatory = $true)][ValidateSet('Gold','Model')][string]$Mode,
    [Parameter(Mandatory = $true)][string]$CampaignDirectory,
    [Parameter(Mandatory = $true)][string]$Archive,
    [Parameter(Mandatory = $true)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$ArchiveSha256,
    [Parameter(Mandatory = $true)][string]$StageDirectory,
    [string]$OpenCodeExecutable
)

$ErrorActionPreference = 'Stop'
$benchmarks = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
. (Join-Path $benchmarks 'scripts/OpenCodeBenchmark.Common.ps1')
$directory = Join-Path ([IO.Path]::GetFullPath($CampaignDirectory)) $Mode.ToLowerInvariant()
if (Test-Path -LiteralPath $directory) { throw "Use a fresh checkpoint directory: $directory" }
$archivePath = (Resolve-Path -LiteralPath $Archive).Path
$stagePath = (Resolve-Path -LiteralPath $StageDirectory).Path
$node = (Get-Command node.exe).Source
$runner = Join-Path $PSScriptRoot 'Run-RecipeTrial.cjs'
$isolatedAuth = $null
$arguments = @($runner, $Mode.ToLowerInvariant(), $directory, $archivePath, $ArchiveSha256, $stagePath)

if ($Mode -eq 'Model') {
    if (-not $OpenCodeExecutable) { throw 'Specify the pinned OpenCode executable for a model trial.' }
    $exe = (Resolve-Path -LiteralPath $OpenCodeExecutable).Path
    $version = (& $exe --version | Out-String).Trim()
    if ($version -cne '1.18.10') { throw "Expected OpenCode 1.18.10, got $version." }
    $arguments += $exe
    $goldPath = Join-Path $CampaignDirectory 'gold/result.json'
    $gold = Get-Content -LiteralPath $goldPath -Raw | ConvertFrom-Json
    if (-not $gold.passed -or $gold.archiveSha256 -ne $ArchiveSha256) { throw 'The identical fixture must pass native qualification first.' }
    $auth = Resolve-OpenCodeUserAuthPath
    $workspace = Join-Path $directory 'workspace'
    New-Item -ItemType Directory -Path $workspace | Out-Null
    $skills = @('opentia-toolkit-workflow','basic-tia-interaction','hmi-unified-agent-editing')
    $plugin = (Resolve-Path -LiteralPath (Join-Path $benchmarks '../plugins/opentia-toolkit-opencode')).Path
    [void](Copy-OpenCodeBenchmarkWorkspace -PluginRoot $plugin -Workspace $workspace -VisibleSkills $skills)
    $sourceSkills = Join-Path $plugin '.opencode/skills'
    $workspaceSkills = Join-Path $workspace '.opencode/skills'
    $skillFiles = [ordered]@{}
    foreach ($skill in $skills) {
        $source = Join-Path $sourceSkills $skill
        $dest = Join-Path $workspaceSkills $skill
        $sourceFiles = @(Get-ChildItem -LiteralPath $source -Force -File -Recurse | Sort-Object FullName)
        if (@(Get-ChildItem -LiteralPath $dest -Force -File -Recurse).Count -ne $sourceFiles.Count) {
            throw "Skill file counts differ: $skill"
        }
        foreach ($file in $sourceFiles) {
            $relative = $file.FullName.Substring($sourceSkills.Length + 1)
            $hash = (Get-FileHash -LiteralPath $file.FullName).Hash
            if ($hash -cne (Get-FileHash -LiteralPath (Join-Path $workspaceSkills $relative)).Hash) {
                throw "Shipped skill drift: $relative"
            }
            $skillFiles[$relative.Replace('\', '/')] = $hash
        }
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'task.md') -Destination $workspace
    $utf8 = [Text.UTF8Encoding]::new($false)
    $skillPermissions = [ordered]@{'*'='deny'}
    foreach ($skill in $skills) { $skillPermissions[$skill] = 'allow' }
    $config = [ordered]@{
        '$schema'='https://opencode.ai/config.json'
        mcp=@{opentia=@{type='local';command=@($node,(Join-Path $PSScriptRoot 'RecipeRelay.cjs'));enabled=$true;timeout=600000}}
        permission=[ordered]@{skill=$skillPermissions;'opentia_*'='allow';read='allow';glob='allow';grep='allow';list='allow';
            bash='deny';edit='deny';task='deny';webfetch='deny';websearch='deny';question='deny';external_directory='deny';doom_loop='deny'}
    }
    # Apply isolation only for the child processes; restore the caller's environment afterward.
    $envOverrides = @{
        OPENCODE_CONFIG=(Join-Path $workspace 'opencode.json')
        OPENCODE_CONFIG_DIR=(Join-Path $workspace '.opencode')
        OPENCODE_DISABLE_CLAUDE_CODE='1'
        OPENCODE_DISABLE_DEFAULT_PLUGINS='true'
        OPENCODE_TEST_HOME=(Join-Path $directory 'client-home')
        XDG_CONFIG_HOME=(Join-Path $directory 'xdg-config')
        XDG_DATA_HOME=(Join-Path $directory 'xdg-data')
        XDG_CACHE_HOME=(Join-Path $directory 'xdg-cache')
        XDG_STATE_HOME=(Join-Path $directory 'xdg-state')
    }
    foreach ($key in $envOverrides.Keys | Where-Object { $_ -like 'XDG_*' -or $_ -eq 'OPENCODE_TEST_HOME' }) {
        New-Item -ItemType Directory -Path $envOverrides[$key] | Out-Null
    }
    [IO.File]::WriteAllText($envOverrides.OPENCODE_CONFIG, ($config | ConvertTo-Json -Depth 20), $utf8)
    [IO.File]::WriteAllText((Join-Path $directory 'skill-files.json'), ($skillFiles | ConvertTo-Json), $utf8)
    $isolatedAuth = Join-Path $envOverrides.XDG_DATA_HOME 'opencode/auth.json'
}

$prior = @{}
try {
    if ($Mode -eq 'Model') {
        foreach ($key in $envOverrides.Keys) {
            $prior[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
            [Environment]::SetEnvironmentVariable($key, $envOverrides[$key], 'Process')
        }
        [void](New-ProviderScopedOpenCodeAuthFile -SourceAuthPath $auth -Provider 'zai-coding-plan' -DestinationPath $isolatedAuth)
    }
    & $node @arguments
    $status = $LASTEXITCODE
} finally {
    if ($isolatedAuth) { Remove-BenchmarkSecretFile -Path $isolatedAuth }
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key, $prior[$key], 'Process') }
}
exit $status
