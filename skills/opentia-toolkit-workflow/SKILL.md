---
name: opentia-toolkit-workflow
description: Use as the general OpenTiaToolkit router skill for Siemens TIA Portal automation requests. Use when a task mentions OpenTiaToolkit, TIA Portal, Openness, PLCs, Unified HMI, discrete alarms, hardware configuration, AutomationML, VCI synchronization, project/device discovery, trend logging, or repo development and the correct specialized workflow is not already obvious.
---

# OpenTiaToolkit Workflow

## Overview

Use this skill as the entry point for OpenTiaToolkit work. Its job is to classify the request, establish a proven TIA Portal project context, choose the right specialized skill, and enforce shared safety rules before any mutation.

Keep this skill thin. After routing, follow the specialized skill or the MCP tool guidance instead of duplicating command details here.

## Routing

1. Establish the request domain:
   - TIA instance, project lifecycle, devices, PLC/HMI target discovery: use `basic-tia-interaction`.
   - Unified HMI screens, tag tables, WinCCML exchange, V21.1 Unified master copies, or engineering recipes: use `hmi-unified-agent-editing`.
   - For Hardware Declaration Data or a hardware round trip, use `hardware-configuration-workflow`. Run `inspect-hardware-declaration` offline. Check the installed command catalog before using the analysis commands. For two packages use `compare-hardware-declaration`. For per-device routes and skipped equipment use `analyze-hardware-compatibility`. Neither authorizes import. For GSDML, check for the optional `gsdml-path` parameter to compare a local profile. GSDML declaration import remains blocked. For a new station layout only, see the hardware skill’s `create-gsd-layout` patch workflow. Native V21.1 supports `export-hardware-declaration` and guarded `import-hardware-declaration`. For a native export, stop on proxies or incomplete coverage even if Siemens reports success. For an authorized new CPU 1511-1 PN V2.9 requiring credentials, check for `import-and-provision-plc` before ordinary import. Use only a public credential pair GUID. Preview eligible imports before applying and verify the transaction outcome. Use a separate authorized `compile-device` call for hardware diagnostics and report any compiler errors independently.
   - AutomationML AR APC inspection, preview, or reconciliation: use `hardware-configuration-workflow`.
   - Station compilation and hardware diagnostics, generic catalog, module/submodule, PROFINET, IO address, Startdrive telegram, GSD/GSDML parameter, or `apply-hardware-patch` work: use `hardware-configuration-workflow`.
   - PLC blocks, types, source files, PLC software compilation, import/export, tags, cross-references, watch tables, technology objects, alarm text lists, CSV tag updates, or find/replace rename work: use `plc-block-and-tag-workflow`.
   - PLC code generation or modification in LAD, SCL, S7DCL/S7RES, external source, or SimaticML: use `plc-code-engineering` after target discovery.
   - WinCC Unified discrete-alarm discovery, exact reads, create/update JSON applies, or guarded deletion: use `hmi-discrete-alarm-workflow`.
   - Unified HMI trend logging, logging tags, data logs, or bulk logging configs: use `hmi-trend-logging-workflow`.
   - Project/global library browsing, master copies, library translation workbooks, library types, UDT versions, update checks, or approved asset reuse: use `library-workflow`.
   - Version Control Interface workspace, mapping, status, export/connect/sync work: use `vci-sync-workflow`.
   - Project Server, Multiuser local sessions, markings, conflicts, save/check-in, or stale-session recreation: use `multiuser-collaboration-workflow`.
   - Project languages, internationalization, translation export/import, project text workbooks, `list-project-languages`, `export-texts`, or `import-texts`: use this skill plus `basic-tia-interaction`.
   - OpenTiaToolkit repo changes, tests, docs, plugin packaging, or skill packaging: use `opentia-dev-workflow`.
   - Declarative multi-step PLC/HMI/hardware outcomes, `validate-blueprint`, `plan-blueprint`, or `apply-blueprint`: use `engineering-blueprint-workflow` after target discovery.
2. If live TIA context is needed and not already proven in the current turn, use `basic-tia-interaction` before the domain workflow.
3. If several domains are involved, order them by dependency. For example: session selection, hardware discovery, PLC changes, HMI changes, compile/save verification.
4. Ask only for information that cannot be discovered safely: ambiguous project among multiple open instances, missing project path, unclear PLC/HMI target, or destructive confirmation.

## Shared MCP Rules

Keep OpenTiaToolkit MCP calls serial. If the server reports an active operation or a client timeout hides a result, call `operation-status` to inspect the active operation and latest progress, then wait for the in-flight operation to finish and verify the target state before retrying. Use `cancel-operation` for cooperative cancellation when a tool supports it, and reserve `reset-session` for recovery when the MCP gate or TIA attachment must be discarded. Reset waits for active calls to finish. During a hardware declaration import, wait for the final transaction result even after a timeout. Do not force a restart while the import is active. If the result is lost, treat the outcome as unknown and inspect the project before any retry or save. For other operations, if reset fails because a vendor call remains stuck, restart the MCP process before issuing another TIA command. PLC batch tag commands (`modify-tags`, `find-replace-tags`, `find-replace-db-members`, and `find-replace-udt-members`) report item progress and honor cancellation between items and before TIA write calls.

Prefer read-only discovery before mutation:

```text
list-instances -> connect-instance/connect-portal -> list-projects/get-project-info -> list devices/targets -> focused domain operation
```

Do not call `open-project` before connecting to TIA Portal. Do not conclude that no project is open from a connect response alone; verify with `list-projects` or `get-project-info`.

Use exact command argument names from the tool schema. For CLI-shaped examples, use kebab-case such as `plc-name`, `hmi-name`, `screen-path`, `dry-run`, and `confirm`.

Large MCP results may return a compact artifact manifest instead of the full payload. When `data.InlineOutputSuppressed` or `data.inlineOutputSuppressed` is true, use the returned `OutputPath` or `outputPath` and format to read the full result before continuing. Compare file contents because paths can change between calls. Domain commands choose task-appropriate formats: CSV for tabular rows such as HMI tags, PLC block lists, hardware addresses, VCI mappings, and PLC rename/update previews; JSON for hierarchical snapshots such as HMI screens, hardware trees, and software trees.

## Mutation Defaults

Use dry-runs, previews, or status reads according to the command's workflow.

- `apply-hardware-patch`: start with `dry-run=true`.
- `apply-hmi-screen-json-patch` and `apply-hmi-screen-json-edit` run one preflight on an authorized Apply by default. Use a separate `dry-run=true` for a requested or required review. Keep the `base-hash` filters stable and use `hmi-unified-agent-editing` for the optional bypass.
- `import-hmi-json`: dry-run, warning blocking, and clean preflight default to safe values. Apply only with `dry-run=false`, `apply=true`, and `confirm=true` after reviewing the dry-run result; backup also defaults to true on apply.
- `create-hmi-tag-table`, `create-hmi-tags`, and `import-hmi-tags`: start with `dry-run=true`. Verify the exact table path and review existing names before applying with `dry-run=false` and `confirm=true`. Replacing tags with WinCCML also requires `overwrite=true`.
- `create-hmi-trends`, `remove-hmi-logging-tags`, `delete-hmi-data-logs`: start with `dry-run=true`.
- `apply-unified-discrete-alarms` and `delete-unified-discrete-alarm`: start with `dry-run=true`, retain exact names and fresh canonical hashes, and follow `hmi-discrete-alarm-workflow` before applying.
- `import-texts`: start with the default `dry-run=true`; apply project text workbook changes only with explicit user intent and `dry-run=false`.
- `import-plc-alarm-text-list` and `import-library-texts`: check the native V21.1 capability and preview the exact target. Apply with `dry-run=false`, `confirm=true`, and the same session's reviewed `preview-sha256`.
- `copy-from-master-copy`: start with `dry-run=true`; apply only with `dry-run=false` and `confirm=true` after confirming the master copy matches the target domain.
- `create-hmi-master-copy`, `copy-hmi-from-master-copy`, `copy-library-master-copy`, and `apply-hmi-parameter-set-patch`: check the native V21.1 capability and preview first. Apply with `dry-run=false`, `confirm=true`, and the reviewed `preview-sha256` in the same session.
- `import-source`, `generate-blocks-from-source`: start with `dry-run=true`; apply only with `dry-run=false` and `confirm=true`, then verify with `get-block-info`/`get-blocks` and `compile-software`.
- `modify-tags`, `find-replace-tags`, `find-replace-db-members`, `find-replace-udt-members`: start with `dry-run=true`.
- Deletions require explicit confirmation from the user or an explicit `confirm=true` request.

Prefer backups for HMI applies and disposable project copies for broad hardware/PLC/HMI mutation workflows. Save the project only when the user asked to persist changes or the workflow clearly requires persistence after successful verification.

For project-level backup/rollback, prefer `archive-project` before risky mutation sessions and `retrieve-project` when a disposable copy or rollback is needed. Run `save-project` before `archive-project` because TIA Portal refuses to archive projects with unsaved changes.

## Project Texts And Languages

For translation or internationalization workflows, establish the TIA instance and open project first, then discover the export scope:

```text
list-instances -> connect-instance/connect-portal -> list-projects/get-project-info -> list-project-languages -> list-devices/list-hmis -> export-texts --objects <device-or-device-item> -> import-texts
```

Use `list-project-languages` before export/import so source and target cultures are based on the actual project language settings. `export-texts` requires an explicit `objects` scope; Siemens Openness rejects empty scope and can reject broad mixed device sets that contain objects without project text support. Prefer a known text-bearing HMI or device item such as a Unified HMI target, and retry with a narrower object if Siemens reports the object does not support text export.

Project text export writes a Siemens `.xlsx` workbook artifact. Treat `import-texts` as a mutation command: keep the default `dry-run=true` for validation, and use `dry-run=false` only after the user confirms the workbook should be imported. Verify after import with `get-project-info`, another targeted export, or a domain read that reflects the changed text.

## Verification

After a read-only task, report the discovered target and relevant result.

After a mutation, verify through the narrowest available read:

- Project/session changes: `portal-status`, `list-projects`, or `get-project-info`.
- PLC changes: `get-blocks`, `get-block-info`, `get-software-tree`, `export-tags`, `get-cross-references`, relevant source/tag/rename result, and compile when appropriate.
- Library workflows: `list-master-copies`, `list-library-types`, `get-library-type-versions`, or `check-library-updates`.
- Project text workflows: `list-project-languages`, `get-project-info`, a targeted `export-texts`, or `import-texts` dry-run/summary.
- HMI screen changes: fresh screen snapshot, item properties, `VerifiedScreen`, or `hmi-status`.
- Unified discrete-alarm changes: fresh `get-unified-discrete-alarm` or `list-unified-discrete-alarms` canonical snapshots and hashes.
- Hardware changes: `get-hardware-tree`, `get-hardware-io-addresses`, `get-hardware-networks`, `audit-hardware-tag-mappings`, or parameter reads.
- VCI changes: use `get-vci-block-status` for PLC blocks. For VCI object sync, check `Verified` and mapping status, or inspect `DraftVersion` for a Unified library UDT. Use `list-vci-mappings` for mapping inventory.

Report any safety block exactly enough for the user to act, especially online-mode blocks, stale hashes, ambiguous targets, active references, or destructive-operation confirmation requirements.
