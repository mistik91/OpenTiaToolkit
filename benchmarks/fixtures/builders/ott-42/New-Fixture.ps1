param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [Parameter(Mandatory = $true)][string]$NativeWorkerDirectory,
    [switch]$Member
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$env:OPEN_TIA_PORTAL_VERSION = 'V21.1'
$env:OPEN_TIA_PORTAL_ROOT = 'C:/Program Files/Siemens/Automation/Portal V21.1'
$native = Join-Path $env:OPEN_TIA_PORTAL_ROOT 'PublicAPI/V21.1/net48'
$sdkFiles = @('Siemens.Engineering.Base.dll','Siemens.Engineering.WinCCUnified.dll','Siemens.Engineering.WinCC.dll')
if ($Member) { $sdkFiles += 'Siemens.Engineering.Step7.dll' }
$assemblies = $sdkFiles |
    ForEach-Object { Join-Path $native $_ }
[void][Reflection.Assembly]::LoadFrom((Join-Path $NativeWorkerDirectory 'OpenTiaToolkit.Core.dll'))
[OpenTiaToolkit.Core.TiaPortalAssemblyResolver]::Register()
foreach ($file in $assemblies) { [void][Reflection.Assembly]::LoadFrom($file) }
$fixtureBuilder = if ($Member) { 'TagMemberFixture.cs' } else { 'TagDiscoveryFixture.cs' }
Add-Type -Path (Join-Path $PSScriptRoot $fixtureBuilder) -ReferencedAssemblies (@($assemblies) + 'System.Core.dll')
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Fixture output already exists.' }
New-Item -ItemType Directory -Path $output | Out-Null
$path = if ($Member) {
    [TagMemberFixture]::Build($output, (Join-Path $PSScriptRoot 'MemberFixtureData.scl'))
} else {
    [TagDiscoveryFixture]::Build($output)
}
$file = Get-Item -LiteralPath $path
$file.IsReadOnly = $true
[pscustomobject]@{ Archive=$file.FullName; Bytes=$file.Length; Sha256=(Get-FileHash -LiteralPath $file.FullName).Hash }
