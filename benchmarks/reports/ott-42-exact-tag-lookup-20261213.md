# OTT-42 exact-tag lookup follow-up — 2026-12-13

**PASS — 3/3 exact first lookups and 3/3 correct reports, plus 1/1 held-out pass.** A wording-only change to the Unified HMI skill resolved the targeted gap. No command, tool description, or runtime binary changed.

The rule applies to any known engineering path: pass the tag itself as `root-path`, set `max-depth=0`, and do not filter that lookup. A top-level tag's engineering name is the path, without a tag-table prefix. Check a missed path before widening; filters are still appropriate for discovery. The skill contains no fixture names, answers, or trial instructions.

## Controlled replay

The control is the three shipped-skill runs from the [original OTT-42 checkpoint](ott-42-hmi-tag-discovery-20261213.md), not the older skill from before tag discovery guidance. The three follow-up runs used OpenCode 1.18.10, `zai-coding-plan/glm-5.3-flash` at `high`, the identical preview.12 MCP/worker and pinned V21.1 archive, and a fresh restore and isolated model session each time. A fresh native gate passed before inference. The prompt and eight other skill files matched the control by digest; only `hmi-unified-agent-editing/SKILL.md` changed in the model inputs.

The efficiency gate required the first tag call to be a live exact-path read at depth zero with no filter, no full-scan opt-in, one native visit, and the expected row and type. Semantic grading stayed unchanged: exact known tag, label-only result, complete families, and an independently observed fresh 64-tag live audit that returned incomplete with zero matches.

| Trial | Result | Exact first | Tag calls | Native visits | Tag-tool time | OpenCode wall time | Input / output / reasoning tokens |
|---|---|---|---:|---:|---:|---:|---:|
| 1 | Pass | Yes | 5 | 9,305 | 18.800 s | 115.069 s | 30,019 / 1,556 / 4,669 |
| 2 | Pass | Yes | 5 | 9,305 | 19.904 s | 98.762 s | 27,816 / 872 / 2,852 |
| 3 | Pass | Yes | 5 | 9,305 | 18.577 s | 123.204 s | 34,927 / 1,717 / 4,942 |

The shipped control used a bounded full scan for the known tag in all three trials; each visited 3,080 tags for the lookup and 12,384 across the task. The follow-up visited one for the lookup and 9,305 overall (25% fewer visits), still using five tag calls per trial. No follow-up trial hit an avoidable scope rejection. Mean tag-tool time decreased from 22.2 s to 19.1 s. The wall-time mean was 153.4 s versus 112.3 s; these small sequential samples don't isolate provider latency. OpenCode reported USD 0.00 per trial under the Z.AI subscription, not a metered API price.

The original synthetic archive was unchanged, restores closed without saving, and trial-scoped provider auth files were removed.

## Held-out structured member

The [separate native fixture](../fixtures/builders/ott-42/README.md#held-out-structured-member-check) uses an offline V21.1 Unified panel, a synthetic structured PLC data block compiled with zero errors, and a connection disabled at startup. No download or Runtime session was used. Archive: 1,878,819 bytes, SHA-256 `157590532E49BD1A8AD6356FBE63AD97D1E4EBD2EE81F5D6D19D30F0894720DD`.

A fresh native restore found `CoolingDemand.FlowTarget / Real` and the decoy `CoolingDemand.FlowTargetBackup / Int`. The literal prefix `CoolingDemand.FlowTar` returned no row and visited no tags. The model received only the two references to check, not the decoy, answers, or tool arguments. With the identical candidate skill and model settings, it made two exact, depth-zero reads: one visit for the member and zero for the missing path. It reported both correctly, with no inventory detour or refusal. Tag-tool time was 1.158 s, OpenCode wall time was 66.646 s, and reported cost was USD 0.00. This single held-out trial is a generalization check, not a second comparative campaign.

Both held-out restores closed without saving. The archive digest was unchanged and the temporary provider auth file was removed.

The default Discovery native gate also passed again after adding the Member case. All nine benchmark scorer tests passed, the skill validator passed, packaged skill drift was zero, and no campaign-owned Portal, worker, or model process remained.
