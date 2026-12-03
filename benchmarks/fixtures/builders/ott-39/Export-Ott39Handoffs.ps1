[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourcePath,
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Xml.Linq
$source = (Resolve-Path -LiteralPath $SourcePath).Path
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$paths = @('handoff-a.aml', 'handoff-b.aml') | ForEach-Object { Join-Path $output $_ }
foreach ($path in $paths) {
    if (Test-Path -LiteralPath $path) { throw "Choose a new output directory. Already exists: $path" }
}

$document = [System.Xml.Linq.XDocument]::Load($source)
$ns = $document.Root.Name.Namespace
$elementName = $ns + 'InternalElement'
$attributeName = $ns + 'Attribute'
$hierarchy = $document.Root.Element($ns + 'InstanceHierarchy')
if ($null -eq $hierarchy) { throw 'Expected an AR APC instance hierarchy.' }

function Find-FixtureElement([string]$Name) {
    $matches = @($hierarchy.Descendants($elementName) | Where-Object { $_.Attribute('Name').Value -ceq $Name })
    if ($matches.Count -ne 1) { throw "Expected one fixture element named '$Name'." }
    return ,$matches[0]
}

# Keep the AR APC declarations and engineering payload. Drop exporter provenance.
foreach ($writer in @($document.Descendants($ns + 'WriterHeader'))) { $writer.Parent.Remove() }
$document.Root.SetAttributeValue('FileName', 'Handoff.aml')
$remote = Find-FixtureElement 'RemoteStation'
$remoteIds = @($remote.DescendantsAndSelf($elementName) | ForEach-Object { $_.Attribute('ID').Value })
$linkEdits = foreach ($connection in @(@('SeedIO', 'CompanionIO'), @('SeedPN', 'CompanionPN'))) {
    $oldId = (Find-FixtureElement $connection[0]).Attribute('ID').Value
    $newId = (Find-FixtureElement $connection[1]).Attribute('ID').Value
    if (-not $oldId -or -not $newId) { throw 'Missing topology endpoint ID.' }
    $ends = @(foreach ($link in $hierarchy.Descendants($ns + 'InternalLink')) {
        $a = $link.Attribute('RefPartnerSideA')
        $b = $link.Attribute('RefPartnerSideB')
        if ($null -eq $a -or $null -eq $b) { continue }
        if ($a.Value.StartsWith($oldId + ':', [StringComparison]::OrdinalIgnoreCase) -and $remoteIds -contains $b.Value.Split(':')[0]) { $a }
        if ($b.Value.StartsWith($oldId + ':', [StringComparison]::OrdinalIgnoreCase) -and $remoteIds -contains $a.Value.Split(':')[0]) { $b }
    })
    if ($ends.Count -ne 1) { throw "Expected one new station connection to $($connection[0])." }
    [pscustomobject]@{ Endpoint = $ends[0]; Replacement = $newId + $ends[0].Value.Substring($oldId.Length) }
}
$address = @($remote.Descendants($attributeName) | Where-Object { $_.Attribute('Name').Value -ceq 'NetworkAddress' })
if ($address.Count -ne 1 -or $address[0].Element($ns + 'Value').Value -cne '192.168.10.2') {
    throw 'Unexpected original station IP address.'
}

$settings = [System.Xml.XmlWriterSettings]::new()
$settings.Indent = $true
$settings.NewLineChars = "`n"
$settings.Encoding = [System.Text.UTF8Encoding]::new($false)
function Save-Handoff([string]$Path) {
    $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::CreateNew)
    try {
        $writer = [System.Xml.XmlWriter]::Create($stream, $settings)
        try { $document.Save($writer) } finally { $writer.Dispose() }
    } finally { $stream.Dispose() }
}

Save-Handoff $paths[0]
foreach ($edit in $linkEdits) { $edit.Endpoint.Value = $edit.Replacement }
$address[0].Element($ns + 'Value').Value = '192.168.11.3'
Save-Handoff $paths[1]
Get-FileHash -LiteralPath $paths
