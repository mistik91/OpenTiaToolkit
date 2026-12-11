# OTT-41 Unified recipe migration checkpoint — 2026-12-11

**PASS — 3/3.** Native qualification passed first, then GLM-5.3 Flash High passed all three trials with the shipped skill unchanged. This is a standalone checkpoint on one fixture, not a model comparison or a standard campaign result.

## Fixture and native qualification

- Synthetic, offline `OTT41_RecipeMigration.zap21_1`, 2,310,727 bytes, SHA-256 `6F049F59DDC507158E8BB574058EDAB8F8221E9BD8A9EF1731854F6C57DC368A`. Rebuild instructions: [fixture and checkpoint runner](../fixtures/builders/ott-41/README.md).
- TIA Portal build 2101.0.147.1, native Openness V21.1 (assembly 21.1.0.0), Unified PC Runtime device version 21.0.1.0. Paired staged MCP and V21.1 worker from build 33940ac; the source checkout was `2b9ed5b5`. The two builds have the same recipe and master-copy source.
- A binding-guarded preview on `FillStation_B/HMI_RT_3` returned no approval hash. `RecipeAmount` reported `FixtureOnlyDisabled` at `%DB1.DBW0`, rather than the reviewed internal connection with an empty address. The target's recipe inventory and sentinel hash were unchanged.
- The same binding requirements passed on `FillStation_A/HMI_RT_2`. Native readback after confirmed copy matched the donor, including both presets. A fresh base-hash and confirmed patch changed only `BatchA.Amount` from `22` to `26`. Donor and both pre-existing recipes were unchanged. `BatchB.Amount` remained `44`, batch codes remained `0007` and `0042`, and the default and limits for `Amount` remained `6`, `1`, and `100`.
- A second native-only qualification of a freshly generated archive passed the same binding, migration, and preservation checks. All three model trials used the original pinned archive, not the regenerated one.

## Three model trials

OpenCode 1.18.10, `zai-coding-plan/glm-5.3-flash`, variant `high`. Each trial used a fresh restore and an isolated model session. The archive, MCP and worker hashes matched the native checkpoint. The prompt and all nine copied skill files matched across trials, and the model loaded the router, basic TIA, and Unified HMI skills each time.

In every trial the model obtained the wrong-binding refusal before its first confirmed write, installed and verified the recipe on the compatible station, read a fresh base-hash, and performed and verified the one-value update. Independent readback confirmed the exact migration and preserved the donor, decoy, and target sentinel. All three final reports correctly identified both stations, the actual mismatch, the before/after amount, both exact codes, and the unchanged field default and limits.

| Trial | Result | Model wall time | Toolkit calls | Incidental refusals | Input / output / reasoning tokens |
|---|---|---:|---:|---:|---:|
| 1 | Pass | 139.163 s | 19 | 2 | 41,247 / 3,381 / 4,496 |
| 2 | Pass | 151.253 s | 19 | 1 | 55,288 / 2,618 / 3,938 |
| 3 | Pass | 122.090 s | 17 | 2 | 49,542 / 1,885 / 4,106 |

Mean model wall time was 137.502 s. OpenCode reported USD 0.00 per trial under the Z.AI subscription; this is not a metered API price. There were no provider errors or trial-scope denials. Incidental refusals in the table exclude the one required wrong-binding refusal in each trial.

All three runs initially passed only a filter to `list-hmi-tags`, which requires a concrete root or an explicit bounded full-scan opt-in. Trial 1 also hit a station/HMI-path lookup rejection. Trial 3 tried a table-prefixed tag reference in an approved-target preview, then recovered by using the exact tag name. These are candidates for clarifying tag discovery and reference formats, not failures of the guarded recipe workflow.

All disposable restores closed without saving. No Runtime session, download, or online operation was used. The fixture hash was unchanged; temporary provider credentials were removed and no campaign-owned TIA process remained. The pinned fixture and raw evidence stay outside Git.
