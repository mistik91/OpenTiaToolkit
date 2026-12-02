[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Exercise the actual helper against an owned HKCU key, without administrator rights.
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Register-OpennessAllowList.ps1') -Raw
$boundary = $source.IndexOf('$resolvedExecutablePath =', [StringComparison]::Ordinal)
if ($boundary -lt 0) { throw 'Registration helper boundary is missing.' }
. ([scriptblock]::Create($source.Substring(0, $boundary))) -ExecutablePath 'unused-test-path'
$testNamespace = 'HKCU:\Software\OpenTiaToolkit\RegistrationTests\'
$testKey = $testNamespace + [Guid]::NewGuid().ToString('N')
try {
    $first = Ensure-RegistryEntry -ParentRegistryPath $testKey -ExecutablePath 'C:\First\Worker.exe' -DateModified '2026/10/08 00:00:00.000' -FileHash 'first-hash'
    $second = Ensure-RegistryEntry -ParentRegistryPath $testKey -ExecutablePath 'C:\Second\Worker.exe' -DateModified '2026/10/08 01:00:00.000' -FileHash 'second-hash'
    $repeat = Ensure-RegistryEntry -ParentRegistryPath $testKey -ExecutablePath 'C:\Second\Worker.exe' -DateModified '2026/10/08 01:00:00.000' -FileHash 'second-hash'
    $entries = @(Get-ChildItem -LiteralPath $testKey)
    $original = Get-ItemProperty -LiteralPath (Join-Path $testKey $first.EntryName)
    if ($entries.Count -ne 2 -or $original.Path -ne 'C:\First\Worker.exe' -or $original.FileHash -ne 'first-hash' -or $original.DateModified -ne '2026/10/08 00:00:00.000') {
        throw 'Adding a registration changed the existing registration.'
    }
    if ($repeat.Created -or $repeat.EntryName -ne $second.EntryName) { throw 'Identical registration was not idempotent.' }
    Write-Output 'PASS: existing registrations retained; identical registration is idempotent.'

    $incomplete = Join-Path $testKey 'Incomplete'
    New-Item -Path $incomplete | Out-Null
    New-ItemProperty -LiteralPath $incomplete -Name Path -Value $original.Path -PropertyType String | Out-Null

    $identity = @{
        ParentRegistryPath = $testKey
        ExecutablePath = $original.Path
        DateModified = $original.DateModified
        FileHash = $original.FileHash
    }
    if ((Find-MatchingEntry @identity) -cne $first.EntryName) {
        throw 'An exact registration was not found.'
    }

    $different = @{
        ExecutablePath = 'C:\Other\Worker.exe'
        DateModified = '2026/10/08 00:00:00.001'
        FileHash = $original.FileHash.ToUpperInvariant()
    }
    foreach ($field in $different.Keys) {
        $changed = $identity.Clone()
        $changed[$field] = $different[$field]
        if ($null -ne (Find-MatchingEntry @changed)) {
            throw "A registration with a different $field was accepted."
        }
    }

    Write-Output 'PASS: incomplete entries are ignored and the full approval identity must match.'
} finally {
    if (-not $testKey.StartsWith($testNamespace, [StringComparison]::OrdinalIgnoreCase)) { throw 'Test cleanup path escaped its namespace.' }
    if (Test-Path -LiteralPath $testKey) { Remove-Item -LiteralPath $testKey -Recurse -Force }
}

# Test malformed registry values in memory.
& {
    $path = 'C:\Test\Worker.exe'
    $date = '2026/10/08 00:00:00.000'
    $hash = 'FirstHash'
    $fakeEntry = [pscustomobject]@{
        PSChildName = 'Entry'
        Values = @{ Path = $path; DateModified = $date; FileHash = $hash }
    }
    $fakeEntry | Add-Member -MemberType ScriptMethod -Name GetValue -Value {
        param($name)
        return ,$this.Values[$name]
    }
    function Test-Path { return $true }
    function Get-ChildItem { return $fakeEntry }

    if ((Find-MatchingEntry -ParentRegistryPath 'InMemory:' -ExecutablePath $path -DateModified $date -FileHash $hash) -cne 'Entry') {
        throw 'The in-memory fixture must match with three scalar strings.'
    }
    foreach ($field in @($fakeEntry.Values.Keys)) {
        $value = $fakeEntry.Values[$field]
        $fakeEntry.Values[$field] = [string[]]@($value, 'other')
        if ($null -ne (Find-MatchingEntry -ParentRegistryPath 'InMemory:' -ExecutablePath $path -DateModified $date -FileHash $hash)) {
            throw "A multi-string $field was treated as an exact match."
        }
        $fakeEntry.Values[$field] = $value
    }
    Write-Output 'PASS: multi-string registry values are not accepted as exact registrations.'
}

$probeFile = [System.IO.Path]::GetTempFileName()
try {
    $status = @(& (Join-Path $PSScriptRoot 'Register-OpennessAllowList.ps1') `
        -ExecutablePath $probeFile -SkipVersionedWhitelist -CheckOnly)
    if ($status.Count -ne 1 -or $status[0].Target -cne 'AllowList' -or
        $status[0].Registered -ne $false -or $null -ne $status[0].EntryName) {
        throw 'CheckOnly must report an unregistered artifact without creating an entry.'
    }

    if (Test-Path -LiteralPath $status[0].Registry) {
        throw 'CheckOnly created an unexpected registry key.'
    }

    Write-Output 'PASS: CheckOnly returns read-only status for an unregistered artifact.'
} finally {
    Remove-Item -LiteralPath $probeFile -Force
}
