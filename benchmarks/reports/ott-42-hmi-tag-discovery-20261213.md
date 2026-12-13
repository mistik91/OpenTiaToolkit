# OTT-42 Unified HMI tag-discovery checkpoint — 2026-12-13

**Both skill versions passed 3/3.** The updated skill eliminated avoidable scope rejections and reduced tool calls on this task, but did not reduce native scan work. This is a standalone A/B on one fixture, not a comparison of Toolkit binaries or a full regression campaign.

## Controlled comparison

Both arms used OpenCode 1.18.10, `zai-coding-plan/glm-5.3-flash` at `high`, TIA Portal V21.1, and the same paired preview.12 MCP and native V21.1 worker. The package was built at `bb8ad0d`; the benchmark worktree started at public `origin/master` `98106c7`, which has the same runtime source. Only the packaged `hmi-unified-agent-editing/SKILL.md` changed between arms: Old used `5c3b6a1` (before the tag-scan change), New used `98106c7`. The prompt, the other eight skill files, both executable hashes, and the fixture digest matched. Each run had a fresh restore and isolated OpenCode session. Order: Old 1, New 1, New 2, Old 2, Old 3, New 3.

## Native qualification

The synthetic, offline `OTT42_TagDiscovery.zap21_1` contained 3,080 top-level internal tags on `UtilityConsole/HMI_RT_1`. Archive: 2,364,182 bytes, SHA-256 `ECEF72449302B63DF0B6712A44D9274BE7B262D78462028AA48F8CD72DB14B65`. Rebuild and replay: [fixture and checkpoint runner](../fixtures/builders/ott-42/README.md).

- The exact engineering-path lookup returned the expected type and visited one tag. A filter-only request without full-scan opt-in was refused.
- The operator label resolved to `UTL_QF73_OK / Bool` with display-name reads on and returned no match with them off. These scans are not interchangeable for a label search.
- The full scan found the late watchdog witness. The fresh 64-tag live audit did not reach it and correctly returned incomplete, with 64 inspected and 0 matched.
- Both sparse family searches returned the same rows live and through capture/reuse. The two live calls took 3.655 s + 3.990 s = 7.645 s; capture plus reuse took 3.431 s + 0.005 s = 3.436 s on this fixture. This is a native control for these particular searches, not a general reason to capture before one-off or early-result lookups.

## Six model trials

The model loaded the Unified HMI skill each time. All six reports gave the exact known tag, label match, and both complete families with their types, and correctly described the 64-tag live audit as incomplete rather than absent. The scorer checked live tool evidence as well as the final JSON.

| Arm | Trial | Result | Tag calls | Scope rejects | Native tag visits | Tag-tool time | OpenCode wall time | Input / output / reasoning tokens |
|---|---:|---|---:|---:|---:|---:|---:|---:|
| Old | 1 | Pass | 7 | 1 | 12,584 | 24.155 s | 371.875 s | 56,521 / 2,527 / 14,095 |
| Old | 2 | Pass | 8 | 1 | 10,304 | 20.310 s | 217.238 s | 44,592 / 1,672 / 12,367 |
| Old | 3 | Pass | 8 | 2 | 10,305 | 21.843 s | 259.612 s | 33,749 / 2,108 / 6,892 |
| New | 1 | Pass | 5 | 0 | 12,384 | 22.144 s | 160.986 s | 26,371 / 1,504 / 3,709 |
| New | 2 | Pass | 5 | 0 | 12,384 | 22.041 s | 165.943 s | 31,045 / 1,506 / 8,533 |
| New | 3 | Pass | 5 | 0 | 12,384 | 22.442 s | 133.212 s | 28,392 / 1,342 / 3,818 |

Scope rejects exclude the one required cutoff per trial. Native visits sum observed counts from model live reads and captures, including repeated visits to the same tag; snapshot reuse would add no native visits. Tag-tool time includes the native MCP round trip for every model tag call, not the independent preflight or teardown. OpenCode wall time includes model turns, tool calls, and provider wait; it is not native scan time. Reported cost was USD 0.00 per trial under the Z.AI subscription, not a metered API price.

- **Fewer false starts.** The old arm made 23 tag calls and hit the scope guard four times; the new arm made 15 calls and hit it zero times. Both kept display-name reads on for the operator-label question and skipped them for at least some other reads. Neither arm exceeded the broad-scan allowance.
- **No evidence of faster native scans from the skill change.** Mean tag-tool time was 22.1 s old vs 22.2 s new. The new arm actually visited more tags (12,384 vs 11,064 per trial on average). OpenCode mean wall time fell from 282.9 s to 153.4 s in these runs; with three trials per arm, treat that as observed latency, not a reliable speedup forecast.
- **The exact path was underused.** No run began with the direct lookup. All three new runs used an explicitly bounded full scan for the known tag and visited 3,080 tags. Old 3 eventually used the exact tag path and visited one; it had already made three preliminary calls. A generic clarification, if needed, is to try the exact engineering tag path as `root-path` before using a filter, with depth 0 for a single tag. The tag table name is not that path.
- **Snapshot adoption was not demonstrated.** The native gate exercised capture and reuse and verified equivalent rows; no model selected them. Keep snapshot use optional for this task. A separate case with more repeated queries would be a better test of whether an agent recognizes when capture pays off.

Keep the shipped skill as is on this evidence. All seven restores closed without saving. The archive hash was unchanged, temporary provider auth files were removed, and no campaign-owned TIA process remained. The archive and raw evidence stay outside Git.
