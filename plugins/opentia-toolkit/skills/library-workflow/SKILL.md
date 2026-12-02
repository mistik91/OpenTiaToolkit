---
name: library-workflow
description: Use for OpenTiaToolkit Siemens TIA Portal library workflows, including project or global library master copies, native V21.1 library translation workbooks, Unified HMI assets, type versions, and library update checks.
---

# Library Workflow

## Overview

Use this skill when the user wants to inspect or reuse TIA Portal project libraries or global libraries through OpenTiaToolkit. Prefer approved library assets before creating new PLC blocks, UDTs, HMI faceplates, graphics, or scripts from scratch.

Keep this workflow read-first. Library commands can reveal company standards; mutation commands must stay gated by dry-run and confirmation.

## Standard Workflow

1. Establish TIA context with `basic-tia-interaction` when the instance/project is not already proven.
2. Identify the library scope:
   - Use `library-scope=project` for the current project library.
   - Use `library-scope=global` for an open global library.
3. For global libraries:
   - Run `list-global-libraries` first when the available library name/path is unknown.
   - Open user or default Siemens libraries with `open-global-library --path "<path>" --read-only=true --confirm=true`. Read-only protects the library file; opening it still changes the portal session and requires explicit confirmation through MCP.
   - Close user global libraries with `close-global-library` when finished.
4. Browse before selecting:
   - `list-master-copies` for reusable objects.
   - `list-library-types` for UDTs, faceplates, scripts, graphics, and other typed library assets.
   - `get-library-type-versions` for a selected type path, including nested paths such as `UDT/MyTIMER/T_MyVALVE`.
5. Run `check-library-updates` before any update or harmonization workflow. Report outdated instances before mutating.
6. For PLC block groups, use `copy-from-master-copy` after matching the source and destination. For a Unified asset, follow [Unified master copies](#unified-master-copies).
7. Verify with the narrowest read after any apply, and compile PLC software if PLC blocks or UDTs were imported or copied.

## Library Selection

Project library is the default when the user says "the project library" or asks for project-standard UDTs/types.

User global libraries are usually `.al21` files, for example `E:\Documents\Automation\TestLibrary\TestLibrary.al21`. Open them read-only unless the user explicitly asks to edit the library itself.

Siemens System/Corporate global libraries may be returned by `list-global-libraries`. They can be opened by matching `GlobalLibraryInfo` name/path, but Siemens owns their lifecycle; closing them may be a host-managed no-op. Some System libraries expose master copies but no `TypeFolder`, so an empty type list is valid.

## Master Copy Safety

Do not assume every master copy is PLC-compatible.

A successful `copy-from-master-copy` dry run proves source-path and target-group resolution, not source-domain compatibility or collision safety. Establish compatibility independently and inspect existing target objects before applying; do not infer permission to overwrite from the dry-run success message.

- PLC block/type master copies can be candidates for `copy-from-master-copy` into PLC block groups.
- HMI graphics, controls, faceplates, and screen assets should not be applied to PLC block groups.
- If a master copy looks HMI-oriented and the only available apply target is PLC software, stop after read-only discovery or dry-run and explain the mismatch.

When copying to PLC software:

```text
copy-from-master-copy --library-scope=global --global-library="<name>" --master-copy-path="<folder/item>" --plc-name="<plc>" --dry-run=true
```

Apply only after explicit approval:

```text
copy-from-master-copy --library-scope=global --global-library="<name>" --master-copy-path="<folder/item>" --plc-name="<plc>" --dry-run=false --confirm=true
```

## Grouped PLC Copy Verification

For a copy into a PLC user group, verify the exact group and created identity with `get-software-tree`. Compile the newly copied PLC software before XML payload readback: TIA can reject XML export of a just-copied, not-yet-compiled block. Stop on compile errors; on success, use `export-block --block-name="<created leaf name>" --export-path="<xml path>"` for recursive XML readback and inspect its identity and implementation.

Distinguish that compile prerequisite from lookup scope. Current flat `get-blocks`/`get-block-info` reads and the precheck in `export-block-as-source` inspect root blocks only, so a grouped block can be reported missing even after a successful copy. An XML export rejection before compilation does not prove grouped XML export is unsupported. Do not repeat the copy or pass a guessed group path as the block name; verify the tree and compile, then retry the same known leaf export if appropriate.

## Unified master copies

Check `capabilities.hmiMasterCopies.available` on the selected native V21.1 worker. Use `list-master-copies` for the library entry path and its top-level contents. Siemens sometimes reports an opaque type or a legacy WinCC type for a Unified asset. Check the exact destination and the native result before relying on the copy.

- Use `create-hmi-master-copy` for capture and `copy-hmi-from-master-copy` to place the object in an exact engineering collection. A tag needs its table path and a script function needs its module name.
- Use `copy-library-master-copy` to transfer an entry between libraries. Open a user global destination in write mode and save it explicitly in TIA when requested.
- Start with dry-run. Verify the exact source, object kind, and destination. Apply only when `review.canApply` is true, using `dry-run=false`, `confirm=true`, and the `preview-sha256` from the same session.
- For recipe types, verify the instance binding and restore required engineering presets with the [Unified recipe workflow](../hmi-unified-agent-editing/references/master-copies-and-recipes.md).

## UDT And Type Workflows

Use library types for UDT discovery and version selection:

```text
list-library-types --library-scope=global --global-library="TestLibrary" --folder-path="UDT" --output-path="<types.json>"
get-library-type-versions --library-scope=global --global-library="TestLibrary" --type-path="UDT/MyVALVE"
```

For nested UDT folders, pass the full path exactly as returned by `list-library-types`.

Before changing a project that already contains library-managed instances, run:

```text
check-library-updates --library-scope=global --global-library="<name>" --include-up-to-date=false
```

## Library translation workbooks

1. Check `capabilities.libraryTextExchange.available` on the native V21.1 worker. Resolve the exact library, object kind and path. For a type, check its released default version with `get-library-type-versions`.
2. Run `export-library-texts` for one `object-kind=type` or `object-kind=master-copy`. Pass `object-path`, the active `source-culture` and `target-cultures`, and a new `output-path` directory. Keep `LibraryTexts.xlsx` beside `manifest.json`.
3. Edit a copy of the workbook. Preserve both sheets, internal IDs, paths, source text and substitution metadata. Edit literal target-language cells in **User Texts**. Retain placeholders and leave unchanged translations intact.
4. Preview `import-library-texts` with the exact same library object, the original `manifest-path`, and the edited `input-path`. Use a writable user global library for global import. On a stale baseline, get a fresh export and reconcile the edits.
5. Apply with `dry-run=false`, `confirm=true`, and the reviewed `preview-sha256` in the same session. Check `verified` and re-export the exact object. Run `save-project` for a project library or save the user global library in TIA Portal. Version increment and updating placed instances use separate library operations.

## Artifacts

Use `output-path` for broad library lists. `list-library-types` and `list-master-copies` write JSON artifacts. If the command auto-spills a large result, read `data.outputPath` before choosing an asset.

## Failure Recovery

If a global command reports the library is not open, run `list-global-libraries`, then `open-global-library` with the exact name or path.

If a type path returns no versions, rerun `list-library-types` and use the exact `path` value.

If update checks return zero messages, report that no outdated instances were found; do not treat it as failure.

If a library command fails because no project is open, use `basic-tia-interaction` to reconnect and verify `list-projects` or `get-project-info` before retrying.
