---
name: hardware-configuration-workflow
description: Use for OpenTiaToolkit generic Siemens TIA Portal hardware automation, including station compilation and hardware diagnostics, offline hardware declaration inspection, comparison and compatibility analysis, GSDML slot comparison and new station layout reconstruction, native V21.1 transactional hardware declaration import and YAML export, AutomationML AR APC reconciliation, greenfield project/device bootstrap, hardware catalog lookup, module or submodule plugging, device tree target paths, PROFINET identity and network wiring, IO address assignment, Startdrive telegram changes, GSD/GSDML parameter reads or writes, and apply-hardware-patch dry-run/apply workflows.
---

# Hardware Configuration Workflow

## Overview

Use this skill for generic TIA hardware operations through OpenTiaToolkit. The safest pattern is discover, build a guarded patch, dry-run transactionally, apply only after a clean dry-run, then verify with focused reads.

Device-specific catalog IDs and GSD parameter byte meanings belong in project instructions or device-specific skills, not in this generic workflow.

## Offline hardware comparison and compatibility

Check the installed command catalog. Both analysis commands work offline with either worker. For a live project use a fresh, authorized export first. Keep each YAML with its original lock and manifest. Use absolute paths.

- Run `compare-hardware-declaration` with baseline `source-path` and candidate `comparison-path`. Check both provenance reports, declaration equality, name mappings and byte equality separately. Check counts and truncation. Review changed rows locally by line, especially opaque parameter changes. Never infer matching credentials or complete coverage from equal YAML.
- Run `analyze-hardware-compatibility` with `source-path`. Report `nextStep`, blockers, route counts, declared and omitted devices and all applicable reasons. Stop on `inspectionOnly`. For `rejectedLayoutOnV211Hotfix1`, report the station and slot from `blockers`. Avoid generalizing a failed layout to other stations or firmware. Review unknown coverage and retain original archives. A matching head, catalog review suggestion or `matchesProvisioningCpu` flag cannot approve a write. GSD layouts and drive telegrams need separate workflows.
- Neither report qualifies the installed catalog, target project, safety or compiler. Use a separate import preview only for an eligible package. Do not remove unsupported rows to make the package eligible.

## Hardware declaration round trips

1. Keep the original archive. Confirm the native V21.1 profile with `doctor` and check the available command schemas. Work on disposable copies. Capture `list-devices`, `get-hardware-tree`, `get-hardware-io-addresses` and `get-hardware-networks` before export.
2. Follow the export and inspection steps below. For a whole-project hardware round trip, stop on proxies, a missing or stale manifest, partial or unknown coverage, skipped devices or a device count mismatch, even on Siemens success. Preserve the package and log. Check fresh source reads after a refusal. Never strip unsupported equipment to make the package pass.
3. Preview the unchanged package against a separate, empty test project. Follow the guarded import procedure only if eligible and authorized. Compare all four reads with the source and compare re-exported YAML, lock file and manifest byte for byte. Read the actual artifacts when a response gives a file path.
4. Report import, compilation and persistence separately. With explicit authorization, save the disposable target and verify the same reads and files after reopening in a fresh session. Record compiler errors and warnings even if all comparisons pass. Limit conclusions to the tested configuration.

## Mixed-project limits

The additive import workflow requires a complete target export. Generic device and tree reads can miss ungrouped devices. Reconcile them with the export inventory and network memberships. Stop on coverage gaps, ambiguous identity or unresolved IO ownership. An IO system name can be shared by multiple systems. Check its number and controller interface. A repeated logical path needs physical container and slot evidence. Never treat an unresolved range as free.

The repository’s scoped ET 200MP experiment covers one disposable fixture with a disconnected failsafe peer. It provides no CLI or MCP write capability. Never use a matching snapshot, `CanPlugNew` result or `QualifiedForExperiment` flag to bypass import checks or infer safety settings or credentials.

## Hardware declaration inspection

For a local declaration, check that the installed worker lists `inspect-hardware-declaration`. If unavailable, report the version gap. Otherwise call `inspect-hardware-declaration` with the absolute path to the `.yml` or `.hwl.yml` file as `source-path`. No connection is needed. Keep same-base companions beside it. Stop on malformed or mismatched locks. Never pass a malformed lock to Siemens. Review diagnostics, safety and protection flags, controller ownership and unassigned addresses. Flag repeated GSDML slots for catalog review. Never remove entries to suppress a warning. Report partial or unknown source coverage explicitly. Offline validity cannot establish importability, safety or compile readiness.

For GSDML, check the inspection schema for `gsdml-path`. If the parameter and a matching XML file are available, pass one explicit local path per run. Never resolve a filename from YAML automatically. Check `data.gsdmlAnalysis.sha256` against the intended profile and review each station’s slots. Track completed profiles across runs because `otherFiles` lists all other declared profiles each time. Report any profiles left unchecked. Compare `UsedInSlots` defaults and `FixedInSlots` fixed modules with declaration paths and `multipleDeclarations`. Flag `differentModule` for IO width review. Even `sameModule` can collide during import. `catalogOnly` can indicate automatic population and `noCatalogDefault` cannot prove a slot is allowed. Preserve the source. Never strip modules or use a DAP-only import as a workaround. GSDML declaration import remains blocked.

## Failsafe and protected declarations

Read `safety` on export or inspection and `source.safety` on preview. Stop on `blocksImport=true`. Report the finding categories and one-based lines without copying parameter values. Check `findingsTruncated` and the counts. Compare `knownFailsafeDevices` with `skippedDevices` in the export or matched provenance. The YAML can omit an entire F-CPU. Missing metadata and zero recognized articles cannot rule out safety hardware. If inspection flags a duplicate identifier, use its line number to investigate locally and keep nested names private.

Recognized default protection fields can appear on an ordinary PLC. Review `unsupportedProtectionCount` and the full preview before proceeding. Never remove fields or companions, change access levels or use safety login to bypass a declaration block. Preserve the archive. Report native support, compilation and safety validation separately.

## Startdrive declaration coverage

Check `startdriveDevices` and `skippedDevices` on export and under `provenance` on offline inspection. Missing drive metadata leaves drive coverage unknown. An empty list means no native drive containers were detected. Device counts alone cannot verify drive settings. Native success can omit a SINAMICS drive or yield no usable package. Stop on a nonempty Startdrive inventory. Handwritten `6SL` components can return a successful inspection-only preview. Check `applyAvailable`, `applyBlockers` and `source.diagnostics` before proceeding. Never strip modules or companions to force import. Preserve the project archive and use `get-hardware-drive-telegrams` in the source project to check each drive object, telegram type, number and IO assignments. Report drive parameters, commissioning and safety settings as unverified.

## GSD station reconstruction

For a new station's module layout and IO only, use `apply-hardware-patch` with `op=create-gsd-layout` when supported. Confirm the selected project and installed catalog. Supply `deviceName`, `itemName`, full GSD DAP `typeIdentifier` and a complete reviewed `gsdSlots` array. Use unique positive `slot` values and `action` of `keep`, `replace`, `remove` or `plug`. Require `expectedModule` except for empty slots (`plug`). For every final module specify bare `module` and `submodule` IDs, `ioType` (Input or Output), `lengthBits` and byte `startAddress`. Only one generated submodule at position zero with one address is supported. Never infer removal from an omitted declaration. Check cross-station ranges independently.

This operation creates a new station without `target`, `targetRef` or `resultId`. Do not add unrelated settings. Preview the reviewed plan on a saved standalone project with `dry-run=true` and `confirm-destructive=true` after authorization. Verify `PreviewIsolated=true`, `PreviewDiscarded=true`, `Applied=false` and no source change. After approval, apply the same plan with `dry-run=false`, `confirm=true` and `confirm-destructive=true`. Read back the tree and IO. Report network, controller, interrupt and GSD parameter settings as unverified. Keep GSDML declaration import blocked.

## Append IO modules to an existing station

Use this mode only when the schema offers `existing-station`. Follow `Et200MpModules.yml` for one existing ET 200MP on the single-system CPU 1511-1 PN profile. On a clean disposable copy, set `additive=true` and supply both `existing-controller` and `existing-station` from the same exported IO system. Keep full exported interface references even when project names contain spaces. List the controller first, then the selected station with its unchanged head and memberships. Append only new IO modules in consecutive free slots after the last installed module, through slot 31. Use one submodule in slot 1 per new module. Specify each applicable IO start byte in decimal without leading zeros and check ranges across the controller. Never infer removal from omission. Verify both selectors in the preview and repeat them on confirmed apply. Check retained modules, device count, network, IO readback and rollback flags. Compile separately.

## New PLC credentials during import

Use `import-and-provision-plc` only with explicit authorization for the entire import and both credential writes. Check the command catalog and native V21.1 import capability. Use a clean empty standalone copy and the exact declared `device-name` of a CPU 1511-1 PN V2.9 in slot 1. Choose this workflow before ordinary import. Never use it to rotate credentials, change an existing device or process a protected declaration.

The operator supplies only a public `credential-id` GUID for two distinct Windows generic credentials under the worker account, `OpenTiaToolkit/PLC/<lower-case-guid>/Access` and `OpenTiaToolkit/PLC/<lower-case-guid>/Confidential`. Never request, read or supply password values. Inspect the original declaration offline. Preview with absolute `expected-project-path` and `source-path`, exact `device-name`, `credential-id` and `dry-run=true`. Check `target.provisionStation`, coverage and `applyAvailable`. After authorization repeat identical inputs with `dry-run=false`, `confirm=true` and the latest `preview-sha256` in the same session. Credential changes require a fresh preview.

Check `transactionStatus=committed`, `verified` and `credentialsProvisioned`. Review device compilation separately before saving. Protection flags cannot establish login or download readiness. Wait for the transaction result after cancellation. On missing `credentialsProvisioned`, unknown status or `recoveryRequired=true`, stop writes. Never infer that credentials are absent. Verify rollback and inspect fresh device and network inventories before considering a retry.

## Hardware declaration import

Inspect offline first. Use `doctor` to verify the native V21.1 worker. Check that `capabilities` returns `data.hardwareDeclarationImport.available=true`. The compatibility worker also lists the command. Use a separate Portal instance for import and confirm the intended standalone disposable project with `get-project-info`. Pass its `data.Path` as `expected-project-path`, the absolute YAML file as `source-path` and `dry-run=true` to `import-hardware-declaration`.

Use the default empty-project mode unless the user requests additions to a populated copy. For an addition, archive first and specify `additive=true` on both preview and apply. For an independent addition, supply only new hardware using the supported CPU 1511-1 PN and ET 200MP layout. Check the existing export for identifier and IP conflicts. Follow `Et200MpAddition.yml` for one new /24 network with a generated subnet ID. Check distinct host addresses, slot 1 for both heads, IO slots from 2 and non-overlapping byte ranges within each direction. Treat a generated interface identifier mismatch as a failed verification. Check `target.method=hardwareApi`, both baseline hashes and the existing inventory. Independent mode cannot attach to an existing network. A reconstruction can commit with `nativeImportPerformed=false`. Check `hardwareApiInvoked`, transaction status and readback.

To add new stations to an existing IO system, set both `additive=true` and `existing-controller` on preview and confirmed apply. Copy the full controller interface Ref from a fresh target export. Follow `Et200MpExtension.yml` for the single-system CPU 1511-1 PN and ET 200MP profile. The first device, subnet and controller settings must match the target. List only new remote stations with explicit PROFINET numbers and IO ranges. Use the exported identifiers even when the CPU display name contains spaces. Check `target.existingController`, `target.existingIoSha256`, occupied addresses, network memberships and rollback flags. After an attempted rollback check `rollbackChecks.ioMatches` alongside `rollbackVerified`. Never infer identity from a repeated interface name or edit existing hardware to clear a mismatch.

The preview checks for devices, proxies, subnets and unsaved changes. Report `data.target` and `data.blockers` when available. Stop on conflicts. Never clear hardware, discard edits or remove companions to force a preview. Report partial or unknown coverage from `data.source.provenance`, diagnostics and safety or protection flags. A successful preview has `nativeImportPerformed=false`. Require both `data.hardwareDeclarationImport.applyAvailable=true` from capabilities and `data.applyAvailable=true` from the preview. Report `applyBlockers` and stop for inspection-only inputs, including GSDML, failsafe parameters, unsupported protection settings, interfaces on submodules or deeper nesting. Review the actual YAML locally before applying. The preview omits parameter values. Avoid copying sensitive settings into reports.

After explicit authorization, call `import-hardware-declaration` directly with the same paths in the same project session with `dry-run=false`, `confirm=true` and `preview-sha256` set to the latest reviewed `data.previewHash`. Preview again after a failed attempt or change. Verify `transactionStatus=committed`, `applied=true` and `verified=true`. Inspect messages and diagnostics, read hardware back and compile separately. Saving requires separate authorization.

For cancellation or timeout, wait for the terminal result. Report rollback only with `rollbackVerified=true`. On additive failure, check `rollbackChecks.modified`. TIA can keep a just-saved project dirty despite identical hardware exports. If status is unknown, the response is missing or `recoveryRequired=true`, stop and verify the actual project before any retry or save.

## Multiple controller interfaces

Inspect each module’s interface references, labels and lock names. For a module with multiple interfaces, require distinct labels and project names. Confirm the preview allows apply on the installed build. Match each controller to its intended subnet, IP and IO system. Require one controller interface per system. Never reuse an interface across systems. Separate PLCs can reuse IO bytes. Interfaces on one PLC share its address space per direction.

Check actual node names, IPs, subnet and controller bindings with `get-hardware-networks` after import. A CPU’s second interface can reject settings supported on its first interface, including `SyncRole` and `RtClass`. Siemens can report `nativeState=Success` even when the toolkit rolls back the import because requested fields are missing on re-export. Check `transactionStatus` and `verified`. Preserve the source and report any lost fields. Resolve the intended configuration before retrying.

## Distributed IO declarations

For ET 200SP and ET 200MP, inspect `ioSystems[].deviceInterfaces` and check each interface reference, controller, subnet and declared `pnDeviceNumber`. Stop on zero or repeated device numbers within one IO system. For handwritten stations use distinct names across the declaration and follow the station-specific slot layout. The tested SP layout uses head slot 0 and an explicit versioned server module. The tested MP layout uses head slot 1 and IO from slot 2 without an SP server. A catalog match alone cannot confirm native import support. Never rename entries in a native export to silence a mismatch. Keep failsafe declarations inspection-only.

After verified import, compare `data.verifiedIo` with the intended module path, observed `typeIdentifier`, slot, submodule slot, direction, byte start and observed bit length. Keep both directions when one submodule has input and output at the same byte. Check `controller` and inclusive `endAddress` when available. Offline inspection compares starts only. Native verification checks overlap among requested ranges by controller and direction. Review undeclared addresses and ownership with fresh tree, IO and network reads. If Siemens warns about node attributes, verify both IP addresses and masks, subnet and IO system before saving. A connected remote can report controller diagnostics during compile. Report the affected component and check for added server modules even if compilation failed.

## Device compilation and persistence

Check the installed command catalog for `compile-device`. Use `get-project-info` and `list-devices` to verify the standalone project and case-sensitive station name. Compilation can change in-memory hardware. With authorization call `compile-device` with `expected-project-path`, `device-name` and `confirm=true`. No dry run is available. If `data.compilePerformed=true`, use the Siemens error and warning counts and report relevant diagnostics even on failure. Counting diagnostic rows includes summaries. If the response is lost or `recoveryRequired=true`, inspect the actual project before retrying or saving. A successful `compile-software` cannot establish hardware readiness. Report import verification and compilation separately. Never weaken protection to clear compiler errors.

For PLC credential errors, report the full-access and confidential configuration requirements separately. On the qualified CPU 1511-1 PN V2.9 the communication certificate error cleared after confidential configuration protection was provisioned. Do not infer password state from byte-identical HWD files. Keep `MasterSecretConfiguration: WithPassword` inspection-only, preserve the project archive and refer credential provisioning to the authorized engineering workflow. Keep credentials out of chat, declarations, arguments and logs. Record first-pass warnings even if a repeat compile reports none.

Recheck the hardware tree even after a failed compile. Siemens can add modules in memory. Save only with separate authorization. When checking persistence on a disposable native V21.1 project, compare inventory and fresh declaration exports before save and after reopening, including YAML and lock mappings. Never close an unsaved user project for this test.

## Hardware declaration export

For native Hardware Declaration Data, check that `export-hardware-declaration` is listed and `capabilities` returns `data.hardwareDeclarationExport.available=true`. Use a licensed native V21.1 session. Verify the standalone project with `get-project-info` and pass its exact file as `expected-project-path`. Set `output-path` to a new directory outside the project under an existing allowed parent. No VCI workspace is needed.

If a proxy blocks export, stop and report `deviceProxies`. Never delete or change hardware to force an export. On failure, review `nativeState` and `messages` when present. Do not reuse files from an earlier run.

On success, keep the files at `yamlPath`, `lockPath`, `logPath` and `manifestPath` (when present) together. When inspection is available, inspect the exported YAML and compare `provenance.deviceCoverage` with the export result. An absent or stale manifest leaves offline coverage unknown. Report `deviceCoverage`, `exportedDeviceCount` versus `deviceCount` and `skippedDevices` even on Siemens success. Flag partial coverage explicitly and check the log for missing details. Device coverage does not certify a restorable backup.

## AutomationML reconciliation

Use this workflow for Siemens or EPLAN AR APC exports in `.aml` or `.xml` format. Use a single CLI session or the matching MCP tools.

1. Run `inspect-automationml --source-path="C:\Engineering\Example.aml"` to read the file offline. Resolve parser diagnostics, including duplicate internal IDs and unresolved links, in the export before applying.
2. Verify the selected TIA project using `basic-tia-interaction`. Run `apply-automationml --source-path="C:\Engineering\Example.aml" --dry-run=true`. This compares the source with the selected project without writing. Review `strategy`, `plan` diagnostics and differences, and the `additive` operations, conflicts, and catalog selections when present.
3. If `plan.Matches` is true, report the no-op. Otherwise, apply the reviewed source to the verified project only when `canApply=true` and the user has authorized the write. Run `apply-automationml --source-path="C:\Engineering\Example.aml" --dry-run=false --confirm=true`.
4. Check `verification.Matches` and, for additive writes, `preservation.Matches`. Use focused hardware, network, or PLC tag reads when the user needs independent evidence. A matching result can still list `UnverifiedCatalogIdentifiers`; `FullyVerified` also requires the requested catalog specificity. A fresh preview can confirm that repeat apply has zero differences.

`GreenfieldCax` imports into an empty standalone V21 project. A failed CAx import can leave partial changes. `Additive` can add catalog ET 200SP or ET 200MP stations with rack-mounted modules to an existing PROFINET subnet and PLC I/O system, and add absolute-address tags to existing PLC tag tables. Module range overlaps are checked per owning PLC. An overlap with unknown or ambiguous ownership remains a conflict. Treat changes to existing settings, replacements, new subnets, and physical port links on populated projects as separate work. If an additive write fails, require `rollbackVerified=true` or inspect the live state before retrying.

For a public qualification fixture, use `109748224_EPLANtoTIA.aml` from Siemens example 109748224 in a disposable V21 project.

## Standard Workflow

1. Establish TIA context with `basic-tia-interaction` when the instance/project is not already proven. For greenfield work, create the project first with `create-project --project-path`.
2. Discover the current hardware shape with `get-hardware-tree`, scoped by `device-name` when possible. For PROFINET work, also inspect `get-hardware-networks`; project IO-system `connectedIoDevices` can contain GSD/GSDML IO devices that are not visible as top-level `Project.Devices`.
3. Discover catalog and type identifiers with `find-hardware-catalog-items` or `find-hardware-module-types`.
4. Decide whether creation is standalone or transactional before any create call. If the request also plugs modules, connects networks, sets identity, assigns addresses, or performs other follow-up configuration on the new station, never call `add-device`, even as a probe. For a reviewed GSD layout alone, use the reconstruction section above. For general device creation with dependent operations, start `apply-hardware-patch` with `create-device` or `create-device-with-item`, assign a `resultId`, and use `targetRef` for every dependent operation. Reserve `add-device` for a request whose intended result ends after standalone device creation. For a proposed plug into a parent that already exists in the project, call `can-plug-hardware-item` before creating a patch. Do not call it for a parent that will be created or generated inside the same patch: the read-only command cannot resolve a future object or `resultId`. Validate that plug through the complete transactional dry-run instead, and never create or apply a temporary device solely to make the precheck possible.
5. Inspect feature services with `get-hardware-item-capabilities` before writing attributes.
6. Read current network, IO, telegram, or GSD state using the narrowest command:
   - `get-hardware-networks`
   - `get-hardware-io-addresses`
   - `get-hardware-drive-telegrams`
   - `get-hardware-feature-attributes`
   - `get-hardware-network-item-attributes`
   - `get-gsd-parameter-data`
   - `audit-hardware-tag-mappings`
7. Build `apply-hardware-patch` operations with expected-value guards for
   pre-existing targets whose current values were actually read. For an object
   created earlier in the same patch, use its result reference and do not
   invent an expected value for state that could not exist before the patch.
8. Use `targetRef` for items created earlier in the same patch. When a child item is generated during a plug, combine `targetRef` with a relative `target.itemPath` discovered from the prior dry-run result or from `get-hardware-tree`. If `plug-item` reports that TIA placed a GSD/GSDML subslot at a different actual path, prefer `allowDisplacedPlacement=true` with a `resultId`, then use that `resultId` for follow-up operations instead of adding a new device-specific command.
9. Run `apply-hardware-patch` with `dry-run=true`. If the batch creates devices, preview runs on a saved standalone snapshot in an independently owned TIA instance. Unsaved source changes or unsupported snapshot retrieval block preview; never save, close, or reopen the user project merely to bypass that block. Ask for an explicit save when needed. Successful creation preview reports `PreviewIsolated=true`, `PreviewDiscarded=true`, `Applied=false`, `RolledBack=false`; it commits only on the discarded copy. Other patches use rollback-only preview. Keep the same operations and expected-value guards for apply, and freshly recheck the selected source state.
10. Put a user-provided safety password in a process environment variable and pass `plc-name` plus `safety-password-env`; never pass or persist the password itself. Previews execute Siemens mutations and can require safety authorization.
11. Apply with `dry-run=false` only after the dry-run validates and the user has confirmed destructive operations when needed.
12. Verify by rereading the affected device tree, network, addresses, telegrams, attributes, audit result, or GSD parameter bytes.

## Bounded Topology Construction

For a new PROFINET station, build one coherent patch from the documented
operation roles: create the device, plug its modules, connect its node to a
subnet, connect its IO connector to a controller IO system, and configure its
PROFINET identity. Use `create-device` or `create-device-with-item`,
`plug-item`, `connect-node-to-subnet`, `connect-io-connector`, and
`configure-profinet-device` as applicable. Discover every catalog identifier,
target path, index, subnet, and IO-system name from the live project. If an
operation schema is unclear, inspect `describe-api` once; do not use repeated
dry-runs to guess operation names or substitute generic attribute setters for
a dedicated operation.

Use exact hardware-patch JSON field names; unknown members can be ignored by
deserialization and silently weaken an operation. Use `op`, never `operation`.
`create-device-with-item` requires `typeIdentifier`, `deviceName`, and
`itemName`; do not substitute `name`. Put `targetRef` beside `op`, not inside
`target`; use `target.itemPath` only for a relative child path. For
`configure-profinet-device`, use the exact optional fields `ipAddress`,
`subnetMask`, `pnDeviceName`, and `pnDeviceNumber`; `address`, `stationName`,
and `deviceNumber` are not aliases.

Before the first topology preview, check every dependent target explicitly:

- Give each `plug-item` a top-level `targetRef` and the intended parent in
  `target.itemPath`; `targetRef` alone addresses the device root and is not a
  substitute for the rack, module, or submodule parent.
- For a newly created interface child, give `connect-node-to-subnet`,
  `connect-io-connector`, and `configure-profinet-device` the same top-level
  `targetRef` plus the discovered interface `target.itemPath`.
- Set `nodeIndex` on `connect-node-to-subnet` and `connectorIndex` on
  `connect-io-connector`, even when the discovered index is zero. Do not use
  `ioConnectorIndex` as an alias.

Treat the complete dry-run as the capability preflight for every parent or
child created by that batch. `can-plug-hardware-item` accepts only a target
that already exists in the open project; it cannot inspect a transaction
result reference. Do not split an atomic topology or apply a disposable
partial station merely to run that read-only check.

Keep the complete candidate batch intact while learning TIA placement. Start
each `plug-item` without `allowDisplacedPlacement`. When a dry-run reports a
different actual path, validate that path, enable displaced placement only for
that plug, and dry-run the complete batch again so execution can reach the next
strict plug. Never infer that a sibling plug will be displaced in the same way:
set `allowDisplacedPlacement=true` only after that exact plug has failed and
reported its own actual path. Each retry must advance past one newly observed
displacement or correct one concrete validation error; otherwise stop and
report the blocker.
After the first full successful preview, issue exactly one apply with the same
operations and values, changing only `dry-run` and required confirmation
fields. Do not recreate, split, or reinterpret the topology between preview
and apply.

## Patch Safety

Keep patch operations small and auditable. Prefer several focused patches over one broad hardware rewrite.

Patch scope must also preserve the requested failure semantics. When several
related hardware changes are meant to succeed or roll back together, put the
complete guarded operation set in one `apply-hardware-patch` request and one
transactional dry-run. Do not split an atomic request by module, IO type, or
individual write merely to simplify the call. Use separate focused patches
only when the changes are genuinely independent and partial success is
acceptable.

Finalize the intended operation set from read-only discovery before its first
preview. Do not use partial or redundant hardware-patch calls as exploratory
probes. After a clean preview, apply the exact same ordered operations and
guards once, changing only `dry-run` and required confirmation fields. If a
preview exposes a concrete error, revise the complete candidate set and
preview it again; once clean, do not add, omit, duplicate, or reorder
operations between preview and apply. For a coordinated cross-domain change,
finalize and preview every domain's complete operation set before the first
apply, then apply only those reviewed sets.

Treat one newly created station and its required child modules, network
connections, and identity as one atomic unit. Do not split that unit merely to
make individual calls smaller; a successful final state does not prove that
the reviewed transaction caused the whole state change.

Use reusable hardware targets returned by `get-hardware-tree`. Include `expected-type-identifier` when a target might be ambiguous or when writing to a specific module/device class.

Copy target guards from the exact returned target. Do not propagate a parent module's type identifier onto a nested child whose returned `ExpectedTypeIdentifier` is null; omit that guard and keep the exact full child path.

Treat these as destructive and require explicit user confirmation before apply:

- Deleting devices, modules, or submodules.
- Disconnecting subnets or IO systems.
- Erasing Startdrive telegrams.
- Overwriting GSD/GSDML parameter bytes without a known before-state.

For GSD/GSDML parameters, read current bytes first and record the dataset number, byte offset, length, and expected old value. Do not infer vendor-specific byte meanings from the generic toolkit.

For `set-gsd-parameter-data`, use the exact fields `dataHex` for the new bytes
and `expectedDataHex` for the observed old bytes. `data`, `expectedData`, and
other guessed aliases do not bind those values and can silently remove the
intended guard.

For GSD/GSDML submodules, TIA may legally place the created item somewhere other than the requested parent path. The generic workaround is to dry-run first without `allowDisplacedPlacement`, inspect the actual path reported by the failure, and only opt in with `allowDisplacedPlacement=true` when that actual layout is acceptable. Put a `resultId` on that `plug-item` and use the `resultId` for subsequent IO address, parameter, delete, or attribute operations. Keep the command surface generic; do not introduce a new command when the workflow can be expressed through actual-path reporting and `resultId`.

## PROFINET And IO Notes

PROFINET station name is not the same as the TIA display `Name`. Use
`configure-profinet-device` for the requested IP address, subnet mask, station
name, and device number, and use guarded attribute writes only for display
names or attributes without a dedicated operation. Omit `subnetMask` and other
optional identity fields when the task does not require them; if TIA rejects an
optional setter, treat it as unsupported for that interface rather than
probing alternative operation names.

Before assigning IO addresses, read existing process-image addresses and avoid collisions. After applying, verify both start address and IO type/length.

Treat `Length` on ordinary hardware I/O address rows as a bit count when translating it into byte ranges: occupied bytes are `ceiling(Length / 8)`, so a 16-bit row spans two bytes. Prefer Siemens' own collision and next-free-address diagnostics over a recomputed next-free value.

For an ordinary module address returned by `get-hardware-io-addresses`, use the exact patch operation `set-io-address-start`; do not guess alternative operation names. Select `addressIndex` from the matching address row, bind the write to the current value with `expectedStartAddress`, and submit the operation through `apply-hardware-patch` with `dry-run=true` first:

```json
{
  "operations": [
    {
      "op": "set-io-address-start",
      "target": {
        "deviceName": "PLC_1",
        "itemPath": ["DI_Module", "DI_Module"]
      },
      "addressIndex": 0,
      "startAddress": 128,
      "expectedStartAddress": 0
    }
  ]
}
```

If the dry-run reports a collision, do not retry with a different address unless the user explicitly authorizes that address. Report the current owner and any next-free-address evidence without applying.

When `set-io-address-start` targets an IO-address child generated by a
`plug-item` earlier in the same patch, omit `expectedStartAddress` on the first
complete preview. There is no independently readable pre-patch value for that
new child, and its Siemens-assigned initial start can depend on operation
order. Never guess `0`, `-1`, or another sentinel as a guard. Include the guard
only when a prior tool result for that exact generated child established the
value and a retry is otherwise justified.

For large topology reads, pass `output-path` to `get-hardware-tree` or `get-hardware-networks`, or use the returned JSON artifact path when the command auto-spills. These nested outputs should stay JSON so they can be reloaded for follow-up target selection and network analysis.

For large IO address reviews, pass `output-path` to `get-hardware-io-addresses` or use the returned CSV artifact path instead of reading a long inline result. For `audit-hardware-tag-mappings`, use `output-path` when the unmatched PLC tag rows should be reviewed in CSV; use the generic JSON artifact returned by MCP when the full audit object is needed.

For Startdrive telegram reviews across multiple inverters, pass `output-path` to `get-hardware-drive-telegrams` or use its returned CSV artifact path. Include `address-attributes` such as `StartAddress`, `IoType`, and `Length` when checking address assignments or collisions.

Before wiring a subnet or IO system, use `get-hardware-networks` to identify nodes, IO controllers, IO connectors, and existing connections.

For PROFINET IO devices that appear in PLC tags or IO-system references but not in `list-devices` or `get-hardware-tree`, do not conclude they are absent. Read `get-hardware-networks` and inspect project IO-system `connectedIoDevices` entries. Their `nodes[].attributes` can expose IP address, subnet mask, and station-name fields; `connector.attributes` can expose `PnDeviceNumber` when TIA provides it.

When PLC `%I` or `%Q` tags suggest a missing field device, run `audit-hardware-tag-mappings` with the relevant `plc-name`, tag-table filter, and optional catalog hint such as a vendor or device name. Treat tag names and process-image ranges as evidence, not authority: prefer actual network attributes from existing `connectedIoDevices` over inferred sequential patterns before creating or configuring new devices.

When adding a new PROFINET IO device that should follow an existing pattern, first discover the old devices through `connectedIoDevices`, record their IP, station name, device number, and IO address progression, then use guarded patch operations and a dry-run before apply.

## Startdrive Drive Notes

For new SINAMICS Startdrive PROFINET drives, the reliable order is:

1. Create the drive device or plug the rack/device items.
2. Use the created drive `targetRef` plus the discovered relative interface child path for network operations. For G120C drives this child is commonly `PROFINET interface`, but do not hard-code it until the tree or dry-run result proves it.
3. Connect the interface node to the subnet with `connect-node-to-subnet`.
4. Connect the IO connector to the controller IO system with `connect-io-connector`.
5. Configure telegram number and IO starts with `configure-drive-telegram`.
6. Reread `get-hardware-drive-telegrams` or the filtered hardware tree to verify the result.

Use `configure-drive-telegram` when a drive telegram must be changed and assigned process-image starts in one guarded operation. It changes or inserts the requested telegram, verifies that the requested input/output address objects are exposed, then writes the start addresses. Include `expectedTelegramNumber`, `expectedInputStartAddress`, and `expectedOutputStartAddress` when the current state is known.

A verified G120C pattern is main telegram `352` and safety telegram `30`, with the safety telegram usually requiring `plc-name` and a `safety-password-env` reference on `apply-hardware-patch`. Catalog type identifiers and concrete addresses remain project-specific; discover them from the target TIA installation and check for address collisions before apply.

## Failure Recovery

If dry-run fails, fix the target path, type identifier, position, expected value, or operation shape. Do not bypass by removing guards unless the user explicitly accepts that risk.

If an apply fails or times out, do not replay immediately. Reread the affected hardware state first; TIA operations may have rolled back or may still be completing.

If the MCP server reports another active operation, wait for it to finish before issuing another hardware command.

## Failed hardware transactions

`RollbackAttempted` is not evidence that rollback completed. Never describe a failed patch as reverted without fresh state verification. If `RecoveryRequired=true` or a read reports a disposed/unavailable project, stop writes, reset the session, and explicitly select the intended instance/project again. Do not interpret failed device/PLC/HMI inspection as a successful empty list, and do not save or reopen user projects automatically.
