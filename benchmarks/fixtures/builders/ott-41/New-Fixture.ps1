param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [Parameter(Mandatory = $true)][string]$NativeWorkerDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$env:OPEN_TIA_PORTAL_VERSION = 'V21.1'
$env:OPEN_TIA_PORTAL_ROOT = 'C:/Program Files/Siemens/Automation/Portal V21.1'
$native = Join-Path $env:OPEN_TIA_PORTAL_ROOT 'PublicAPI/V21.1/net48'
$assemblies = @('Siemens.Engineering.Base.dll','Siemens.Engineering.WinCCUnified.dll','Siemens.Engineering.WinCC.dll') |
    ForEach-Object { Join-Path $native $_ }
$core = Join-Path $NativeWorkerDirectory 'OpenTiaToolkit.Core.dll'
[void][Reflection.Assembly]::LoadFrom($core)
[OpenTiaToolkit.Core.TiaPortalAssemblyResolver]::Register()
foreach ($file in $assemblies) { [void][Reflection.Assembly]::LoadFrom($file) }
Add-Type -Path (Join-Path $PSScriptRoot 'RecipeMigrationFixture.cs') -ReferencedAssemblies (@($assemblies) + 'System.Core.dll')
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Fixture output already exists.' }
New-Item -ItemType Directory -Path $output | Out-Null
$archive = [RecipeMigrationFixture]::Build($output)
$file = Get-Item -LiteralPath $archive
$file.IsReadOnly = $true
Get-FileHash -LiteralPath $file.FullName
