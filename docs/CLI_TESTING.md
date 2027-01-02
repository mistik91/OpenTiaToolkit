# CLI Testing Guide

Guide for running the CLI automation harness against the built executable and a real TIA Portal V21 project.

## Purpose

The CLI automation harness validates the shipped CLI surface end to end:

- help output and command discovery
- argument validation and negative paths
- real portal, project, PLC, and export flows
- mutation flows on a disposable project copy

The harness lives in [scripts/Test-CLI.ps1](../scripts/Test-CLI.ps1) and writes all generated files under `artifacts/cli-tests/`, which is git-ignored.

## Prerequisites

- TIA Portal V21 installed locally
- a real `.ap21` test project
- a PLC name that exists in that project
- a built CLI executable at `src/OpenTiaToolkit.CLI/bin/Debug/net48/OpenTiaToolkit.CLI.exe`

Recommended environment variables:

- `OPEN_TIA_TEST_PROJECT_PATH`
- `OPEN_TIA_TEST_PLC_NAME`
- `OPEN_TIA_TEST_HMI_PROJECT_PATH`
- `OPEN_TIA_TEST_UNIFIED_HMI_NAME`

The Unified HMI integration tests skip cleanly when `OPEN_TIA_TEST_HMI_PROJECT_PATH` does not point to an existing `.ap21` project.

The [WinCCML validation record](HMI_TAG_WINCCML_VALIDATION.md) covers reconciling a real grouped tag table and preserving native companion files. For a repeat run, restore an independent archive, export before the import, check collision preview and verified apply, and compare a fresh export before closing without saving.

## Openness Registration

Before live validation, check the exact worker that the test run will launch. Use a standard 64-bit PowerShell session.

```powershell
$worker = '.\src\OpenTiaToolkit.Worker.V21\bin\Debug\net48\OpenTiaToolkit.Worker.V21.exe'
$approval = & .\scripts\Register-OpennessAllowList.ps1 `
  -ExecutablePath $worker -SkipVersionedWhitelist -CheckOnly
if (-not $approval.Registered) {
    throw "Openness registration required for $($approval.Path)."
}
```

`-CheckOnly` reads the Openness allow-list and reports `Registered` for each checked key. A match uses the worker's absolute path, UTC modification timestamp, and SHA-256. For V21.1 native commands, pass the exact `OpenTiaToolkit.Worker.V211.exe` that the host will select. Keep the executable at that path through the live run.

### Request elevation for one registration

When registration is authorized and missing, use the exact trusted worker at its final staging path. From the ordinary test shell, use `RunAs` to elevate just the registration helper. Windows decides whether consent is required based on the workstation policy and the current account.

```powershell
$worker = (Resolve-Path -LiteralPath $worker).Path
$register = (Resolve-Path -LiteralPath '.\scripts\Register-OpennessAllowList.ps1').Path
$approval = & $register -ExecutablePath $worker -SkipVersionedWhitelist -CheckOnly
if (-not $approval.Registered) {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $arguments = '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "{0}" -ExecutablePath "{1}" -SkipVersionedWhitelist' -f $register, $worker
    $helper = Start-Process -FilePath $windowsPowerShell -ArgumentList $arguments -Verb RunAs `
      -WindowStyle Hidden -WorkingDirectory (Split-Path -Parent $windowsPowerShell) -PassThru
    if (-not $helper.WaitForExit(30000) -or $helper.ExitCode -ne 0) {
        throw "Openness registration helper did not complete successfully for $worker."
    }
    $approval = & $register -ExecutablePath $worker -SkipVersionedWhitelist -CheckOnly
    if (-not $approval.Registered) { throw "Openness registration did not match $worker." }
}
```

For direct registration from an administrator PowerShell session, run `.\scripts\Register-OpennessAllowList.ps1 -ExecutablePath $worker -SkipVersionedWhitelist`. Verify the registration with the read-only check.

Run the CLI or MCP test in the original shell. Use `doctor` to confirm `workerPath` and `portalRelease` before the headless smoke test.

Run build and test serially in the same workspace on Windows. Parallel build/test runs can leave `testhost` holding copied binaries and cause temporary file-lock warnings.

## Artifact Layout

Each run creates a timestamped folder:

```text
artifacts/cli-tests/<timestamp>/
  logs/
  exports/
  generated/
  copies/
  summary.json
  summary.txt
```

- `logs/`: one transcript per scenario
- `exports/`: read-only exported files
- `generated/`: mutation inputs and intermediate artifacts
- `copies/`: disposable project copies used by mutation tests
- `summary.txt`: human-readable pass/fail/skip summary
- `summary.json`: machine-readable summary

## Suite Overview

| Suite | Purpose | Real TIA Required | Mutates Fixture |
|------|---------|-------------------|-----------------|
| `Help` | Validates `help`, `--help`, `-h`, and `help <command>` across the exposed CLI surface | No | No |
| `Negative` | Validates unknown commands and missing/invalid arguments | No | No |
| `ReadOnly` | Exercises portal/project/PLC flows and export commands in one stateful CLI process | Yes | No |
| `Mutation` | Exercises mutation commands against a disposable project copy | Yes | Only the disposable copy |
| `All` | Runs `Help`, `ReadOnly`, `Mutation`, and `Negative` in sequence | Mixed | Only the disposable copy |

## Recommended Commands

```powershell
# Build first
dotnet build OpenTiaToolkit.sln

# Help suite
powershell -ExecutionPolicy Bypass -File .\scripts\Test-CLI.ps1 -Suite Help

# Negative suite
powershell -ExecutionPolicy Bypass -File .\scripts\Test-CLI.ps1 -Suite Negative

# Read-only real-project suite
powershell -ExecutionPolicy Bypass -File .\scripts\Test-CLI.ps1 `
  -Suite ReadOnly `
  -ProjectPath $env:OPEN_TIA_TEST_PROJECT_PATH `
  -PlcName $env:OPEN_TIA_TEST_PLC_NAME

# Mutation suite on a disposable copy
powershell -ExecutionPolicy Bypass -File .\scripts\Test-CLI.ps1 `
  -Suite Mutation `
  -ProjectPath $env:OPEN_TIA_TEST_PROJECT_PATH `
  -PlcName $env:OPEN_TIA_TEST_PLC_NAME
```

Optional harness switches:

- `-BuildFirst`: builds `OpenTiaToolkit.sln` before the suite
- `-RegisterAllowList`: targets the configured CLI executable. Use the worker procedure above for the isolated V21-line worker.
- `-CliPath`: points the harness at a different built executable
- `-OutputRoot`: overrides the default `artifacts/cli-tests` root

## Native GSD layout acceptance test

Use an authorized V21.1 worker and an installed `GSDML-V2.33-METALWORK-EB80-20210706.XML` profile. The test creates a separate headless instance and a disposable project under `%TEMP%\gsd-*`. It previews an explicit EB80 layout, checks rollback on a width mismatch and compares hardware and IO readbacks after saving and reopening the disposable project. The project and audit log remain available for diagnosis. Without the variable the test is skipped.

```powershell
$env:OPEN_TIA_GSD_ACCEPTANCE_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~GsdLayoutAcceptanceTests"
```

## Dual PROFINET acceptance test

Use the catalog versions in [DualProfinet.yml](../examples/hardware-declaration/DualProfinet.yml). The licensed test creates a disposable project under `%TEMP%\pn-*`. It requests an unavailable X8 node on a CPU 1515-2 PN, checks that the diagnostic identifies X8 and verifies rollback with empty device and network inventories. It then imports X1 and X2, checks IP addresses and masks on the CPU and both remotes, and verifies both IO systems and all eight IO assignments. It saves and reopens the scratch project to compare network and IO readback. The project and audit log remain available for diagnosis.

```powershell
$env:OPEN_TIA_DUAL_PN_ACCEPTANCE_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~NativeDualProfinetImport"
```

## Failsafe declaration acceptance test

Use an authorized V21.1 worker with the CPU 1511F-1 PN `6ES7 511-1FK01-0AB0/V2.9` and standard CPU `6ES7 511-1AK02-0AB0/V2.9` installed. The licensed test creates projects under `%TEMP%\fs-*`. It checks [F-CPU omission](HARDWARE_AUTOMATION.md#failsafe-declarations-and-protected-configurations), mixed inventory and rejection when the reviewed file changes to a failsafe or protected input. The test requires a matched manifest for the mixed package, no apply hash and empty device and network inventories after each rejection. It never submits those inputs to Siemens for import. Revisit the omission assertions if Siemens adds support.

```powershell
$env:OPEN_TIA_SAFETY_DECLARATION_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~SafetyDeclarationAcceptanceTests"
```

## Additive declaration acceptance test

Set `OPEN_TIA_ADDITIVE_DECLARATION_WORKER_EXE` to an authorized native V21.1 worker and run the test below with STEP 7 and the [independent addition](HARDWARE_AUTOMATION.md#independent-additions) catalog entries installed. It creates a disposable project under `%TEMP%\add-*`, saves one standard PLC and checks default rejection, dirty state, name and IP conflicts, subnet membership, IO overlap and slot validation. It forces a mismatched interface identifier after creating all three devices, checks recovery flags, reopens the scratch project, verifies rollback and tests a valid addition in memory. It saves that disposable baseline, reopens it and exercises the existing-controller selector, PROFINET number and IO collisions, changed-selector rejection, replay rejection, late rollback with IO readback and verified attachment of a second station. It then tests appending modules to the first station, including a selector for the wrong existing station, an occupied slot, an unsupported extra submodule, an overlap with the second station, reversed subnet references, rollback with tree and IO readback, and unchanged network membership.

```powershell
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~AdditiveDeclarationAcceptanceTests"
```

## Startdrive declaration acceptance tests

Use an authorized native V21.1 worker with Startdrive, a STEP 7 license and the two [tested drive catalog entries](HARDWARE_AUTOMATION.md#startdrive-and-sinamics-coverage). These opt-in tests create disposable source and target projects under `%TEMP%\sd-*`. They check the main telegram, rejection of empty drive-only exports and omission of the drive from mixed PLC exports. On the empty target, the mixed package must fail preview. Handwritten YAML for the same drive must remain inspection-only. Neither case may issue a preview hash or change the device or network inventory. Revisit the expected omissions if Siemens adds declaration support.

```powershell
$env:OPEN_TIA_STARTDRIVE_DECLARATION_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~StartdriveDeclarationAcceptanceTests"
```

## ET 200 family acceptance tests

Use a licensed, authorized native V21.1 worker and the catalog versions in [ET 200MP and module variants](HARDWARE_AUTOMATION.md#et-200mp-and-module-variants). Each case creates a disposable project under `%TEMP%\io-*` and retains it with its audit log. The ST case first checks that Siemens identifies the failing module and slot for a misplaced head and an SP input module in an MP station. After each rejection it checks rollback and reads back empty device and network inventories. Both MP cases check six assignments including both directions of the combination module. The SP case checks the 8-bit variants and the server module. All three check both IP addresses and masks, the controller binding and device number, then compare the tree, IO and network after save and reopen. Run compile diagnostics separately.

```powershell
$env:OPEN_TIA_ET200_FAMILY_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~Et200FamilyAcceptanceTests"
```

## ET 200SP acceptance test

Use an authorized V21.1 worker and the catalog versions in [Et200Sp.yml](../examples/hardware-declaration/Et200Sp.yml). Each opt-in test creates an isolated project under `%TEMP%\et-*` and leaves the scratch project and audit log for diagnosis.

- The first case imports the example unchanged.
- The second moves the analog input in a scratch copy. Byte 20 duplicates the digital input start and must block preview approval. Byte 21 overlaps the digital input during apply. The test checks rollback and rereads the empty device and network inventories before previewing and applying the adjacent start at byte 22.

Both cases verify the controller, byte starts, inclusive ends and widths for all four assignments. Independent reads check PROFINET device number 17 on SeedIO, the SeedPN subnet and the server module in slot 5. Each test saves and reopens the disposable project to compare hardware, IO and networks. Hardware compilation is separate.

```powershell
$env:OPEN_TIA_ET200SP_ACCEPTANCE_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~NativeEt200SpImport"
```

## Compile-ready PLC references

This licensed V21.1 HF1 experiment separates PLC configuration from HWD transport. It uses only fresh disposable projects and the three [reference configurations](HARDWARE_AUTOMATION.md#compile-ready-reference-configurations). No online connection, safety login, download or change to a user project is involved.

1. For each unmodified example, import into a new empty project. Compile the PLC device, record Siemens counts and export to a new directory. Keep every stage separate.
2. On that test CPU only, use the Siemens engineering workflow to provision a full-access password while retaining `NoAccess`. The isolated qualification harness used `PlcAccessLevelProvider.SetPassword` with `PlcProtectionAccessLevel.FullAccess`. Compile and export again. Retain this **independent access-only control** before continuing.
3. Protect confidential configuration with a different temporary credential via `PlcMasterSecretConfigurator.Protect`. These are native Openness services, not CLI options. The experiment used random in-memory secure strings and discarded them. Never put passwords in arguments, YAML, logs, fixtures or source control. Keep the resulting projects private and disposable.
4. Compile each station, export and review diagnostics. Save only the owned reference and close it. Reopen in a fresh Portal session. Repeat compilation and compare the YAML and lock bytes. Use the packaged native worker on a separate copy to verify `compile-device` and compare exports including the toolkit manifest before and after compilation.
5. Inspect the complete protected package and preview against a new empty target. Require `safety.blocksImport=true`, no approval hash and unchanged empty inventory. Stop if those checks fail. Do not apply a protected package.
6. In the empty target, independently inspect and preview the original access-only control from step 2. Compare its YAML and lock with the baseline from step 1 before authorizing a test import. Verify committed hardware, compile the PLC and compare a new export. Record compiler errors separately even when both files match.

The vendor-free regression `CompletePlcExportStillRequiresProtectionReview` checks the preview decision with matched manifests. It does not exercise credential provisioning or the Siemens compiler.

## Import and provision PLC acceptance

Use the [credential setup](HARDWARE_AUTOMATION.md#import-and-provision-a-new-plc) with disposable Windows generic entries and a new pair ID for each case. Use three independent copies of an archived empty project on a licensed native V21.1 worker. Test the original HandPLC, Et200Sp and Et200Mp declarations. Never write temporary secrets into the test report.

- Verify a protected export stays inspection-only without credential entries. Require refusal for missing or identical credentials, wrong station, wrong project, ordinary import approval, missing confirmation and a credential revision changed between preview and apply. Check that the target remains empty.
- Confirm that a populated target is rejected even when the requested credential pair is missing. Test missing transaction outcomes and cancellation with the host tests. Never infer that credentials were absent after loss of a response.
- On a disposable target only, exercise a confidential password rejected by the Siemens policy. Verify rollback with empty device and network reads and reject replay of the consumed approval.
- Preview again with a valid pair, apply, verify the in-memory commit and reject replay. Compile every station and inspect the protected export. Save the owned test project explicitly. Reopen a copy in a fresh worker and compare inventory, tree, IO, networks, YAML, lock and manifest. Compile again. Check the original empty archive hash and remove only the temporary test entries.

On V21.1 HF1 the MCP campaign passed these cases, including verified rollback on the standalone PLC. All five devices compiled with zero errors. Initial PLC warning counts were 1, 1 and 2 respectively. Fresh-session compiles returned zero warnings. No login, download or commissioning was tested.

## Scoped hardware qualification

The [Phase 11 developer experiment](SCOPED_HARDWARE_INVENTORY.md) uses isolated V21.1 executables and a pinned disposable ET 200MP fixture. Run `./scripts/Test-ScopedQualificationCases.ps1` in PowerShell 7.2 or newer for the offline cases. The live test separates inventory, fixture setup, forced rollback, commit, save and independent reopen. A passing transaction can still have compiler errors. This experiment adds no CLI or MCP commands and leaves the additive import requirements unchanged.

## Native hardware declaration acceptance test

Run this opt-in test on a licensed V21.1 installation with an authorized native worker built from the same checkout. Set the path to your actual worker executable.

```powershell
$env:OPEN_TIA_HWD_ACCEPTANCE_WORKER_EXE = 'C:\Build\OpenTiaToolkit.Worker.V211.exe'
dotnet test tests/OpenTiaToolkit.Tests -c Release --filter "FullyQualifiedName~NativeImportRollsBackLostFieldsAndPersistsOnlyOnExplicitSave"
```

The test starts a separate headless Portal and creates a disposable project under `%TEMP%\hwd-*`. It verifies rollback when Siemens drops a requested setting, rejects reuse of a preview, imports a handwritten PLC and compiles its software. One case closes without saving and checks that the reopened project is empty. The other explicitly saves the disposable import and verifies the reopened inventory, YAML and lock bytes. Both cases reject missing or incorrectly cased device names and relative or mismatched project paths, compare a fresh export after rejection and run the device compiler. A passing test confirms diagnostic reporting even when Siemens reports configuration errors. The scratch directory retains the project and audit log for diagnosis. Without the environment variable the test is skipped.

## What The Harness Covers

### Help

- general help output
- `--help` and `-h`
- `help <command>` for every command currently registered by the CLI host

### Negative

- unknown command handling
- help for unknown commands
- missing required arguments
- invalid command values such as unsupported block types

### ReadOnly

The `ReadOnly` suite is designed to keep state alive inside one CLI process so the test matches real operator workflows and `--script`-style automation.

It covers:

- `list-instances`
- `open-tia-portal`
- `connect-instance` when an external TIA instance is already open
- `connect-portal`, `disconnect-portal`, and `portal-status`
- `open-project`, `get-project-info`, and project session handling
- `list-devices`, `list-plcs`, `list-hmis`, and project tree inspection
- `open-plc`, `get-software-tree`, `compile-software`, `compare-software`, guarded `download-software` dry-runs, `get-online-status`, `start-cpu`, `stop-cpu`, `get-blocks`, `get-block-info`, and `search-blocks`
- XML export commands such as `export-block`, `export-plc`, `export-type`, and `export-types`
- SIMATIC SD document export commands `export-block-as-docs` and `export-blocks-as-docs`

Applied PLC downloads are not part of the generic `ReadOnly` suite. Validate `download-software --dry-run=false --confirm=true` only against an explicitly configured PLCSIM Advanced target. For fail-safe projects, prefer `--only-changes=true`; Siemens Openness may reject full fail-safe software loads even when the simulator connection is valid.

Behavioral probe tests additionally require a local PLCSIM Advanced Runtime API, one powered simulator whose controller identity matches the selected TIA PLC, a configured simulator download connection, and uniquely named disposable FC/DB/OB targets. Validate the package/vector and simulator discovery first. A successful live test must return `Verified`, pass every vector assertion, preserve the recorded baseline compare differences, report both cleanup flags, and leave no disposable blocks or runtime tags. If the process is interrupted, run `recover-plc-code-behavior-probe` and require non-reusable `Failed` evidence with `cleanupProven=true` before retrying.

### Mutation

The `Mutation` suite starts by creating a disposable copy with `save-as-project`, then runs all mutation checks against that copy.

It covers:

- `create-block`
- `modify-tags`
- `find-replace-tags`
- `find-replace-db-members`
- `find-replace-udt-members`
- `delete-blocks`
- XML block import/export roundtrips using an existing exportable block
- SIMATIC SD instruction validation and exact-target guarded roundtrips using `validate-plc-documents`, `plan-block-document-import`, and `apply-block-document-import`, including stale-state rejection, forced compile-failure rollback, restored-hash equality, and low-level export/import commands
- persistent multi-block PLC code transactions, including whole-set preflight, canonical result hashes, forced final-compile failure, reverse-order full rollback, persistent manifest discovery, and cleanup
- versioned behavioral vector/package validation, exact PLCSIM capability fingerprints, evidence matching, and interrupted-run recovery; the applied end-to-end path is an explicit simulator-only live test
- type XML roundtrips using `export-type`, `export-types`, `import-type`, and `import-types`

## Expected Skips

Some scenarios are intentionally treated as skips instead of failures when the environment does not support them:

- `connect-instance` is skipped if no external TIA Portal instance is already running
- export scenarios are skipped if the chosen fixture project does not contain an exportable probe block or type
- the created ProDiag block export/import probe is skipped when TIA V21 marks the block as know-how-protected

This lets the harness distinguish between:

- a real CLI regression
- a project-content limitation
- an environment precondition that was not present for that run

## Current V21 Notes

- The current validated fixture supports positive XML export/import and SIMATIC SD document export/import for blocks
- The current validated fixture supports positive XML export/import for PLC types
- SIMATIC SD testing is currently block-focused because the CLI surface does not expose document-format type commands
- Newly created ProDiag blocks can still be non-exportable in V21 because of know-how protection; the harness treats that as an expected skip, not a product failure

## Reading Results

Start with `summary.txt`, then open the scenario log under `logs/` for the failing or skipped case.

Typical triage order:

1. `summary.txt`
2. matching transcript in `logs/`
3. generated or exported artifacts in `generated/` or `exports/`
4. disposable project copy in `copies/` if the failure only happens after mutation
