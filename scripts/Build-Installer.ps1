[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$OutputRoot = '.\artifacts\installer',
    [string]$InstallScript = '.\installer\OpenTiaToolkit.iss',
    [string]$Version,
    [switch]$SkipBuild,
    [switch]$IncludeNativeV211,
    [switch]$SkipSkillSyncCheck,
    [switch]$StageOnly,
    [string]$SigningCertificateThumbprint = $env:OPEN_TIA_SIGNING_CERT_THUMBPRINT,
    [switch]$RequireSigning,
    [string]$InnoCompilerPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Resolve-RepoPath {
    param([string]$Path)

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return $Path
    }

    return Join-Path $repoRoot $Path
}

function Copy-Directory {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Source,

        [Parameter(Mandatory = $true)]
        [string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw "Required directory was not found: $Source"
    }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Copy-Item -Path (Join-Path $Source '*') -Destination $Destination -Recurse -Force
}

function Copy-RequiredFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Source,

        [Parameter(Mandatory = $true)]
        [string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Leaf)) {
        throw "Required file was not found: $Source"
    }

    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Destination) | Out-Null
    Copy-Item -LiteralPath $Source -Destination $Destination -Force
}

function Copy-BuildOutput {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Source,

        [Parameter(Mandatory = $true)]
        [string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw "Required build output directory was not found: $Source"
    }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    $sourceRoot = [System.IO.Path]::GetFullPath($Source).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)

    Get-ChildItem -LiteralPath $Source -Recurse -File |
        Where-Object { $_.Name -notlike 'Siemens.*' } |
        ForEach-Object {
            $relativePath = $_.FullName.Substring($sourceRoot.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
            $targetPath = Join-Path $Destination $relativePath
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $targetPath) | Out-Null
            Copy-Item -LiteralPath $_.FullName -Destination $targetPath -Force
        }
}

function Assert-ProductVersion {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ExecutablePath,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedVersion
    )

    $versionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($ExecutablePath)
    $productVersion = $versionInfo.ProductVersion
    $expectedPattern = '^' + [Regex]::Escape($ExpectedVersion) + '(?:[+-].*)?$'
    if ([string]::IsNullOrWhiteSpace($productVersion) -or $productVersion -notmatch $expectedPattern) {
        throw "Release binary version mismatch for '$ExecutablePath'. Expected '$ExpectedVersion', found '$productVersion'. Run a clean Release rebuild before packaging."
    }
}

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$repoRoot = $repoRoot.Path
$resolvedOutputRoot = Resolve-RepoPath -Path $OutputRoot
$stageRoot = Join-Path $resolvedOutputRoot 'stage'
$mcpProject = Join-Path $repoRoot 'src\OpenTiaToolkit.MCP\OpenTiaToolkit.MCP.csproj'
$cliProject = Join-Path $repoRoot 'src\OpenTiaToolkit.CLI\OpenTiaToolkit.CLI.csproj'
$workerProject = Join-Path $repoRoot 'src\OpenTiaToolkit.Worker.V21\OpenTiaToolkit.Worker.V21.csproj'
$mcpBin = Join-Path $repoRoot "src\OpenTiaToolkit.MCP\bin\$Configuration\net48"
$cliBin = Join-Path $repoRoot "src\OpenTiaToolkit.CLI\bin\$Configuration\net48"
$workerBin = Join-Path $repoRoot "src\OpenTiaToolkit.Worker.V21\bin\$Configuration\net48"
$nativeArtifacts = Join-Path $repoRoot 'artifacts\native-worker'
$nativeBin = Join-Path $nativeArtifacts ('bin\OpenTiaToolkit.Worker.V21\' + $Configuration.ToLowerInvariant())

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$props = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props')
    $Version = $props.Project.PropertyGroup.Version
}

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\Test-AgentPlugin.ps1') `
    -PluginRoot (Join-Path $repoRoot 'plugins\opentia-toolkit-agent-plugin') `
    -ExpectedVersion $Version `
    -TestLauncher
if ($LASTEXITCODE -ne 0) {
    throw "Agent Plugins 1.0 contract validation failed with exit code $LASTEXITCODE."
}

if (-not $SkipSkillSyncCheck) {
    & powershell -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\Sync-PluginSkills.ps1') -CheckOnly
}

if (-not $SkipBuild) {
    dotnet build $mcpProject -c $Configuration
    dotnet build $cliProject -c $Configuration
    dotnet build $workerProject -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'V21 worker build failed.' }
    if ($IncludeNativeV211) {
        dotnet build $workerProject -c $Configuration --artifacts-path $nativeArtifacts -p:OpenTiaNativeV211=true -p:RestoreLockedMode=true
        if ($LASTEXITCODE -ne 0) { throw 'Native V21.1 worker build failed.' }
    }
}

$mcpExe = Join-Path $mcpBin 'OpenTiaToolkit.MCP.exe'
$cliExe = Join-Path $cliBin 'OpenTiaToolkit.CLI.exe'
$workerExe = Join-Path $workerBin 'OpenTiaToolkit.Worker.V21.exe'
if (-not (Test-Path -LiteralPath $mcpExe -PathType Leaf)) {
    throw "MCP executable was not found at '$mcpExe'. Build first or omit -SkipBuild."
}

if (-not (Test-Path -LiteralPath $cliExe -PathType Leaf)) {
    throw "CLI executable was not found at '$cliExe'. Build first or omit -SkipBuild."
}

if (-not (Test-Path -LiteralPath $workerExe -PathType Leaf)) {
    throw "V21 worker executable was not found at '$workerExe'. Build first or omit -SkipBuild."
}

Assert-ProductVersion -ExecutablePath $mcpExe -ExpectedVersion $Version
Assert-ProductVersion -ExecutablePath $cliExe -ExpectedVersion $Version
Assert-ProductVersion -ExecutablePath $workerExe -ExpectedVersion $Version
if ($IncludeNativeV211) {
    $nativeExe = Join-Path $nativeBin 'OpenTiaToolkit.Worker.V211.exe'
    if (-not (Test-Path -LiteralPath $nativeExe -PathType Leaf)) {
        throw "The native V21.1 worker was not found at '$nativeExe'. Build it first or omit -SkipBuild."
    }
    Assert-ProductVersion -ExecutablePath $nativeExe -ExpectedVersion $Version
}

if (Test-Path -LiteralPath $stageRoot) {
    Remove-Item -LiteralPath $stageRoot -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null
$mcpStageRoot = Join-Path $stageRoot 'mcp'
$cliStageRoot = Join-Path $stageRoot 'cli'
$workerStageRoot = Join-Path $stageRoot 'worker-v21'
Copy-BuildOutput -Source $mcpBin -Destination $mcpStageRoot
Copy-BuildOutput -Source $cliBin -Destination $cliStageRoot
Copy-BuildOutput -Source $workerBin -Destination $workerStageRoot
if ($IncludeNativeV211) {
    Copy-BuildOutput -Source $nativeBin -Destination (Join-Path $stageRoot 'worker-v211')
}

Copy-Directory -Source (Join-Path $repoRoot 'plugins') -Destination (Join-Path $stageRoot 'plugins')
Copy-Directory -Source (Join-Path $repoRoot 'skills') -Destination (Join-Path $stageRoot 'skills')
Copy-Directory -Source (Join-Path $repoRoot 'docs') -Destination (Join-Path $stageRoot 'docs')
Copy-Directory -Source (Join-Path $repoRoot 'schemas') -Destination (Join-Path $stageRoot 'schemas')
Copy-Directory -Source (Join-Path $repoRoot 'compatibility') -Destination (Join-Path $stageRoot 'compatibility')
Copy-Directory -Source (Join-Path $repoRoot 'examples') -Destination (Join-Path $stageRoot 'examples')

Copy-RequiredFile -Source (Join-Path $repoRoot 'scripts\Register-OpennessAllowList.ps1') -Destination (Join-Path $stageRoot 'scripts\Register-OpennessAllowList.ps1')
Copy-RequiredFile -Source (Join-Path $repoRoot 'README.md') -Destination (Join-Path $stageRoot 'README.md')
Copy-RequiredFile -Source (Join-Path $repoRoot 'LICENSE') -Destination (Join-Path $stageRoot 'LICENSE')
Copy-RequiredFile -Source (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Destination (Join-Path $stageRoot 'THIRD_PARTY_NOTICES.md')
Copy-RequiredFile -Source (Join-Path $repoRoot 'SECURITY.md') -Destination (Join-Path $stageRoot 'SECURITY.md')

$stagedPluginRoot = Join-Path $stageRoot 'plugins\opentia-toolkit-agent-plugin'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\Test-AgentPlugin.ps1') `
    -PluginRoot $stagedPluginRoot `
    -ExpectedVersion $Version
if ($LASTEXITCODE -ne 0) {
    throw "Staged Agent Plugins 1.0 contract validation failed with exit code $LASTEXITCODE."
}

$savedMcpOverride = $env:OPEN_TIA_MCP_EXE
$env:OPEN_TIA_MCP_EXE = $null
try {
    $stagedLauncher = Join-Path $stagedPluginRoot 'scripts\run-opentia-mcp.ps1'
    $resolvedStagedMcp = & powershell -NoProfile -ExecutionPolicy Bypass -File $stagedLauncher -ResolveOnly
    if ($LASTEXITCODE -ne 0) {
        throw "Staged portable MCP launcher resolution failed with exit code $LASTEXITCODE."
    }

    if ([System.IO.Path]::GetFullPath($resolvedStagedMcp) -ne [System.IO.Path]::GetFullPath($mcpStageRoot + '\OpenTiaToolkit.MCP.exe')) {
        throw "Staged portable MCP launcher resolved '$resolvedStagedMcp' instead of the staged MCP payload."
    }
} finally {
    $env:OPEN_TIA_MCP_EXE = $savedMcpOverride
}

$manifest = [ordered]@{
    Name = 'OpenTiaToolkit'
    Version = $Version
    Configuration = $Configuration
    InstallDirectory = 'C:\Program Files\OpenTiaToolkit'
    McpExecutable = 'C:\Program Files\OpenTiaToolkit\mcp\OpenTiaToolkit.MCP.exe'
    CliExecutable = 'C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe'
    V21WorkerExecutable = 'C:\Program Files\OpenTiaToolkit\worker-v21\OpenTiaToolkit.Worker.V21.exe'
    WorkerPackages = @(
        [ordered]@{
            WorkerId = 'opentia-worker-v21'
            TiaVersions = @('V21')
            Executable = 'C:\Program Files\OpenTiaToolkit\worker-v21\OpenTiaToolkit.Worker.V21.exe'
            Manifest = 'C:\Program Files\OpenTiaToolkit\worker-v21\worker-manifest.json'
        }
    )
    PluginDirectory = 'C:\Program Files\OpenTiaToolkit\plugins'
    SkillDirectory = 'C:\Program Files\OpenTiaToolkit\skills'
    SchemaDirectory = 'C:\Program Files\OpenTiaToolkit\schemas'
    CompatibilityDirectory = 'C:\Program Files\OpenTiaToolkit\compatibility'
    ExampleDirectory = 'C:\Program Files\OpenTiaToolkit\examples'
}

if ($IncludeNativeV211) {
    $manifest.WorkerPackages += [ordered]@{
        WorkerId = 'opentia-worker-v211'
        TiaVersions = @('V21.1')
        Executable = 'C:\Program Files\OpenTiaToolkit\worker-v211\OpenTiaToolkit.Worker.V211.exe'
        Manifest = 'C:\Program Files\OpenTiaToolkit\worker-v211\worker-manifest.json'
    }
}

$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $stageRoot 'install-manifest.json') -Encoding UTF8

$supplyChainArguments = @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $repoRoot 'scripts\Generate-ReleaseArtifacts.ps1'),
    '-InputRoot', $stageRoot,
    '-OutputRoot', (Join-Path $stageRoot 'release-metadata'),
    '-SolutionPath', (Join-Path $repoRoot 'OpenTiaToolkit.sln'),
    '-SignBinaries'
)
if (-not [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) { $supplyChainArguments += @('-SigningCertificateThumbprint', $SigningCertificateThumbprint) }
if ($RequireSigning) { $supplyChainArguments += '-RequireSigning' }
& powershell @supplyChainArguments
if ($LASTEXITCODE -ne 0) { throw "Release metadata/signing generation failed with exit code $LASTEXITCODE." }

$stagedMcpExe = Join-Path $mcpStageRoot 'OpenTiaToolkit.MCP.exe'
$stagedCliExe = Join-Path $cliStageRoot 'OpenTiaToolkit.CLI.exe'
$stagedWorkerExe = Join-Path $workerStageRoot 'OpenTiaToolkit.Worker.V21.exe'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\Test-McpStdio.ps1') `
    -ExecutablePath $stagedMcpExe `
    -CommandCatalogExecutablePath $stagedCliExe `
    -WorkerExecutablePath $stagedWorkerExe
if ($LASTEXITCODE -ne 0) {
    throw "Staged MCP stable-SDK and stdio compatibility smoke failed with exit code $LASTEXITCODE."
}

foreach ($pluginName in @('opentia-toolkit-agent-plugin', 'opentia-toolkit', 'opentia-toolkit-claude-code')) {
    $pluginConfigName = if ($pluginName -eq 'opentia-toolkit-agent-plugin') { 'mcp.json' } else { '.mcp.json' }
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\Test-McpStdio.ps1') `
        -ExecutablePath $stagedMcpExe -CommandCatalogExecutablePath $stagedCliExe `
        -PluginMcpConfigPath (Join-Path $stageRoot "plugins\$pluginName\$pluginConfigName") `
        -DiscoverWorkerFromLayout
    if ($LASTEXITCODE -ne 0) { throw "Staged $pluginName launcher transport/discovery smoke failed with exit code $LASTEXITCODE." }
}

if ($StageOnly) {
    [pscustomobject]@{
        StageRoot = $stageRoot
        Version = $Version
        Installer = $null
    }
    return
}

if ([string]::IsNullOrWhiteSpace($InnoCompilerPath)) {
    $command = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($command) {
        $InnoCompilerPath = $command.Source
    }
    else {
        $defaultInnoPaths = @(
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        )

        foreach ($defaultInno in $defaultInnoPaths) {
            if (Test-Path -LiteralPath $defaultInno -PathType Leaf) {
                $InnoCompilerPath = $defaultInno
                break
            }
        }
    }
}

if ([string]::IsNullOrWhiteSpace($InnoCompilerPath) -or -not (Test-Path -LiteralPath $InnoCompilerPath -PathType Leaf)) {
    throw "Inno Setup compiler was not found. Install Inno Setup 6, pass -InnoCompilerPath, or run with -StageOnly to validate the staged payload."
}

$resolvedInstallScript = Resolve-RepoPath -Path $InstallScript
if (-not (Test-Path -LiteralPath $resolvedInstallScript -PathType Leaf)) {
    throw "Installer script was not found: $resolvedInstallScript"
}

$savedInstallerVersion = $env:OPEN_TIA_INSTALLER_VERSION
$env:OPEN_TIA_INSTALLER_VERSION = $Version
try {
    & $InnoCompilerPath "/DStageDir=$stageRoot" "/O$resolvedOutputRoot" $resolvedInstallScript
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with exit code $LASTEXITCODE." }
}
finally {
    $env:OPEN_TIA_INSTALLER_VERSION = $savedInstallerVersion
}

$installerPath = Join-Path $resolvedOutputRoot "OpenTiaToolkit-$Version-Setup.exe"
if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Expected installer was not produced: $installerPath"
}

if (-not [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    $certificate = Get-Item -LiteralPath ("Cert:\CurrentUser\My\" + $SigningCertificateThumbprint) -ErrorAction SilentlyContinue
    if (-not $certificate) { $certificate = Get-Item -LiteralPath ("Cert:\LocalMachine\My\" + $SigningCertificateThumbprint) -ErrorAction SilentlyContinue }
    if (-not $certificate) { throw "Signing certificate '$SigningCertificateThumbprint' was not found for the installer." }
    $signature = Set-AuthenticodeSignature -LiteralPath $installerPath -Certificate $certificate -HashAlgorithm SHA256
    if ($signature.Status -ne 'Valid') { throw "Failed to sign installer: $($signature.StatusMessage)" }
}
elseif ($RequireSigning) {
    throw 'Installer signing is required but no signing certificate thumbprint was supplied.'
}

$releaseMetadataRoot = Join-Path $resolvedOutputRoot 'release-metadata'
New-Item -ItemType Directory -Force -Path $releaseMetadataRoot | Out-Null
$installerHash = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash.ToLowerInvariant()
"$installerHash  $([System.IO.Path]::GetFileName($installerPath))" | Set-Content -LiteralPath (Join-Path $releaseMetadataRoot 'INSTALLER-SHA256SUMS.txt') -Encoding UTF8
Copy-Item -Path (Join-Path $stageRoot 'release-metadata\*') -Destination $releaseMetadataRoot -Force

$unsignedNoticePath = Join-Path $releaseMetadataRoot 'UNSIGNED-NOTICE.txt'
if ([string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    @"
OpenTiaToolkit $Version is an unsigned preview release.

The installer and product binaries do not carry an Authenticode signature. Windows may display an unknown-publisher or SmartScreen warning.

Installer: $([System.IO.Path]::GetFileName($installerPath))
SHA-256: $installerHash

Verify this hash against INSTALLER-SHA256SUMS.txt from the same GitHub release before running the installer.
"@ | Set-Content -LiteralPath $unsignedNoticePath -Encoding UTF8
}
elseif (Test-Path -LiteralPath $unsignedNoticePath) {
    Remove-Item -LiteralPath $unsignedNoticePath -Force
}

[pscustomobject]@{
    StageRoot = $stageRoot
    Version = $Version
    Installer = $installerPath
}
