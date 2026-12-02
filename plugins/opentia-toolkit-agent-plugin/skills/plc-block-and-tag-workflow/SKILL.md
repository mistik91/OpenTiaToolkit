---
name: plc-block-and-tag-workflow
description: Use for OpenTiaToolkit PLC workflows in Siemens TIA Portal, including PLC discovery, opening PLC software, software tree inspection, block/type/source import or export, PLC tag validation, export and CSV updates, cross-reference impact checks, watch tables, technology objects, alarm text lists, compile, guarded PLCSIM Advanced download, online status, online compare, and tag/DB/UDT member rename dry-run/apply workflows.
---

# PLC Block And Tag Workflow

## Overview

Use this skill for PLC software work through OpenTiaToolkit. Start with target discovery, preview any broad mutation, apply narrowly, then verify with reads, compile, and the guarded online/simulator loop when behavior or consistency may be affected.

For any request that generates or modifies PLC code, route through `plc-code-engineering` and run `discover-plc-code-capabilities` for every exact target. Do not select VCI, S7DCL, SCL, or SimaticML from language assumptions alone.

## Standard Workflow

1. Establish TIA context with `basic-tia-interaction` when the instance/project is not already proven.
2. Identify the PLC:
   - Use `list-plcs` when no exact PLC name was provided.
   - Use `open-plc` when a workflow needs PLC software access.
3. Inspect before changing:
   - `get-software-tree` for hierarchy.
   - `get-blocks` or `search-blocks` for candidate blocks.
   - `get-block-info` for a specific block.
   - `export-tags` when a tag round-trip, audit, or CSV handoff is involved.
   - `get-cross-references` for a concrete tag/block/type/source before rename, delete, or broad impact analysis.
   - `list-external-sources`, `list-watch-tables`, `list-technology-objects`, or `list-plc-alarm-text-lists` when the request touches those PLC surfaces.
   For large PLC discovery reads, pass `output-path` to `get-software-tree`, `get-blocks`, `search-blocks`, `export-tags`, `get-cross-references`, or list commands, or use the returned artifact path when the command auto-spills. Keep software trees as JSON and flat block/tag/xref/surface lists as CSV.
4. Choose the narrowest operation for the request.
5. Run dry-run or preview mode first when available.
6. Apply only after preview results match the user's intent.
7. Verify with focused reads and run `compile-software` after imports, deletes, or renames that may affect PLC consistency.
8. When a PLCSIM Advanced target is explicitly configured and the user wants runtime verification, close the loop with the guarded verification sequence below.
9. Save only when the user asked to persist or after an intentional successful mutation workflow.

## Import And Export

For backups or reviewable artifacts, prefer export before mutation:

- XML block export: `export-block` or `export-plc`.
- XML type export: `export-type` or `export-types`.
- SIMATIC SD documents: `export-block-as-docs` or `export-blocks-as-docs` when Siemens document format round-tripping is needed.
- Bulk `export-blocks-as-docs` traverses root and nested PLC block groups. Its case-insensitive `filter-regex` matches block names; invalid patterns fail before export. Output is flat, so colliding selected names are reported as failures without writing their documents. Check every target's result; one unsupported block does not prevent distinct supported blocks from exporting.
- Plain-text PLC source: `export-block-as-source` for SCL/STL-capable, non-protected blocks.
- PLC tag tables: `export-tags`, preferably with `output-path` for reviewable CSV.

For imports, keep paths and groups explicit:

- Use `import-block` / `import-blocks` for XML.
- Use `import-type` / `import-types` for UDT XML.
- Use `import-block-from-docs` / `import-blocks-from-docs` for `.s7dcl` + `.s7res`.
- For agent-authored or modified SIMATIC SD files, use `validate-plc-documents`, `plan-block-document-import`, review the state-bound plan, and `apply-block-document-import --confirm=true`; guarded apply reads back, compiles, and rolls back failures.
- Use `import-source --dry-run=true` before adding `.scl` or `.awl` external source files. Apply only with `dry-run=false` and `confirm=true`.
- Use `generate-blocks-from-source --dry-run=true` before generating blocks from an external source. At most one of `group-path` (blocks) or `type-group-path` (types) selects an existing subgroup; other declarations remain at their root. Preview checks the destination and matching Siemens API without generating. Apply only with `dry-run=false` and `confirm=true`, then verify the complete `get-software-tree` and compile. Use the PLC code transaction workflow for agent-authored sources.

After imports, run `get-blocks` or `get-block-info`, then compile when reasonable.

## PLC Surface Reads

Use the newer PLC surface commands instead of scraping broad tree output:

- `export-tags` writes all PLC tags across tag tables, including data type, logical address, and comment when available.
- `get-cross-references --name <tag-or-block>` answers impact questions such as "who uses this?" and should be run before concrete rename/delete operations when a named object is involved.
- `list-external-sources` shows imported PLC source files.
- `list-watch-tables` shows PLC watch and force tables.
- `list-technology-objects` shows motion/technology objects.
- `list-plc-alarm-text-lists` shows user and system lists at the PLC root and in software units, including their IDs and range kinds.

Treat cross-reference output as impact-analysis evidence, not as permission to mutate by itself. If it returns many rows, prefer `output-path` and summarize the key blocks/tables before proceeding.

## Portable PLC alarm text lists

1. Verify the project and run `list-plcs` and `list-plc-alarm-text-lists`. Choose an exact user list with `plc-name` and `text-list-name`. Add `unit-name` for a software-unit list.
2. Use `export-plc-alarm-text-list` to write the native `.s7tl` file. Check `capabilities.plcAlarmTextDocuments.available` on the native V21.1 worker. Export all cultures for translation updates.
3. Keep the list name, ID, range kind, comments, entry ranges and culture keys. Edit values in the `entry` maps and preserve Siemens substitution tokens.
4. Preview `import-plc-alarm-text-list` on the exact destination. `mode=create` checks name and ID conflicts. `mode=update-translations` reviews text changes on the matching list. All document cultures must be active in the destination.
5. Apply with `confirm=true`, `dry-run=false` and the same session's `preview-sha256`. Include the preview's `review.baseHash` as `base-hash` for updates. Re-export and compile the PLC to verify the change. Save explicitly when requested.

Use [the VCI workflow](../vci-sync-workflow/SKILL.md) when the user asks to synchronize an existing mapping. The standalone document can be used after reconnecting with a fresh preview.

## Verification Loop

Use the online/simulator loop after intentional PLC software changes when the user wants behavior-oriented verification and a PLCSIM Advanced target is already configured:

For agent-generated code that needs deterministic stimulation and assertions, use `plc-behavior-verification` instead of assembling this loop manually. The generic loop below is for inspecting an intentional retained change; it does not create reusable behavioral evidence.

1. Run `compile-software --plc-name <name>` and stop on compile errors.
2. Run `download-software --plc-name <name> --to-simulator=true` first as a dry-run.
3. Apply only with `download-software --plc-name <name> --to-simulator=true --dry-run=false --confirm=true`.
4. For fail-safe projects, prefer `--only-changes=true`; Siemens Openness may reject full fail-safe software loads even when safety access and PLCSIM Advanced are configured.
5. Run `get-online-status --plc-name <name>` to confirm the target is online.
6. Run `compare-software --plc-name <name>` or pass `output-path` for a durable JSON diff artifact.

Treat `start-cpu` and `stop-cpu` as optional guarded follow-ups. Some TIA Portal online providers expose connection state but no CPU RUN/STOP operation through Openness; report the structured not-supported result instead of trying an unsafe workaround.

## Tag Modification

Use `modify-tags` for explicit `create`, `update`, `delete`, and `replace` operations. Prefer inline JSON `operations` for precise agent-driven changes and `input-path` for reviewed JSON or CSV batches. Start with `dry-run=true`, require exact selectors that resolve to one tag, and review every planned before/after snapshot.

After a clean preview, apply any `modify-tags` mutation by reusing the exact same operation set with `dry-run=false` and `confirm=true`. Do not omit confirmation for `create` or `update`, and do not repeat an unchanged preview merely to recover from a missing confirmation argument.

For a logical-address update, use the exact supported fields `match.tagTable`, `match.name`, `match.logicalAddress`, and `set.logicalAddress`. Bind all three observed match fields when they are available. Do not substitute aliases such as `table`, `tagTableName`, or `address`; unknown match fields can be ignored and silently weaken the selector.

When a tag batch is one gate in a coordinated multi-domain change, complete every required domain preview before the first apply. If any preview fails, apply none of the staged domains; do not turn a schema-error retry into permission to mutate.

Use `replace` when the intent is to delete and recreate a tag so stale PLC references are exposed. Do not infer page-number, base-name, address-shift, table-selection, or auto-suffix behavior; inspect tags and encode the intended operations explicitly.

Over MCP, `modify-tags` reports operation-level progress and can be cancelled cooperatively between operations and before TIA write calls. For long batches, check `operation-status` before retrying and use `cancel-operation` when the user wants to stop.

If safety program access is required, place a password supplied for this task in a process environment variable and pass only its name through `safety-password-env`. Do not place passwords in command arguments, files, logs, or retained configuration.

## Native PLC tag validation

For existing global PLC tags, check `data.validation.plcTags.available` in the `capabilities` response. When available, run `validate-plc-tags` with the exact PLC name or path from `list-plcs`. Supply `table-path` for a root or grouped table and `tag-name` for one tag. Read `data.summary.verdict`, the coverage counts, and both Siemens check states. If the result includes `data.artifact.outputPath`, read the findings from that report. Use this check after applying a tag batch when requested, then compile when the workflow needs PLC build verification.

## Rename Workflows

Always preview broad renames:

- `find-replace-tags` with `dry-run=true`.
- `find-replace-db-members` with `dry-run=true`.
- `find-replace-udt-members` with `dry-run=true`.

Use `target-blocks` or `target-types` when the user intended a limited scope. Use `substring-match=true` only when the user explicitly wants substring replacement, and prefer specific patterns over short generic strings.

When a rename targets a concrete tag, block, DB member container, UDT, or source name, run `get-cross-references` first and include the impact summary in the preview.

For broad rename previews, prefer `output-path` so `find-replace-tags`, `find-replace-db-members`, and `find-replace-udt-members` write tabular CSV rows. If omitted, large rename results auto-spill to CSV artifacts once inline JSON would exceed the toolkit threshold.

Over MCP, the find/replace commands report item progress and can be cancelled cooperatively between processed tags or members and before TIA write calls.

After applying renames, verify candidate objects and compile the PLC. If the preview shows ambiguous matches, stop and ask for a narrower mapping or scope.

## Deletions

Use `delete-blocks` first as a preview by omitting `confirm` or using `confirm=false` when supported by the active tool. Apply with `confirm=true` only after the user has explicitly approved the matched block set.

After deletion, run `get-blocks` and compile.

## Failure Recovery

If a PLC command reports missing or ambiguous PLC names, list PLCs and choose only an exact or unambiguous match.

If compile fails after a mutation, report the compile diagnostics and do not save over the project unless the user explicitly asks to keep the current state.
