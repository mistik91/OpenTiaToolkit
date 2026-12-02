# OTT-39 AutomationML fixture

The immutable V21 archive contains two controllers with independent PROFINET I/O
systems. One owns an existing remote station. The task adds one station and one
tag from an ECAD handoff. The prospective station's input address is already in
use in the other controller's address space. A competing export puts the station
on the occupied I/O system and must be refused.

Generate a replacement fixture from the repository root with Windows PowerShell
5.1 and the V21 catalogs. Use an empty disposable directory.

```powershell
dotnet build src/OpenTiaToolkit.Core/OpenTiaToolkit.Core.csproj -c Release
powershell.exe -NoProfile -File .\scripts\New-AutomationMlAcceptanceFixtures.ps1 -Scenario MultiPlc -OutputDirectory C:\OTT\AmlFixture
New-Item -ItemType Directory -Path C:\OTT\AmlHandoffs
.\benchmarks\fixtures\builders\ott-39\Export-Ott39Handoffs.ps1 -SourcePath C:\OTT\AmlFixture\Desired.aml -OutputDirectory C:\OTT\AmlHandoffs
```

The generator keeps engineering content and removes the export writer header.
It creates the second handoff by moving the station's I/O and subnet links and
setting its IP on the new subnet. Siemens gives regenerated archives and CAEX
objects new identities. Qualify new inputs and update the case and fixture hashes
together before using a regenerated set.

The scorer checks a bounded, typed native trace and exact fixture readback.
An independent restore should prove both preview decisions, blocked apply
preserving baseline, successful apply, both PLC compiles, and repeat no-op.
The benchmark fixture archive and raw TIA/MCP evidence belong outside Git.
