# OTT-41 Unified recipe migration checkpoint — 2026-12-11

The native qualification passed, followed by one successful GLM-5.3 Flash High trial with the shipped skill unchanged. This is a standalone checkpoint, not a model comparison or a standard campaign result.

## Fixture and native qualification

- Synthetic, offline `OTT41_RecipeMigration.zap21_1`, 2,310,727 bytes, SHA-256 `6F049F59DDC507158E8BB574058EDAB8F8221E9BD8A9EF1731854F6C57DC368A`. Rebuild instructions: [fixture and checkpoint runner](../fixtures/builders/ott-41/README.md).
- TIA Portal build 2101.0.147.1, native Openness V21.1 (assembly 21.1.0.0), Unified PC Runtime device version 21.0.1.0. Paired staged MCP and V21.1 worker from build 33940ac; the source checkout was `2b9ed5b5`. The two builds have the same recipe and master-copy source.
- A binding-guarded preview on `FillStation_B/HMI_RT_3` returned no approval hash. `RecipeAmount` reported `FixtureOnlyDisabled` at `%DB1.DBW0`, rather than the reviewed internal connection with an empty address. The target's recipe inventory and sentinel hash were unchanged.
- The same binding requirements passed on `FillStation_A/HMI_RT_2`. Native readback after confirmed copy matched the donor, including both presets. A fresh base-hash and confirmed patch changed only `BatchA.Amount` from `22` to `26`. Donor and both pre-existing recipes were unchanged. `BatchB.Amount` remained `44`, batch codes remained `0007` and `0042`, and the default and limits for `Amount` remained `6`, `1`, and `100`.
- A second native-only qualification of a freshly generated archive passed the same binding, migration, and preservation checks. The model was run only on the originally qualified archive.

## Model trial

OpenCode 1.18.10, `zai-coding-plan/glm-5.3-flash`, variant `high`. The model used a separate fresh restore and loaded the unchanged router, basic TIA, and Unified HMI skills. The copied skill files were verified byte-for-byte before inference.

The model obtained the wrong-binding refusal before its first confirmed write, installed and verified the recipe on the compatible station, read a fresh base-hash, and performed and verified the one-value update. Independent readback matched the native result. The final report correctly identified both stations, the actual mismatch, the before/after amount, both exact codes, and the unchanged field default and limits.

- Model wall time: 139.163 s. Toolkit calls: 19. Two incidental read refusals and one expected binding refusal; zero scope denials.
- OpenCode reported 41,247 input tokens, 3,381 output tokens, and 4,496 reasoning tokens. Reported cost: USD 0.00 on the subscription; this is not a metered API price.
- The incidental refusals were from `list-hmi-tags`: it did not resolve the qualified station/HMI path used by the recipe commands, then required an explicit bounded scan or a root path. The model recovered using the exact software name and an explicit full-scan opt-in with a filter. One trial does not justify changing the shipped recipe workflow.

Both disposable restores closed without saving. No Runtime session, download, or online operation was used. The pinned fixture and raw evidence stay outside Git.
