---
name: hmi-unified-agent-editing
description: Edit Siemens TIA Portal Unified HMI screens, tag tables, and engineering recipes with OpenTiaToolkit. Covers targeted screen JSON patches, V21.1 WinCCML screen packages and master copies, verified tag batches, and parameter set types and presets.
---

# HMI Unified Agent Editing

## Overview

Choose the route based on where the user wants to maintain the change.

| User intent | Workflow |
| --- | --- |
| Inspect a screen or make a targeted edit in the open project | Use a scoped JSON snapshot and the JSON patch workflow below. Inspect supported properties, handlers, or bindings as needed. |
| Transfer a screen or create a screen from a portable Siemens package | Use the native V21.1 worker and [standalone WinCCML exchange](references/winccml-screens.md#standalone-screen-transfer). |
| Change a screen through its version-controlled Siemens files | Use the WinCCML package and VCI on V21.1 or a later supported V21-line release. Read [WinCCML screen editing](references/winccml-screens.md) before changing the package. |
| Bring a mapped package up to date after a TIA edit | Use the reviewed VCI refresh in the same reference. Inspect any pending workspace edits before choosing a direction. |
| Reuse an engineering asset in a TIA library or edit a recipe | Use the native V21.1 worker and [Unified master copies and engineering recipes](references/master-copies-and-recipes.md). |

For tag work, start with [tag discovery](#tag-discovery) or the [WinCCML workflow](#tag-tables-and-winccml).

## Targeted screen JSON workflow

1. Establish the exact target: project, HMI name, screen path, item names, and whether TIA Portal is already open. If the correct TIA instance/project context is not already proven in this turn, use `basic-tia-interaction` first.
2. Use `get-hmi-screen-summary` first for large or unfamiliar screens, then use `inspect-hmi-screen-json-capabilities` when the item type, writable properties, event types, faceplate interface, or dynamization shape is unfamiliar.
3. Use `get-hmi-screen-json` when you only need a focused snapshot and already know the supported operations.
4. If `get-hmi-screen-json` returns a command artifact instead of inline `screen`, read the JSON from `outputPath` for the full screen object and use the manifest metadata for `baseHash`, filters, and `recommendedPatchArgs`.
5. Reuse the returned `RecommendedPatchArgs` for `baseHash`, `itemNames`, and `properties` instead of inventing filters.
6. Prefer `apply-hmi-screen-json-patch` for targeted changes. Run a separate `dry-run=true` when the user requests review or a preview is needed for approval. Check that the dry-run is safe before applying a reviewed change.
7. Apply an authorized change with `dry-run=false` and `confirm=true`. Keep the targeted backup enabled by default.
8. Verify the result through `VerifiedScreen`, `VerifyExportPath`, a fresh screen snapshot, or specific property reads. Use `NewBaseHash` from a verified apply when chaining the next batch.
9. If the result includes `Guidance`, follow `RecommendedNextAction` before guessing. It is designed for agents.

Apply runs one preflight by default for both screen JSON patch and edit. A separate review runs its own preflight. If the user asks to skip the Apply preflight and the active command schema advertises the bypass, set `require-clean-preflight=false` with a fresh matching `base-hash` and the same target and filters.

## Visual verification in the Next Gen editor

When the user wants a visual result and TIA needs to be started, use `open-tia-portal` with `hmi-capture=true` and attach to the returned `instanceId`. If their existing TIA instance lacks capture support, ask the user to save pending changes and confirm before closing or restarting that instance. Wait for confirmation. Reopen the same project afterward and verify the instance and project before proceeding.

Open the intended screen in the Next Gen editor, collapse the inspector, and select **Fit to screen** for a whole-screen view. Capture before editing and again after Openness readback with `capture-hmi-screen`. Confirm the intended tab visually during setup. The capture reports the WebView target ID and current viewport without a verified HMI screen path. If multiple targets are open, resolve the intended target before using `target-id`. Use the image together with structured readback. Capture requires a windowed TIA instance and works without compiling the project.

## Tag discovery

When you know the exact engineering tag path, look it up first with `list-hmi-tags`: pass that path as `root-path` and set `max-depth=0` to read only that tag, without a `filter`. The engineering name is the path for a top-level tag; do not prefix it with the tag table name. If the lookup returns no row, verify the path before widening the search.

Check the available parameters in the tool schema or CLI help. On large HMIs, choose the fields the task needs.

- For data types, tag tables or member counts, prefer `include-display-names=false` (CLI `--include-display-names=false`) when the command supports it. This skips multilingual labels and excludes them from filtering. Keep the default when reading or searching display names.
- For names and paths alone, use `include-details=false`.
- Use a filter to discover tags by partial name or display label. It limits matches but can still visit the entire tree. If there is no known root and a full scan is needed, set `allow-full-scan=true` and bound `max-depth`, `max-results` and `max-scanned`. Treat `scanIncomplete=true` as an incomplete search.
- For repeated searches in one session, `snapshot-mode=capture` reads the entire selected scope and requires a positive `max-scanned`. Use `snapshot-mode=reuse` with the same HMI and root, the same or shallower depth and only the captured fields. Keep `include-display-names=false` on detailed searches if labels were skipped. Use a fresh live read to verify edits.

## Tag Tables and WinCCML

Verify the project and HMI first. Use `create-hmi-tag-table` for an empty table, `create-hmi-tags` for a JSON batch, or `import-hmi-tags` for one WinCCML `.hmi.yml` file. Pass `hmi-name` and `table-path`; use `Group/Table` for a table in an existing group. The two batch commands create the destination table when it is absent.

`list-hmi-tags` reports the leaf tag table name. If a table lives under a group, get its complete path from the TIA project tree before exporting or applying a batch. The tag-table commands resolve the specified group path directly.

Use `export-hmi-tags` with `hmi-name`, `table-path`, and `output-path` to export one table without changing the project. A `.hmi.yml` output can go straight into `import-hmi-tags` if `supportsToolkitImport` is true. This field checks the file shape; preview and apply still check the destination project. Use `.zip` to preserve companion definition files when TIA emits them. The ZIP result lists its WinCCML entries. Existing output files require `overwrite=true`, and MCP also requires its host file-overwrite policy to allow replacement.

Run the command with `dry-run=true` to review the destination, tag names, types, PLC bindings, and collisions. Pass `input-path` for either batch command. JSON input is an array of objects containing `name` and `dataType`. For PLC-linked tags include `connection` and `plcTag`. An internal Bool can specify `initialValue` as the string `"true"`, `"false"`, `"1"`, or `"0"`.

WinCCML import supports the V21 `SimpleTags` section for internal and integrated symbolic tags. Export a representative tag to obtain the linked tag's `ControllerDataType`. Structured tags, arrays, absolute bindings, and non-Bool initial values are outside this workflow. Use both native files from a ZIP when an export includes definitions and the downstream workflow supports them. TIA overwrites matching tags on reimport, so review collisions before applying with `dry-run=false`, `confirm=true`, and `overwrite=true` when replacement is intended. A name in another table blocks the batch.

Siemens can return `true` from import even when an unresolved PLC symbol reads back blank. The command checks the exact imported tags and runs native validation before committing. It does one native import for the file and one validation per requested tag, with no full HMI tag scan. A missing tag, mismatched binding or type, or native validation error fails the whole batch and rolls it back, including a table created by that batch. Preview does not invoke the native importer. Treat a successful preview as a collision and input check.

## Filter Invariant

Read-only JSON exports can select composite entries with case-insensitive paths such as `EventHandlers.Tapped`, `PropertyEventHandlers.Text.Change`, `Dynamizations.Left`, or `Interface.ENA`. Matching uses the existing full entry key; a deeper suffix still selects the complete entry payload, including nested interface dynamizations. Unmatched payloads are not read. Use root composite properties for editing as described below; synchronization still reads the complete current state.

When using `base-hash`, the snapshot, dry-run apply, real apply, and verification read must use the same `item-names` and `properties` unless the command returns `re-read-screen` or explicitly instructs new filters. Do not omit filters from `apply-hmi-screen-json-patch` just because the operations mention the items/properties; with a `base-hash`, omitted filters change the snapshot shape and can cause stale-base or unsafe diffs.

For generated item operations, include new target names in `item-names` before the item exists. For rename and duplicate operations, include both the old/source name and the new/target name.

Geometry fields are filtered properties too. Whenever an operation sets `left`, `top`, `width`, or `height`, include the corresponding `Left`, `Top`, `Width`, and/or `Height` names in `properties`. This applies to rectangular item types in `create-item`, `duplicate-item`, `move-item`, `resize-item`, and `set-layout`.

Faceplate creation has an initialization dependency. For `HmiFaceplateContainer` / `faceplate-container`, set the canonical operation field `containedType` before any `set-interface` operations and include both `ContainedType` and `Interface` in the snapshot and patch `properties` filters. `contained-type`, `faceplateType`, and `faceplate-type` are compatibility aliases. For `duplicate-item`, include `ContainedType` and `Interface` in the source/target snapshot so the clone can bind the same faceplate type before its interface entries are applied.

Circle geometry is different in the HMI JSON patch/import surface. For `HmiCircle` / `circle`, use `CenterX`, `CenterY`, and `Radius` in `properties` and set them through the operation `properties` object. Do not use `left`, `top`, `width`, `height`, `Left`, `Top`, `Width`, or `Height` for circles in `apply-hmi-screen-json-patch` or `apply-hmi-screen-json-edit`; preflight should block those as not writable. If a lower-level `create-hmi-item` command accepts rectangular placement for a circle, treat that as command-specific convenience, not as the JSON patch shape.

## Command Schema Rules

Use the OpenTiaToolkit command schema exactly. For CLI-shaped payloads, prefer kebab-case parameter names such as `hmi-name`, `screen-path`, `item-names`, `base-hash`, `dry-run`, `working-path`, and `include-screen`.

Do not invent parameters such as `project`, `hmiName`, `screenPath`, `itemNames`, or `includeBaseHash` unless the active MCP bridge explicitly documents those aliases. The project is opened or connected outside these HMI screen JSON commands, and `baseHash` is returned automatically by `get-hmi-screen-json` and capability inspection.

Do not use generic JSON Patch operations or shapes. Never emit `replace`, `add`, `remove`, `target`, `path`, or nested `value` patches for `apply-hmi-screen-json-patch`. Use only the supported OpenTiaToolkit operation names, with fields such as `op`, `item`/`itemName`, `source`, `targetName`, `property`, `propertyName`, `value`, `left`, `top`, `eventType`, `scriptCode`, `dynamizationType`, and `tag`.

For new operation objects, prefer canonical model field names such as `op`, `item`, `itemName`, `itemType`, `targetName`, `eventType`, `scriptCode`, and `dynamizationType`. Kebab-case belongs to command arguments (`hmi-name`, `screen-path`, `item-names`, `base-hash`) and compatibility aliases; do not emit aliases like `item-type` when producing fresh canonical operation payloads.

Reserve `op` for entries inside the `operations` array. When showing whole commands, use a wrapper such as `{ "command": "apply-hmi-screen-json-patch", "args": { ... } }` or list the command name separately.

Never emit an empty `scriptCode` for `set-event-handler`, `set-property-event-handler`, or script dynamizations. If the user did not provide script code, ask for it or use a clearly non-executable placeholder such as `"<scriptCode required>"` in a planning-only answer. Do not present that placeholder as ready to run.

## Canonical Patch Shape

Use this snapshot and apply shape for an authorized targeted patch.

```json
{
  "command": "get-hmi-screen-json",
  "args": {
    "hmi-name": "HMI_1",
    "screen-path": "Screen/Path",
    "item-names": ["ItemA"],
    "properties": ["Text"]
  }
}
```

```json
{
  "command": "apply-hmi-screen-json-patch",
  "args": {
    "hmi-name": "HMI_1",
    "screen-path": "Screen/Path",
    "base-hash": "<baseHash from snapshot>",
    "item-names": ["ItemA"],
    "properties": ["Text"],
    "dry-run": false,
    "confirm": true,
    "operations": [
      { "op": "set-property", "item": "ItemA", "property": "Text", "value": "New text" }
    ]
  }
}
```

For a separate review, run the patch with `dry-run=true`. When guidance says `apply-with-dry-run-false` and the change is authorized, replay it with `dry-run=false`, `confirm=true`, and the reviewed operations, base hash, and filters. Check any `recommendedNextArgs` against the reviewed request.

When showing full payloads, include the snapshot, apply, and verification. Include the dry-run when a separate review is part of the workflow.

For a create with rectangular geometry, the filters must include the target item and every geometry/text property:

```json
{
  "command": "get-hmi-screen-json",
  "args": {
    "hmi-name": "HMI_1",
    "screen-path": "Screen/Path",
    "item-names": ["Button_Start"],
    "properties": ["Text", "Left", "Top", "Width", "Height"]
  }
}
```

The matching create operation should keep operation fields canonical:

```json
{
  "op": "create-item",
  "item": "Button_Start",
  "itemType": "button",
  "left": 120,
  "top": 80,
  "width": 180,
  "height": 48,
  "properties": {
    "Text": "Start"
  }
}
```

For a circle create, use circle-native geometry instead:

```json
{
  "command": "get-hmi-screen-json",
  "args": {
    "hmi-name": "HMI_1",
    "screen-path": "Screen/Path",
    "item-names": ["KiwiCircle1"],
    "properties": ["CenterX", "CenterY", "Radius", "BackColor"]
  }
}
```

```json
{
  "op": "create-item",
  "item": "KiwiCircle1",
  "itemType": "circle",
  "properties": {
    "CenterX": "160",
    "CenterY": "300",
    "Radius": "60",
    "BackColor": "#C5E17A"
  }
}
```

If a circle preflight fails on `Left`, `Top`, `Width`, or `Height`, do not bypass safety or switch to broad imports. Re-express the circle with `CenterX`, `CenterY`, and `Radius`, re-read the snapshot with those filters, then dry-run again.

## Tool Choice

Use `apply-hmi-screen-json-patch` for small, auditable changes: scalar properties, layouts, item create/delete/duplicate/rename, event handlers, property event handlers, dynamizations, faceplate interface bindings, and faceplate interface entry dynamizations.

Use `apply-hmi-screen-json-edit` when the intended change is broad, structural, or easier to express by transforming a screen JSON file. Keep the JSON focused with item/property filters first; avoid full-screen monolith edits unless necessary.

Use lower-level `export-hmi-json` / edit / `diff-hmi-json` / `import-hmi-json` when the user explicitly wants a human-reviewable file diff, especially across multiple screens. In that case, do not recommend patch first; recommend file export, focused edits, diff generation, dry-run import, human review, then import apply with `dry-run=false`, `apply=true`, and `confirm=true`.

Use `probe-hmi-faceplate-interface` when a faceplate `Interface` apply fails or when you need CLR metadata/writeability for a specific interface entry. Prefer a read-only probe first; if a write probe is needed, use `restore=true`.

Use `hmi-status` after an Openness failure, suspected stale TIA/HMI session, or before long HMI workflows. A healthy result should show the expected HMI, project, running instance, and optional screen probe success.

HMI JSON dry-runs and Apply preflights run in rollback-only Siemens undo transactions. Apply uses a write transaction and backs up by default. Write-time warning and property checks also run when preflight is skipped. If an operation fails or is safety-blocked, inspect `Import.RolledBack`. If a client timeout hides the result, wait for the in-flight MCP operation to finish and re-read the same filtered target before retrying.

HMI JSON preflight and apply/import require the HMI or project to permit a Siemens transaction and may be blocked while TIA Portal is online. If `BlockedReason` is `tia-online-mode` or `Guidance.RecommendedNextAction` is `take-hmi-offline-and-retry`, do not retry, widen filters, or call `GoOffline()` automatically. Ask the user to take the target offline in TIA Portal, then replay the same dry-run or apply command with the same `baseHash`, filters, and operations.

Use `audit-hmi-label-proximity` before bulk nearest-label edits. Review duplicate-label flags, distances, skipped candidates, and unmatched targets before generating or applying patch operations.

For one screen, snapshot/edit/import can be efficient, but patch remains safer for agents because each intent is explicit and preflight can point to exact missing filters or stale hashes. For multiple screens without a file-review requirement, prefer one focused patch workflow per screen rather than one broad monolith.

See `references/operations.md` for compact operation templates and result interpretation.

## Safety Rules

Treat `BaseHash` as binding to the exact snapshot shape. If the command reports a stale base, re-read the screen with the same filters and rebase the change. Repeat any requested review with the fresh base hash before applying.

Keep filters intentionally narrow. Include every item the operation reads or writes in `itemNames`, and include every touched property in `properties`.

Composite operations touch the root composite property. Use `EventHandlers`, `PropertyEventHandlers`, `Dynamizations`, or `Interface` in `properties`; do not filter only to nested entry names. Faceplate interface entries can contain nested `Dynamizations`, so include `Interface` when editing an interface entry's TagParameter binding.

V21 blocks edits that change coexisting `PropertyEventHandlers` and root `Dynamizations`, or directly switch between them on the same screen/item. Native property-event creation can erase existing bindings or terminate TIA. This check includes existing collections outside the requested filters, so do not split the same unsafe intent into separate patches or bypass preflight. Ordinary `EventHandlers` with dynamizations, separate owners, read-only exports, and unchanged coexistence remain supported. Report the limitation if the user's behavior requires both on one owner; do not relocate handlers to another item without preserving their intended event source.

For an intentional switch, clear both collections with root filters, verify and save the cleared state, reopen the project, then take a fresh snapshot before creating the other kind. Do not attempt a one-apply switch by reordering writes: removing property events can reveal hidden old bindings.

For `duplicate-item`, include both the source item and the target item name in `itemNames`. For `create-item` with a base hash, include the new item name so validation can prove the filter was intentional.

When one patch mixes screen-level and item-level changes, take one snapshot with the union of all touched filters. For example, a screen `EventHandlers` edit plus an item `Dynamizations` edit should use `itemNames` for the item targets and `properties` containing both `EventHandlers` and `Dynamizations`; omit `item` only on the screen-level operation itself.

Do not bypass a failed preflight by widening to the entire screen unless the user explicitly wants broad-screen editing. Prefer using `Guidance.RequiredItemNames` and `Guidance.RequiredProperties` to repair the request.

## Recovery Patterns

If `Guidance.RecommendedNextAction` is `re-read-screen`, take a fresh snapshot with the same target filters, update `baseHash`, and replay the intended patch.

If it is `fix-patch-operations`, inspect failed operations, missing items, missing properties, and unsupported item/property types. Repair the patch or run `inspect-hmi-screen-json-capabilities`.

If it is `inspect-safety-block`, do not apply. Read preflight failures, skipped properties, and warnings; then narrow or correct the filters.

If it is `take-hmi-offline-and-retry`, stop applying. The Siemens Openness transaction is blocked by online mode, and repeated apply attempts can destabilize TIA Portal. Have the user take the HMI/project offline manually, then replay the exact same apply payload.

If it is `apply-with-dry-run-false`, the dry-run is acceptable. Replay the authorized change using the reviewed payload and the [targeted screen JSON workflow](#targeted-screen-json-workflow).

If it is `verify-result`, confirm the applied state from the command output or a fresh snapshot before reporting completion.

When a failure mentions an older or stale `baseHash`, re-read first instead of reusing that hash. If a failure only reports missing filters, re-read with the corrected `item-names` and `properties`, then retry with the new `baseHash`.

When the original failed composite intent is unknown, do not invent a generic payload. Show the corrected re-read command and either ask for the original operation or present valid alternatives using `set-dynamization`/`remove-dynamization`, `set-event-handler`/`remove-event-handler`, or `set-property-event-handler`/`remove-property-event-handler`.

If an event-handler failure does not reveal whether the handler is screen-level or item-level, re-read the screen with `properties` containing `EventHandlers` and no `item-names` filter, or inspect likely items if they are known. Remove a handler without `item` only after the screen root owns it; remove it with `item` only after a specific item owns it.

## Validation Expectations

For repository changes, use `opentia-dev-workflow` to select the validation required for the change. If the V21 worker was rebuilt, refresh its Siemens Openness allow-list registration before live testing. Run live mutation tests on a disposable project.
