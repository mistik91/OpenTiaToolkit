# Changelog

All notable changes to OpenTiaToolkit will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.0-preview.15] - unsigned release candidate

### Added

- Append IO modules to an existing ET 200MP station on V21.1 with `import-hardware-declaration`, `additive=true`, `existing-controller` and `existing-station`. Preview checks slots, network membership and live IO ranges.
- [Add ET 200MP stations to an existing IO system](docs/HARDWARE_AUTOMATION.md#add-stations-to-an-existing-io-system) using an explicit controller reference, live IO collision checks and transactional verification.
- [Independent hardware additions](docs/HARDWARE_AUTOMATION.md#independent-additions) on saved, populated V21.1 projects with explicit opt-in, baseline checks and transactional readback.
- [Failsafe and protection checks](docs/HARDWARE_AUTOMATION.md#failsafe-declarations-and-protected-configurations) for hardware declarations, including known F-devices omitted by Siemens, redacted finding locations and pre-commit verification.
- [Startdrive coverage](docs/HARDWARE_AUTOMATION.md#startdrive-and-sinamics-coverage) in hardware declaration exports and inspection. Import blocks detected drives and keeps potential `6SL` components inspection-only.
- Hardware declaration imports now report the observed module `typeIdentifier` in `verifiedIo`. Added a [mixed ET 200MP example](examples/hardware-declaration/Et200Mp.yml) and licensed tests for two MP heads, combined DI/DQ and 8-bit ET 200SP modules.
- [Multiple PROFINET interfaces](docs/HARDWARE_AUTOMATION.md#multiple-profinet-interfaces) on one module during hardware declaration import, with label and mapped-name checks and a dual-network example.
- Hardware declaration import checks requested IO ranges by controller and direction using observed bit lengths. Verified assignments include controller IDs and inclusive end bytes.
- [ET 200SP distributed IO](docs/HARDWARE_AUTOMATION.md#et-200sp-distributed-io) example, PROFINET number checks and verified IO readback with submodule positions and bit lengths after hardware declaration import.
- [GSD station reconstruction](docs/HARDWARE_AUTOMATION.md#gsd-station-reconstruction) through an explicit transactional hardware patch with default module and IO readback checks.
- Optional [GSDML slot comparison](docs/HARDWARE_AUTOMATION.md#compare-gsdml-slots-offline) in offline CLI and MCP hardware declaration inspection. GSDML declaration import remains blocked.
- [Device compilation](docs/HARDWARE_AUTOMATION.md#device-compilation) with station-level hardware diagnostics and explicit project and device selection.
- [Hardware declaration import](docs/HARDWARE_AUTOMATION.md#hardware-declaration-import) for empty standalone V21.1 targets, with preview by default, verified transactional apply and cooperative cancellation.
- Offline hardware declaration inspection for CLI and MCP, with optional Siemens lock validation and source coverage tracked in a separate export manifest.
- [Hardware declaration export](docs/HARDWARE_AUTOMATION.md#hardware-declaration-export) for standalone projects with the native V21.1 worker. CLI and MCP report device coverage, list skipped devices and block known device proxies before export.

## [1.0.0-preview.14] - 2026-12-26 (unsigned preview)

### Security

- Updated YamlDotNet from 16.3.0 to 18.1.2 in both installer worker profiles and the Claude Desktop MCPB to address [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h).

### Added

- A [command index](docs/COMMAND_INDEX.md) covering 24 engineering areas, a searchable offline copy and examples for checking HMI bindings and validating blueprints.

See the [preview.14 release](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.14) and [release notes](docs/RELEASE_NOTES_1.0.0-preview.14.md).

## [1.0.0-preview.13] - 2026-12-14 (unsigned preview)

### Changed

- Run one preflight per default Unified HMI screen JSON Apply. An explicit bypass uses `require-clean-preflight=false` and an exact match to the current filtered screen hash.
- Guide agents to look up known Unified tags and members by their exact engineering path before widening discovery.
- Update the bundled skills to use the Apply preflight by default and run a separate dry-run for review when requested or needed for approval.

### Fixed

- Report why a required screen base hash was rejected and guide the client to re-read the filtered target. Standalone previews honor the existing `fail-on-warning` option.

See the [preview.13 release](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.13), [release notes](docs/RELEASE_NOTES_1.0.0-preview.13.md), and [validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.13/VALIDATION_PREVIEW13.md).

## [1.0.0-preview.12] - 2026-12-13 (unsigned preview)

### Added

- Follow `list-hmi-tags` progress, cancel long scans, limit inspected tags with `max-scanned`, and capture a snapshot for repeated searches in one session. Skip multilingual labels with `include-display-names=false` when looking up tag metadata.

### Changed

- Read Unified HMI tags in batches and stop live searches once the result limit is met. Stream PLC, hardware and VCI CSV rows through the shared writer.
- Reuse AutomationML lookups during comparison and batch planning. Keep a direct conflict check for a single missing object.
- Update the MCP host's System.Text.Json dependency to 10.0.16.

### Fixed

- Resolve the controller interface, I/O system and subnet consistently during AutomationML preview and apply. Missing or ambiguous targets surface as conflicts before equipment creation.
- Load Contracts and Application before their consumers so `dotnet format` resolves the correct target framework in the solution.

The [preview.12 release](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.12) was built on 12 December and published on 13 December 2026. See the [release notes](docs/RELEASE_NOTES_1.0.0-preview.12.md) and [validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.12/VALIDATION_PREVIEW12.md).

## [1.0.0-preview.11] - 2026-12-03 (unsigned preview)

### Added

- Select the highest installed V21-line Portal by default, route connections by process ID, and allow an explicit release pin. Open or retrieve V21-line files without migration by default and migrate recognized older project formats through Siemens Openness.
- Export and verify VCI object packages on V21.1 for Unified screens, Unified tag tables, Unified library UDTs, Named Value Types and PLC user alarm text lists.
- Connect matching Unified screen and library UDT packages, preview and apply verified inbound changes, and refresh mapped Unified screen packages from TIA. Library UDT import creates an `InWork` revision.
- Document when agents should use focused HMI JSON patches and when to edit native WinCCML packages in a VCI workspace.
- Add an optional native V21.1 worker and standalone WinCCML screen exchange.
- Add read-only project and PLC tag validation for the native V21.1 worker.
- Add native V21.1 workflows for Unified HMI master copies and recipes, portable PLC user alarm text lists, and library translations.

### Fixed

- Verify VCI script companions across Siemens' empty-line formatting changes while preserving script content checks and exact source fingerprints.
- Enforce MCP file rules for artifacts resolved through VCI mappings, including input limits and reviewed output replacement.
- Limit Unified discrete alarm apply readback to requested alarms. For MCP timeouts, report the last confirmed transaction status separately from readback.

See the [preview.11 release notes](docs/RELEASE_NOTES_1.0.0-preview.11.md) for supported releases, workflows and validation.

## [1.0.0-preview.10] - 2026-11-23 (unsigned preview)

### Added

- Add CLI and MCP commands to create Unified HMI tag tables, create simple tag batches, and export or import native WinCCML. Imports require explicit overwrite for matching destination tags and verify each requested type and PLC binding before committing.
- Capture the open WinCC Unified Next Gen editor as a PNG through CLI or MCP. A capture-ready TIA session uses an isolated WebView2 profile, and MCP can return the image inline.
- Inspect AutomationML AR APC exports and compare them against a TIA project. Import into an empty standalone project or reconcile supported additions in an existing project.

### Fixed
- Read only alarm names/IDs and requested full snapshots during Unified alarm Apply preflight. Preserve complete dry-run rollback inventories and post-commit native validation/readback.
- Preserve completed alarm transaction state when verification reads fail, including committed unsaved changes after Apply and completed rollback after dry-run.
- Resolve large Unified alarm reference batches in one shallow tag-root traversal and batch scalar reads/writes through Siemens. Cache handles only within each preflight, preserving native validation, transaction rollback and fresh canonical readback.
- Reject V21 HMI edits that mix or directly switch property-event handlers and root dynamizations on the same screen/item. Native property-event creation can erase bindings or terminate TIA; independent owners and unchanged collections remain supported.
- Filter Unified HMI composite entry identities before reading event scripts, dynamization payloads, or faceplate interface values and nested bindings, while preserving full reads for synchronization.
- Honor SCL block or PLC type subgroup destinations through Siemens' targeted generation API and resolve nested block metadata during capability discovery. Reject unsupported dual subgroup destinations and same-name targets in other groups before transaction mutation, including collisions introduced after planning.
- Export PLC SIMATIC SD documents from one recursive block traversal, without repeated name searches or browse metadata reads. Bulk export now includes nested block groups and reports selected filename collisions without overwriting their documents.
- Verify imported SIMATIC SD documents and PLC data-block member scope, resolve nested VCI mappings, and distinguish unavailable readback from verified synchronization.
- Report the state of hardware rollback and retain export diagnostics when the observed state requires review.

See the [preview.10 release notes](docs/RELEASE_NOTES_1.0.0-preview.10.md) for scope and validation.

## [1.0.0-preview.9] - 2026-11-13 (unsigned preview)

### Fixed
- Reuse batch-local Unified discrete-alarm reference lookups and filter PLC block names before projecting metadata.
- Block conflicting shared data-log sizing or retention settings before any bulk trend writes, in preview and apply.
- Discover HMI screen paths before projecting filtered JSON exports and reuse PLC target discovery only within each independent impact analysis.
- Verify restored PLC type hashes after rollback compilation, when TIA V21 can export the imported definitions.

### Documentation
- Record scoped preview.8 first-install/PLC, Unified screen editing/compile and Startdrive acceptance, distinguish exposed features from qualified workflows, and clarify setup, client, compiler, lifecycle and process-preservation limits. Accepted preview.8 release bytes remain unchanged.

## [1.0.0-preview.8] - 2026-10-11 (unsigned preview)

### Fixed
- Isolate device-creation hardware previews on saved disposable project copies to avoid invalidating the selected Unified session during rollback. Unsaved and unsupported snapshots fail with explicit guidance.
- Preserve nested Siemens failure causes and report session loss explicitly; failed inspection no longer masquerades as empty inventory.
- Report transaction completion after disposal and distinguish attempted rollback from proven completion. Creation previews describe copy disposal instead of claiming rollback.
- Preserve existing Siemens worker registrations when adding another build or installation path; verify retention and idempotence with an owned registry test key.

See [preview.8 notes](docs/RELEASE_NOTES_1.0.0-preview.8.md) and the [qualification matrix](docs/PREVIEW8_ACCEPTANCE.md) for completed scoped acceptance and known limits. Accepted installer/source/plugin bytes retain their original identities; current repository documentation supplements their earlier snapshot. Preview.7 and preview.6 remain unpublished historical drafts.

## [1.0.0-preview.7] - private release candidate

Prepared 7 October 2026; publication remains on hold. See [candidate release notes](docs/RELEASE_NOTES_1.0.0-preview.7.md) for the independent-machine findings and remaining acceptance gates.

### Fixed
- Discover the installed sibling worker without inherited environment overrides.
- Report compatible Siemens binary hash drift as a visible diagnostic warning while preserving failures for missing assemblies/profiles, wrong architecture, and breaking APIs.
- Correct hardware catalog argument semantics and reject unsupported language cultures before calling Siemens.
- Expose nested module-lookup errors and missing provider/method failures.
- Launch legacy Codex/Claude Code servers without working-directory or plugin-root interpolation assumptions and suppress PowerShell profile interference.
- Compile installers from the requested staging/output root so custom packaging paths cannot silently pick up stale default payloads.

### Validation
- Exercise real MCP discovery/execution through packaged launchers and worker resolution without environment overrides.
- Retain the reported portable Codex startup failure as an outstanding reporting-machine retest; it was not reproduced locally on Codex 0.160.1.

## [1.0.0-preview.6] - release candidate

Prepared 6 October 2026; publication is pending. See [candidate release notes](docs/RELEASE_NOTES_1.0.0-preview.6.md) for validation and remaining gates.

### Added
- Added a portable Agent Plugins 1.0 package that exposes the shared OpenTiaToolkit skills and stdio MCP server to compatible clients while retaining the existing Codex, Claude Code, Claude Desktop, and OpenCode integrations.
- Added offline Agent Plugins contract, skill-layout, launcher-resolution, and installer-staging validation.

### Changed
- Made agent-plugin MCP launchers discover adjacent installed-product payloads and custom installation layouts without requiring inherited `OPEN_TIA_MCP_EXE` state.
- Clarified in the `list-hmi-tags` schema, safety error, and discrete-alarm skill that `filter` narrows results but still requires a concrete `root-path` or an explicitly bounded full-tree scan.

### Fixed
- Corrected release provenance subject paths to use payload-relative names instead of PowerShell's pipeline input variable, preventing malformed absolute paths in published metadata.
- Hardened PLC transaction recovery and retained evidence for interrupted or inconsistent plans; expanded capability and compiler diagnostics for native SCL, structured data, LAD and instance-DB workflows.
- Preserved per-target organization-block SIMATIC SD export capability in bulk export.
- Prevented blueprint safety-blocked, dry-run, rolled-back or otherwise incomplete steps from being reported as completed applies; retained domain data and consumed-token recovery semantics.
- Improved PLCSIM Advanced acceptance/probe diagnostics and identity-bound Multiuser local-session diagnostics and provisioning evidence.

### Documentation and publication
- Prepared a history-free public source candidate with portable example paths, concise onboarding, contribution guidance and issue/PR templates.
- Aligned product integration versions to preview.6 and restricted licensed CI to manual reviewed default-branch runs.

## [1.0.0-preview.5] - 2026-08-05

### Added
- Added canonical WinCC Unified discrete-alarm discovery and exact reads with deterministic hashes, multilingual texts, parameter tags, and optional Siemens validation diagnostics.
- Added atomic versioned-JSON create/update dry-runs and applies plus hash-bound, cross-reference-aware guarded deletion for Unified discrete alarms.
- Added a dedicated discrete-alarm workflow skill synchronized across Codex, Claude Code, and OpenCode packages, together with a toolkit-owned disposable-project live integration campaign.
- Added the OpenCode hardware benchmark harness and expanded held-out, adversarial, cross-domain, and device-family campaign coverage.

### Changed
- Expanded the shared CLI/MCP command surface from 182 to 186 commands and advertised discrete-alarm write capability in the V21 compatibility profile.
- Tightened hardware-patch contract validation and guidance for generated-parent targets, IO byte ranges, topology/address bindings, GSD/GSDML fields, and atomic rollback evaluation.

### Fixed
- Prevented the disposable Unified discrete-alarm integration test from attaching to an arbitrary running TIA Portal instance; it now starts a hidden toolkit-owned portal and verifies the exact disposable project path before mutation.

## [1.0.0-preview.4] - 2026-07-30

### Added
- Added canonical `contained-type` support (with `faceplate-type` compatibility aliases) to direct and JSON-patch Unified HMI item creation.
- Added a documented MCP protocol compatibility matrix, exhaustive raw-stdio validation, and a live read-only MCP coverage harness.

### Fixed
- Bound a faceplate container's `ContainedType` before importing interface values, including real rollback-only initialization during JSON patch dry-runs, so bound faceplates can be created and duplicated without losing their interface schema.
- Made MCP reset wait for active worker operations to quiesce and fail closed when the grace period expires, while cancellation replaces the affected worker to restore a clean session.
- Preserved typed JSON-RPC errors for unknown or blank tool names and made request argument lookup consistently case-insensitive.

### Changed
- Migrated the MCP host from the preview C# SDK to stable `ModelContextProtocol` 2.0.0 and the MCP `2026-07-28` discovery and per-request metadata model, while retaining initialize-based compatibility with older clients.
- Derived the complete MCP catalog and strict JSON Schemas from the runtime command surface: 182 shared commands plus 3 infrastructure tools.
- Added structured content with text fallback, large-result spill artifacts, deterministic duplicate/collision checks, and exact CLI/MCP/worker parity validation for staged installer and MCPB payloads.
- Updated host dependencies to the stable .NET 10.0.10 extensions stack and removed preview transitive dependencies.

## [1.0.0-preview.3] - 2026-07-18

### Changed
- Made same-machine `Run As` collaboration the preferred Multiuser workflow, with separate Windows identities, TIA instances, workers, and private local-session directories.
- Defined the TIA UI check-in as an explicit harness boundary: users may complete it manually or through harness-provided computer-use automation, followed by fresh-session artifact verification.
- Updated the Multiuser agent-session harness and synchronized the canonical workflow skill across Codex, Claude Code, and OpenCode packages.

### Fixed
- Blocked `commit-multiuser-session` from misusing `LocalSession.CloseAndCommit()`, which can create a server revision without merging local-session changes in TIA Portal V21.
- Normalized Unicode and commonly misdecoded UTF-8 byte-order marks in CLI script/stdin mode.

## [1.0.0-preview.2] - 2026-07-14

### Changed
- Made PLC code transaction planning perform mandatory semantic impact analysis: normalized interface/layout deltas, exact external dependency resolution, live PLC cross-reference consumers, deterministic evidence fingerprints, and apply-time stale revalidation now gate every direct-import mutation.
- Added a shared PLC code-format capability/validation contract and format-specific hardening for native SCL, S7DCL LAD/data, baseline-bound SimaticML, and confirmed directional VCI synchronization.
- Extended persistent PLC code transactions with dependency-ordered multi-target SCL generation, PLC `TYPE` generation/deletion, and existing block/type SimaticML patch adapters, including source/XML stale checks, canonical read-back, compile policy, reverse rollback, and restart-safe recovery.
- Grounded LAD validation in live V21 exports: `Normalize`, `Scale`, positive/negative edge contacts, retentive timers, inferred typed calls, exact `ATTR_DB` pins, and project calls now have instruction-specific templates, pin contracts, and edge-memory placement rules.
- Expanded the format-specific authoring skills with an evidence-tier coverage matrix, complete LAD instruction catalog, DB layout catalog, SCL declaration/state catalog, SimaticML patch recipes, aligned UI prompts, and live-tested branch/timer, structured DB, stateful FB, and TYPE-plus-FC assets.
- Hardened global DB validation for quoted members, duplicate start values, array/string bounds, structure balance, optimized-layout impact, and explicit instance-DB/type workflow boundaries.
- Corrected SCL dependency extraction for local FB instances and rejected the V21-proven invalid authored member-level `S7_Retain` form before mutation.
- Required `confirm=true` for VCI workspace-to-project synchronization and rejected implicit mapping creation in that direction.
- Added persistent multi-block PLC code transactions with TIA/project/PLC binding, whole-set stale preflight, baseline compile evidence, canonical result exports, reverse-order rollback, restart recovery, retained unverified recovery packages, and live V21 success/failure coverage.
- Hardened SIMATIC SD planning around exact PLC/group/type/name/number identities, ambiguity rejection, exact deletion, stale-target detection, startup cleanup of orphaned plans, and byte-hash proof after rollback.
- Added instruction-aware S7DCL validation with verified/known-unsupported/unknown classifications, pin/template checks, timer/counter/edge placement rules, branch/resource consistency, and standard-versus-safety boundaries.
- Extended live MCP PLC-code testing with deliberate stale-state rejection and forced compile-failure restoration verified by the original document hash.
- Extended the staged MCP live test to generate, verify, compile, and clean up twelve PLC code-authoring blocks plus a source-generated PLC type against an open V21 project.

### Added
- Added `get-plc-code-impact` and fingerprint-bound `approve-plc-code-impact`; safe plans receive tokens directly, review/unknown findings require explicit revalidated acknowledgement, and deletions with active PLC consumers fail closed.
- Added `describe-plc-code-formats`, `validate-plc-code-artifact`, `add-scl-source-transaction-operation`, `add-simaticml-transaction-operation`, and `add-delete-plc-type-transaction-operation`.
- Added offline SIMATIC SD validation and state-bound `plan-block-document-import` / `apply-block-document-import` workflows with input and target hashes, one-use tokens, read-back, compile verification, and automatic rollback.
- Added guarded PLC external-source deletion for disposable native SCL workflows.
- Added PLC code engineering, S7DCL LAD/data, native SCL source, and SimaticML fallback skills with live-tested FC, FB, mixed LAD/SCL, global DB, and SCL assets.

## [1.0.0-preview.1] - 2026-07-11

### Changed
- Added Phase 3 versioned worker manifests, API compatibility contracts, state-bound blueprints, V21 self-description/migration diffs, and prioritized official API insight commands.
- Added explicit Safety and SafetyValidation worker compatibility dependencies and documented the MCP-native companion UX decision.
- Completed the Phase 2 production architecture: vendor-free Contracts/Application/CLI/MCP projects, an isolated net48 V21 worker with a single request queue, versioned IPC, typed errors/outcomes, centralized mutation policy, correlation IDs, and redacted mutation auditing.
- Added capability boundaries, pagination and large-result artifact streaming, `version`/`doctor`/`capabilities`, disposable archive fixtures, deterministic failure injection, exact Siemens API compatibility profiles, locked SDK/dependencies, signed release support, SPDX SBOMs, checksums, and in-toto/SLSA provenance.
- Completed Phase 1 trustworthy-beta hardening: atomic session transitions, typed deduplicated PLC/HMI discovery, multilingual comments, strict versioned HMI JSON validation, fail-closed reflection writes, environment-referenced safety credentials, MCP file policy, and spreadsheet-safe CSV output.
- Split hosted vendor-free checks from licensed V21 validation, generated CLI/MCP references from the runtime catalog, corrected V21 support and runtime-location documentation, and added a tracked release checklist.
- Completed the Phase 0 stop-ship remediation: isolated CLI/MCP installer dependencies, added exact staged stdio smoke testing, and verified the staged CLI/MCP against an open V21 project.
- Made MCP session reset wait for operation quiescence and fail closed with process-restart guidance instead of releasing the gate and disposing a live Siemens session.
- Made Unified HMI JSON import dry-run by default and require explicit `dry-run=false`, `apply=true`, and `confirm=true`; blocked HMI operations now return command failures with structured data.
- Made PLC compile and zero/partial bulk import/export outcomes return command failures, preserving structured diagnostics for CLI and MCP callers.
- Made PLC tag replacement cancellation-safe across its delete/create window and report whether original-tag restoration failed.
- Pinned `Microsoft.Bcl.Memory` to patched version 9.0.14 and added an unconditional transitive vulnerability scan to CI.
- Added service-level progress reporting and cooperative cancellation checks for `modify-tags`, `find-replace-tags`, `find-replace-db-members`, and `find-replace-udt-members` when hosted through MCP.
- Replaced `create-tag` and the page-based `update-tags-from-csv` workflow with `modify-tags`, an explicit JSON/CSV batch surface for guarded create, update, delete, and replace operations.
- Prepared the repository for beta distribution and future open-source publication.
- Added TIA Portal V21 VCI workspace management, S7DCL block mapping, surgical synchronization, filtered bulk synchronization, and whole-PLC traversal through the shared CLI/MCP surface.
- Added compact bulk VCI results by default with `include-skipped=true` available for full audit output.
- Added generic hardware automation for catalog lookup, module/submodule placement checks, PROFINET network and process-image inspection, Startdrive telegram review, guarded hardware patch dry-runs/applies, GSD parameter reads, and PLC tag-to-hardware mapping audits.
- Added artifact-spill handling for large CLI/MCP responses, including compact manifests and domain-specific CSV or JSON output paths for PLC, HMI, hardware, and VCI review commands.
- Added PLC verification-loop commands for online compare, guarded PLCSIM Advanced software download, online status checks, and guarded CPU start/stop attempts where Siemens Openness exposes runtime control.
- Fixed attachment to a running TIA instance with one already-open project so downstream PLC and VCI operations share the selected project context.
- Added `list-hmi-tags --root-path` for fast enumeration of a known Unified HMI tag subtree.
- Raised supplied OpenCode MCP timeout defaults to 600 seconds for long-running TIA Portal reads.
- Added confirmed `remove-hmi-logging-tag` and `delete-hmi-data-log` tools, with reference checks that prevent deletion of an in-use Unified HMI data log.
- Added batch Unified HMI trend lifecycle tools for previewable creation, logging-tag removal, and safe unreferenced data-log deletion.
- Made CI report when Siemens-dependent build/format/tests are skipped while still running restore, dependency vulnerability, config, documentation, and skill-sync validation.
- Centralized repository build metadata, pinned the C# language version, added an `.editorconfig` and CI format check, removed unused build packages, and added a cleanup script for generated artifacts and test deployment folders.

### Release validation

- Validated the complete V21-only worker/CLI/MCP architecture, state-bound blueprint lifecycle, API compatibility diagnostics, release packaging, and representative live PLC, Unified HMI, hardware, safety, multiuser, and security reads.
- Confirmed successful independent-machine use without recording private machine, project, device, or user identifiers.
- Declared TIA Portal V21 as the only supported major version; future V22 support requires a separate worker package and compatibility validation.

## [0.1.0] - 2026-05-07

### Added
- Initial beta release of the OpenTiaToolkit CLI, Core library, and MCP server.
- Shared command architecture for portal, project, device, PLC, and Unified HMI workflows.
- Interactive CLI REPL mode plus single-shot command execution.
- MCP server exposing the same command surface for agent and harness integrations.
- TIA Portal V21 Openness integration as the current supported and validated target.
- PLC operations for browse, compile, import/export, tag management, block operations, and rename workflows.
- Unified HMI operations for screen/item browse and mutation, JSON export/diff/import, targeted JSON patches, capability inspection, faceplate interface probing, health checks, and label proximity auditing.
- Codex plugin package with the OpenTiaToolkit MCP configuration and HMI Unified editing skill.
- MCP client configuration snippets for Codex, Claude Desktop, Claude Code, Google Antigravity, and VS Code.
- Unit coverage for command parsing, routing, output formatting, composition, MCP tool bridging, JSON patching/import/diff behavior, and helper services.
- Opt-in live integration tests for real TIA Portal validation.

### Removed
- Siemens Openness PDF manuals from the repository; users should refer to Siemens documentation for official API manuals.
- Internal HMI workflow TODO notes and local machine validation artifacts.
- Placeholder unit test and hard-coded `test-find-replace` CLI command.
