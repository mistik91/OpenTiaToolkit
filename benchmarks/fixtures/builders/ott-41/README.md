# OTT-41: Unified recipe migration on the native V21.1 worker

This is an isolated qualification and OpenCode checkpoint for the shipped Unified HMI skill. It uses three offline engineering-only Unified PC Runtime applications of the same device version, 21.0.1.0, in a synthetic V21.1 project. No PLC, HMI Runtime process, download, or network access from TIA is required. The model sees only the synthetic project through a scoped MCP relay.

The donor has a two-field recipe and two engineering presets. Both candidates have same-named tags, but one amount tag is bound to a disabled fixture-only connection. The native gate tests a guarded dry run on that candidate, then uses the same reviewed bindings on the other candidate. It compares all recipe fields and both presets after the copy, updates one preset value, and independently reads back the edited recipe, donor, and each target's existing recipe. Both restores close without saving.

## Reproduce the checkpoint

Use the native V21.1 worker and corresponding MCP from the same package, with the worker already registered in the Siemens Openness allow list. Prepare a fresh fixture with Windows PowerShell 5.1; the package and campaign paths below are examples:

```powershell
$stage = 'C:/OpenTiaBench/package'
$fixture = 'C:/OpenTiaBench/ott-41-fixture'
$campaign = 'C:/OpenTiaBench/ott-41-checkpoint'
$builder = 'benchmarks/fixtures/builders/ott-41'
powershell.exe -NoProfile -File "$builder/New-Fixture.ps1" -OutputDirectory $fixture -NativeWorkerDirectory "$stage/worker-v211"
$archive = "$fixture/OTT41_RecipeMigration.zap21_1"
$hash = (Get-FileHash -LiteralPath $archive).Hash
pwsh -NoProfile -File "$builder/Invoke-RecipeBenchmark.ps1" -Mode Gold -CampaignDirectory $campaign -Archive $archive -ArchiveSha256 $hash -StageDirectory $stage
# Only advance after Gold exits successfully. Model uses a separate fresh restore.
pwsh -NoProfile -File "$builder/Invoke-RecipeBenchmark.ps1" -Mode Model -CampaignDirectory $campaign -Archive $archive -ArchiveSha256 $hash -StageDirectory $stage -OpenCodeExecutable 'C:/OpenTiaBench/tools/opencode.exe'
```

Model mode requires OpenCode 1.18.10 and an existing Z.AI Coding Plan login. It uses only that provider's credential in a temporary isolated auth file, removed in `finally`, and verifies the hashes of all files in the copied skill directories. It invokes `zai-coding-plan/glm-5.3-flash` with `--variant high`. Each checkpoint has a verdict in `result.json` and native calls in `native.jsonl`; the model checkpoint also has `events.jsonl` and the copied skill hashes. Keep traces and the TIA archive outside Git.

The native state and guarded tool sequence are machine-checked. The natural-language final report is reviewed separately. This first slice is a standalone checkpoint, not yet included in the standard campaign manifests.
