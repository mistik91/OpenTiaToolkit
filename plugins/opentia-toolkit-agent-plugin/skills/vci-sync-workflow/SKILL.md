---
name: vci-sync-workflow
description: Use for OpenTiaToolkit VCI workspace and mapping inspection, PLC block synchronization, and V21.1 object package workflows for Unified screens, HMI tag tables, library UDTs, Named Value Types, and PLC alarm text lists.
---

# VCI Sync Workflow

## Overview

Establish the intended project with `basic-tia-interaction`. Choose `project-to-workspace` when TIA supplies the content and `workspace-to-project` when the user wants file changes imported into TIA. Resolve ambiguous sync direction before applying changes. Keep the connected project, mapping, and baseline package available for verification.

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

## V21.1 VCI Object Packages

Check `doctor` for `portalRelease`. The object commands require V21.1 or a later V21-line release. The V21 compatibility worker supports the verified workflows on V21.1. Workspace and PLC block commands have their own routing. The shared MCP catalog lists the object tools on V21, where their runtime checks reject the operation.

Pass `workspace-name` and the exact selectors to `get-vci-object-capabilities`. Use `CanExport` or `CanConnect`, the returned `FileFormats`, and `UnavailableReason` for export and connect. Use the mapping inventory and the supported directions below for sync. If the mapped name is ambiguous, identify the target in Portal before proceeding.

| Object kind | Selectors | Format | Connect | Sync through an existing mapping |
| --- | --- | --- | --- | --- |
| `unified-screen` | `hmi-name`, full `screen-path` | `SimaticSD` | Matching package | Both directions. Refresh requires the same package file names on both sides. |
| `unified-tag-table` | `hmi-name`, full `table-path` | `SimaticSD` | Unsupported | Workspace to project |
| `unified-library-udt` | `library-type-path` relative to the project library Types folder | `SimaticSD` | Matching package | Workspace to project into a new draft |
| `named-value-type` | `plc-name`, `unit-name`, `document-path` including groups and `.nvt` | `Document` | Unsupported | Workspace to project for existing decimal member values in one unpublished type |
| `plc-user-alarm-text-list` | `plc-name`, `text-list-name`, and `unit-name` for a software-unit list | `s7tl` | Unsupported | Workspace to project for existing translations using a same-session export mapping |

Use `list-hmis` and `list-hmi-screens` for a screen and `list-library-types` with `library-scope=project` for a library UDT.

### Export and connect

- Export any of the five kinds with `export-vci-object`, the exact target, returned format, `confirm=true`, and a new or empty workspace subdirectory. An explicit Named Value Type `file-name` includes `.nvt`. For each PLC alarm list, export into a dedicated empty workspace.
- Connect only a complete screen or library UDT package that matches the project. Use `connect-vci-object` with `file-format=SimaticSD`, the existing `relative-directory` or `.` for the workspace root, the base `file-name`, and `confirm=true`.
- Verify `Mapping.Status=Equal` and keep the manifest and every companion file. Screen packages can include script, text, and font files. Library UDT packages contain `.def.hmi.yml`, `.def.hmi.libinfo`, and `.def.hmi.libint`. After a failed export or connection, inspect the mapping inventory and package directory before retrying.

### Preview and apply

Review the diff and run `sync-vci-object` with the exact target, direction, and `dry-run=true`. Review `Changes` and `PreviewSha256`. Apply with the same arguments, `dry-run=false`, `confirm=true`, and the reviewed `preview-sha256`. A source, target, mapping or session change requires a new preview.

- For a **tag table**, preserve the complete exported representation, including defaults. Siemens may retain a tag omitted from the source. A mismatch during independent readback triggers rollback.
- For a **Named Value Type**, preserve the declarations, member names and order, and default in the UTF-8 document. The toolkit compiles the selected unit and verifies restoration if it rolls back after a compile failure.
- For a **PLC alarm text list**, keep the same toolkit session from export through apply. Pass the exact workspace-relative `mapping-path` from `list-vci-mappings`. Change existing translations and preserve identity, languages, metadata and ranges. `MappingIdentityUnavailable` describes Siemens inventory. The toolkit uses the same-session binding from export to authorize import.
- For a standalone **PLC alarm text document**, including transfer between projects, follow the [PLC alarm text-list workflow](../plc-block-and-tag-workflow/SKILL.md#portable-plc-alarm-text-lists).
- For a **library UDT**, edit the definition YAML and retain both companions. Resolve any existing `InWork` revision first. Review `DraftVersion` and the committed default with `get-library-type-versions`. Siemens can report `Unequal` while the verified draft is open. Release the draft separately in Portal if the user wants to publish it.

For other completed object syncs require `Applied=true`, `Verified=true`, and `Mapping.Status=Equal`. A verified no-op reports `Applied=false`. If rollback is verified, check comparison status in Portal before retrying. If rollback cannot be verified, retain and inspect the recovery path from the error. Save the project separately and check the save rules in `basic-tia-interaction`.

MCP checks the resolved package path against `OPEN_TIA_MCP_ALLOWED_ROOTS` and input sizes against `OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES`. Screen refresh apply also requires `OPEN_TIA_MCP_ALLOW_FILE_OVERWRITE=true` in the selected MCP client, alongside explicit confirmation.

## PLC Block and Bulk Mapping Rules

Read the shared [PLC code format contract](../plc-code-engineering/references/format-contract.md) before syncing authored PLC code. For inbound PLC changes, validate each artifact, inspect mapping status, use an exact block or narrow filter, and pass `confirm=true`.

Use `create-mapping` or `create-mappings` only when the user wants unmapped objects exported from TIA into the workspace. For workspace-to-project, unmapped file imports should be explicit through `connect-vci-block` or a user-confirmed mapping step.

Keep `relative-directory`, `file-name`, `file-format`, `block-type`, and `group-path` explicit when supplied. Avoid changing established workspace layout unless requested.

For the workspace root itself, pass `relative-directory=.`. An empty value fails required-parameter validation, and Siemens may reject a newly invented subdirectory until it is a valid workspace-relative target.

For broad syncs, use `filter-regex`, `block-types`, `scope`, and `include-skipped` to make the result reviewable.

For broad sync review, pass `output-path` to `sync-vci-blocks` or `sync-vci-plc`, or use the returned JSON artifact path when the result auto-spills. Keep sync results as JSON so per-item failures, skipped objects, and counters stay structured.

## Destructive Actions

Deleting a VCI workspace definition requires explicit confirmation with `confirm=true`. Confirm that the operation deletes the workspace definition in the project; do not imply it deletes or preserves filesystem contents unless the command result proves it.

## PLC Block and Bulk Verification

After project-to-workspace sync, verify that mapped objects report clean or expected status and that skipped unmapped items are intentional.

After workspace-to-project sync, require the post-sync status to be `Equal`, verify the affected block with `get-block-info` or `get-blocks`, and compile the PLC. VCI sync is not a multi-object atomic transaction; use exact/narrow mappings and retain exported baselines for recovery.
