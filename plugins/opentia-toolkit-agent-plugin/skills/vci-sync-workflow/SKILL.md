---
name: vci-sync-workflow
description: Use for Siemens TIA Portal Version Control Interface workflows through OpenTiaToolkit, including workspace and mapping inspection, Unified screen and library UDT packages, PLC block export and connection, and supported VCI synchronization.
---

# VCI Sync Workflow

## Overview

Use this skill for TIA Version Control Interface work. Read the shared [PLC code format contract](../plc-code-engineering/references/format-contract.md) before syncing authored code. Treat sync direction as the central safety decision: `project-to-workspace` exports from TIA, while `workspace-to-project` imports file contents back into TIA.

## Standard Workflow

1. Establish TIA context with `basic-tia-interaction` when the instance/project is not already proven. For code generation or modification, run `discover-plc-code-capabilities` for the exact block and continue with VCI only when `SelectedRoute` is `VCI`; retain the observed workspace, mapping file/format/status, supported formats, and fingerprint as preflight evidence.
2. Identify the PLC with `list-plcs` or the user-provided `plc-name`.
3. Inspect VCI state:
   - `list-vci-workspaces`
   - `get-vci-workspace`
   - `list-vci-mappings`
   For large mapping reviews, pass `output-path` to `list-vci-mappings` or use the returned CSV artifact path when it auto-spills.
4. Ensure the intended workspace exists before block-format discovery. For a new repository, create the exact reviewed root with `create-vci-workspace` first. `get-vci-block-formats` enumerates formats through existing project workspaces, so an empty result when the project has no VCI workspace is not evidence that the block is unsupported.
5. For a block workflow, discover supported formats with `get-vci-block-formats`.
6. Before synchronization, run `get-vci-block-status` for mapped objects when possible. If its mapping, format, or status no longer matches capability discovery, treat the evidence as stale and rediscover before synchronization.
   If a workspace file will be authored or modified, route its content through `plc-code-engineering`, run `validate-plc-code-artifact` for its exact format, and retain the project export as rollback evidence before workspace-to-project sync.
7. Choose the mapping or synchronization operation:
   - `export-vci-block` to export one PLC block and create its mapping.
   - `connect-vci-block` to map an existing workspace file to a PLC block.
   - `sync-vci-block` for one block.
   - `sync-vci-blocks` for a filtered block set.
   - `sync-vci-plc` for supported objects of a PLC.
8. Verify with `get-vci-block-status` or `list-vci-mappings`.

## V21.1 VCI Object Export

1. Use `doctor` for the active Portal release. Unified screen VCI export requires Portal V21.1 or later in the V21 line. Portal V21.1 supports this export with the V21 compatibility API.
2. Use `list-hmis` and `list-hmi-screens` to identify the exact Unified HMI software name and full screen path. Use an existing VCI workspace or create one at the intended repository root.
3. Run `get-vci-object-capabilities` with `workspace-name`, `object-kind=unified-screen`, `hmi-name`, and `screen-path`. Continue when `CanExport` is true. MCP lists the same tools across releases, and capability discovery checks the active release and selected workspace.
4. Run `export-vci-object` with the same target, the reported `file-format`, `confirm=true`, and a new or empty dedicated workspace subdirectory in `relative-directory`. For example, use `Screens/Overview`. The export creates a mapping in the open project. Review the package manifest and keep every file together, including any YAML libraries and JavaScript modules.
5. Verify the mapping with `get-vci-object-capabilities` or `list-vci-mappings`. The export does not save the project. On a V21 project opened in V21.1, follow the project save and release guidance in `basic-tia-interaction` before persisting changes.

If the workspace already contains a mapping with a screen name used in more than one HMI or screen group, review that mapping in Portal. Openness exposes the mapped screen name but cannot supply its full location.

The same commands accept the following additional exact targets. Pass `workspace-name` and the listed selectors.

| Object kind | Selectors | Siemens format |
| --- | --- | --- |
| `unified-tag-table` | `hmi-name`, `table-path` including the group path | `SimaticSD` |
| `unified-library-udt` | `library-type-path` relative to the project library Types folder | `SimaticSD` |
| `named-value-type` | `plc-name`, `unit-name`, `document-path` including any type groups and the `.nvt` suffix | `Document` |
| `plc-user-alarm-text-list` | `plc-name`, `text-list-name`, and `unit-name` for a list inside a software unit | `s7tl` |

Use the exact format returned by the capability check. An explicit `file-name` for a Named Value Type must include `.nvt`. Duplicate tag table and Named Value Type names can also make a mapping ambiguous.

Use an empty dedicated workspace for each PLC user alarm text list. Siemens returns the mapping and status at export but cannot recover the alarm target from the mapping later. An alarm mapping can also interfere with Siemens lookup of other mappings in the same workspace. The next capability check reports `MappingIdentityUnavailable`. Use `list-vci-mappings` to inspect the file and status, and use Portal to identify the engineering target.

## Connect Existing Unified Packages

1. For a screen, use the exact HMI software name and screen path. For a Unified HMI library UDT, use `list-library-types` with `library-scope=project` to find `library-type-path`.
2. Run `get-vci-object-capabilities` and use `connect-vci-object` when `CanConnect` is true. Pass the same target, `file-format=SimaticSD`, the existing `relative-directory` (or `.` for the root), the package base name in `file-name`, and `confirm=true`.
3. Keep the full screen package together, including JavaScript files declared in the screen YAML. For a library UDT, keep `.def.hmi.yml`, `.def.hmi.libinfo`, and `.def.hmi.libint` in the same directory.
4. Verify the new mapping reports `Equal`. A missing or changed companion can cause Siemens to create an incomplete mapping. The command removes a returned mapping if status verification fails. Check the workspace inventory before retrying a failed connection. Save the project separately.

## Named Value Type Inbound Sync

1. Create an exact `Document` mapping with `export-vci-object` and retain the original file. Use the same workspace, PLC, unit and `.nvt` document path for `sync-vci-object`.
2. Edit decimal integer values of existing members in a UTF-8 document containing one unpublished Named Value Type. Preserve the namespace, type name, base type, member names and order, attributes, and default.
3. Use `sync-vci-object` with `direction=workspace-to-project` and `dry-run=true`. Review the exact member changes and `PreviewSha256`.
4. Apply with `dry-run=false`, `confirm=true`, and `preview-sha256` from the reviewed dry run. Review a fresh preview if any source, project or mapping state changed.
5. Verify `Applied`, `Verified`, and the `Equal` mapping status. The toolkit independently reads the document back and compiles the software unit. Save the project as a separate lifecycle action.

## Unified Package and PLC Alarm Inbound Sync

1. On Portal V21.1 or later in the V21 line, use an existing mapping and the exact object selectors. For a PLC alarm list, supply `mapping-path` from `list-vci-mappings` as a workspace-relative `.s7tl` file. Change translations of existing entries and preserve the list identity, metadata, and ranges.
2. Review the package diff. Keep the complete exported representation for tag tables, including default properties. Run `sync-vci-object` with `direction=workspace-to-project` and `dry-run=true` and review the changed package files and `PreviewSha256`.
3. Apply with `dry-run=false`, `confirm=true`, and `preview-sha256` from the reviewed dry run. Require `Applied` and `Verified`. For a screen, tag table, or alarm list, also require an `Equal` mapping.
4. For a Unified library UDT, edit its definition YAML and preserve the two companion files. A verified import returns `DraftVersion` for the new `InWork` revision. The committed default keeps its original definition. Review the draft in Portal, where release is a separate action. Siemens can report `Unequal` while the draft is open.

## Direction Rules

Use `project-to-workspace` when the user's intent is backup, export, refresh files from TIA, or create source-controlled files.

Use `workspace-to-project` only when the user clearly wants to import file changes into TIA. Before doing so, inspect mappings/status, validate every changed artifact, prefer an exact block or narrow filter, and pass `confirm=true`. The commands reject implicit mapping creation in this direction; connect the exact file first.

Do not guess direction from vague words like "sync this" if both directions are plausible. Ask for direction or state the chosen direction when the user's wording is clear.

## Mapping Rules

Use `create-mapping` or `create-mappings` only when the user wants unmapped objects exported from TIA into the workspace. For workspace-to-project, unmapped file imports should be explicit through `connect-vci-block` or a user-confirmed mapping step.

Keep `relative-directory`, `file-name`, `file-format`, `block-type`, and `group-path` explicit when supplied. Avoid changing established workspace layout unless requested.

For the workspace root itself, pass `relative-directory=.`. An empty value fails required-parameter validation, and Siemens may reject a newly invented subdirectory until it is a valid workspace-relative target.

For broad syncs, use `filter-regex`, `block-types`, `scope`, and `include-skipped` to make the result reviewable.

For broad sync review, pass `output-path` to `sync-vci-blocks` or `sync-vci-plc`, or use the returned JSON artifact path when the result auto-spills. Keep sync results as JSON so per-item failures, skipped objects, and counters stay structured.

## Destructive Actions

Deleting a VCI workspace definition requires explicit confirmation with `confirm=true`. Confirm that the operation deletes the workspace definition in the project; do not imply it deletes or preserves filesystem contents unless the command result proves it.

## Verification

After project-to-workspace sync, verify that mapped objects report clean or expected status and that skipped unmapped items are intentional.

After workspace-to-project sync, require the post-sync status to be `Equal`, verify the affected block with `get-block-info` or `get-blocks`, and compile the PLC. VCI sync is not a multi-object atomic transaction; use exact/narrow mappings and retain exported baselines for recovery.
