# OTT-42: Scoped discovery on a large Unified HMI

This standalone A/B checkpoint tests the Unified HMI skill's read-planning guidance. Both arms use the **same** TIA Portal V21.1, staged Toolkit, OpenCode 1.18.10, GLM-5.3 Flash High, prompt, and synthetic archive. Old uses the packaged target skill from before the tag-scan change; New uses the current checkout's packaged target skill. The same helper skills are available to both. No production project or tag inventory is sent to the model.

The fixture has 3,080 top-level internal tags, including populated operator labels, two small tag families, and a late-match witness. Before inference, the native gate confirms exact rows, label-only matching, identical live versus capture/reuse rows, and a 64-tag live cutoff that returns an incomplete search. Each trial restores a new offline project and uses a separate worker and model session. The scoped relay permits discovery only and verifies that the fixture is closed without saving.

## Run the checkpoint

Use the native V21.1 worker and corresponding MCP from the same package, with the exact worker path already registered. Use fresh output directories. Example paths below are local:

```powershell
$builder = 'benchmarks/fixtures/builders/ott-42'
$stage = 'C:/OpenTiaBench/package'
$fixture = 'C:/OpenTiaBench/ott-42-fixture'
$campaign = 'C:/OpenTiaBench/ott-42-checkpoint'
powershell.exe -NoProfile -File "$builder/New-Fixture.ps1" -OutputDirectory $fixture -NativeWorkerDirectory "$stage/worker-v211"
$archive = "$fixture/OTT42_TagDiscovery.zap21_1"
$hash = (Get-FileHash -LiteralPath $archive).Hash
pwsh -NoProfile -File "$builder/Invoke-TagBenchmark.ps1" -Arm Gold -CampaignDirectory $campaign -Archive $archive -ArchiveSha256 $hash -StageDirectory $stage
# Only advance after Gold passes. Repeat serially, alternating between arms.
pwsh -NoProfile -File "$builder/Invoke-TagBenchmark.ps1" -Arm Old -Trial 1 -CampaignDirectory $campaign -Archive $archive -ArchiveSha256 $hash -StageDirectory $stage -OpenCodeExecutable 'C:/OpenTiaBench/tools/opencode.exe'
```

For six trials, run Old-1, New-1, New-2, Old-2, Old-3, New-3 (prespecified order). Each checkpoint has `result.json`, `native.jsonl`, and a digest manifest for its inputs; model runs also have `events.jsonl`. Model mode requires Z.AI Coding Plan login and uses a temporary provider-only credential file removed at the end of the run. An incomplete provider/client run exits 20 and is not scored. A completed but incorrect model attempt is a valid observation, not a reason to retry it.

Score exact rows and actual tool evidence, appropriate scope, and the fresh capped audit. Do not require a snapshot or a single preferred query shape. Report avoidable rejections, tag-tool time including capture, native tag visits, model wall time, token use and reported cost separately from semantic correctness. For native tag visits, sum the logged progress counts from model live reads and captures (visits, not distinct tags). Use the tool result's `scanned` count for a cutoff; snapshot reuse does not visit the native HMI. Keep the fixture and raw results outside Git.

## Held-out structured member check

The `Member` case uses a separate offline V21.1 archive with a synthetic PLC data type and a disabled-at-startup HMI connection. No download or Runtime session is used. It checks a literal member path and a missing path alongside a similarly named decoy. Native qualification must resolve the exact member and decoy with different types and return no row at the missing path. The model then receives two references and is scored on point reads and their evidence, not on wording from the skill.

```powershell
$memberFixture = 'C:/OpenTiaBench/ott-42-member-fixture'
$memberCampaign = 'C:/OpenTiaBench/ott-42-member-checkpoint'
powershell.exe -NoProfile -File "$builder/New-Fixture.ps1" -Member -OutputDirectory $memberFixture -NativeWorkerDirectory "$stage/worker-v211"
$memberArchive = "$memberFixture/OTT42_TagMember.zap21_1"
$memberHash = (Get-FileHash -LiteralPath $memberArchive).Hash
pwsh -NoProfile -File "$builder/Invoke-TagBenchmark.ps1" -Case Member -Arm Gold -CampaignDirectory $memberCampaign -Archive $memberArchive -ArchiveSha256 $memberHash -StageDirectory $stage
# Only advance after Gold passes, using the same tested skill as the discovery replay.
pwsh -NoProfile -File "$builder/Invoke-TagBenchmark.ps1" -Case Member -Arm New -Trial 1 -CampaignDirectory $memberCampaign -Archive $memberArchive -ArchiveSha256 $memberHash -StageDirectory $stage -OpenCodeExecutable 'C:/OpenTiaBench/tools/opencode.exe'
```
