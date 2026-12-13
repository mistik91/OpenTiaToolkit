param(
    [Parameter(Mandatory = $true)][ValidateSet('Gold','Old','New')][string]$Arm,
    [ValidateRange(1,100)][int]$Trial = 1,
    [Parameter(Mandatory = $true)][string]$CampaignDirectory,
    [Parameter(Mandatory = $true)][string]$Archive,
    [Parameter(Mandatory = $true)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$ArchiveSha256,
    [Parameter(Mandatory = $true)][string]$StageDirectory,
    [string]$OpenCodeExecutable,
    [ValidateSet('Discovery','Member')][string]$Case = 'Discovery'
)

$ErrorActionPreference = 'Stop'
$benchmarks = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$repo = Split-Path -Parent $benchmarks
. (Join-Path $benchmarks 'scripts/OpenCodeBenchmark.Common.ps1')
$campaign = [IO.Path]::GetFullPath($CampaignDirectory)
$directory = Join-Path $campaign $(if ($Arm -eq 'Gold') { 'gold' } else { $Arm.ToLowerInvariant() + '-' + $Trial })
if (Test-Path -LiteralPath $directory) { throw "Use a fresh checkpoint directory: $directory" }
$archivePath = (Resolve-Path -LiteralPath $Archive).Path
$stage = (Resolve-Path -LiteralPath $StageDirectory).Path
$node = (Get-Command node.exe).Source
$runner = Join-Path $PSScriptRoot 'Run-TagTrial.cjs'
$runArguments = @($directory, $archivePath, $ArchiveSha256, $stage, $Case)

if ($Arm -eq 'Gold') {
    & $node $runner 'gold' @runArguments
    exit $LASTEXITCODE
}

$gold = Get-Content -LiteralPath (Join-Path $campaign 'gold/result.json') -Raw | ConvertFrom-Json
if (-not $gold.qualified -or $gold.archiveSha256 -ne $ArchiveSha256 -or ($gold.scenario ?? 'Discovery') -ne $Case) {
    throw 'Qualify the identical fixture first.'
}
if (-not $OpenCodeExecutable) { throw 'Specify the pinned OpenCode executable.' }
$exe = (Resolve-Path -LiteralPath $OpenCodeExecutable).Path
if ((& $exe --version | Out-String).Trim() -cne '1.18.10') { throw 'Expected OpenCode 1.18.10.' }
$auth = Resolve-OpenCodeUserAuthPath
$workspace = Join-Path $directory 'workspace'
New-Item -ItemType Directory -Path $workspace | Out-Null
$plugin = Join-Path $repo 'plugins/opentia-toolkit-opencode'
$source = Join-Path $plugin '.opencode/skills'
$common = @('opentia-toolkit-workflow','basic-tia-interaction')
$target = 'hmi-unified-agent-editing'
$targetSource = Join-Path $source $target
$old = '5c3b6a13aa726d05a809bae6bc2d6a0fc0a58656'
if ($Arm -eq 'Old') {
    $treePath = "plugins/opentia-toolkit-opencode/.opencode/skills/$target"
    $prior = Join-Path $directory 'prior-skill'
    $zip = Join-Path $directory 'prior-skill.zip'
    & git -C $repo archive --format=zip "--output=$zip" $old -- $treePath
    if ($LASTEXITCODE) { throw 'Could not extract the historical shipped skill.' }
    Expand-Archive -LiteralPath $zip -DestinationPath $prior
    $targetSource = Join-Path $prior $treePath
}

[void](Copy-OpenCodeBenchmarkWorkspace -PluginRoot $plugin -Workspace $workspace -VisibleSkills $common)
$skillRoot = Join-Path $workspace '.opencode/skills'
Copy-Item -LiteralPath $targetSource -Destination $skillRoot -Recurse
$skillHashes = [ordered]@{}
foreach ($skill in @($common + $target)) {
    $authoritativeDir = if ($skill -ceq $target) { $targetSource } else { Join-Path $source $skill }
    $copies = Join-Path $skillRoot $skill
    $files = @(Get-ChildItem -LiteralPath $authoritativeDir -File -Force -Recurse | Sort-Object FullName)
    if ($files.Count -ne @(Get-ChildItem -LiteralPath $copies -File -Force -Recurse).Count) { throw "Skill file count changed: $skill" }
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($authoritativeDir.Length + 1)
        $hash = (Get-FileHash -LiteralPath $file.FullName).Hash
        if ($hash -cne (Get-FileHash -LiteralPath (Join-Path $copies $relative)).Hash) { throw "Skill file changed: $skill/$relative" }
        $skillHashes["$skill/" + $relative.Replace('\', '/')] = $hash
    }
}
$task = if ($Case -eq 'Member') { 'member-task.md' } else { 'task.md' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $task) -Destination (Join-Path $workspace 'task.md')
$utf8 = [Text.UTF8Encoding]::new($false)
$permissions = [ordered]@{'*'='deny'}
foreach ($skill in @($common + $target)) { $permissions[$skill] = 'allow' }
$config = [ordered]@{
    '$schema'='https://opencode.ai/config.json'
    mcp=@{opentia=@{type='local';command=@($node,$runner,'relay');enabled=$true;timeout=240000}}
    permission=[ordered]@{skill=$permissions;'opentia_*'='allow';read='allow';glob='allow';grep='allow';list='allow';
        bash='deny';edit='deny';task='deny';webfetch='deny';websearch='deny';question='deny';external_directory='deny';doom_loop='deny'}
}
$overrides = @{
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
foreach ($key in $overrides.Keys | Where-Object { $_ -like 'XDG_*' -or $_ -eq 'OPENCODE_TEST_HOME' }) {
    New-Item -ItemType Directory -Path $overrides[$key] | Out-Null
}
[IO.File]::WriteAllText($overrides.OPENCODE_CONFIG, ($config | ConvertTo-Json -Depth 20), $utf8)
$artifact = [ordered]@{
    arm=$Arm
    trial=$Trial
    scenario=$Case
    skillFiles=$skillHashes
    taskSha256=(Get-FileHash -LiteralPath (Join-Path $workspace 'task.md')).Hash
    toolkitSourceHead=(& git -C $repo rev-parse HEAD)
    targetSkillRevision=$(if ($Arm -eq 'Old') { $old } else { & git -C $repo rev-parse HEAD })
}
[IO.File]::WriteAllText((Join-Path $directory 'inputs.json'), ($artifact | ConvertTo-Json -Depth 10), $utf8)

$previous = @{}
$isolatedAuth = Join-Path $overrides.XDG_DATA_HOME 'opencode/auth.json'
try {
    foreach ($key in $overrides.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $overrides[$key], 'Process')
    }
    [void](New-ProviderScopedOpenCodeAuthFile -SourceAuthPath $auth -Provider 'zai-coding-plan' -DestinationPath $isolatedAuth)
    & $node $runner 'model' @runArguments $exe $Arm
    $status = $LASTEXITCODE
} finally {
    Remove-BenchmarkSecretFile -Path $isolatedAuth
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process') }
}
exit $status
