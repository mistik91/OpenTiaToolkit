# TIA Portal Version Support

## Overview

OpenTiaToolkit targets the **TIA Portal V21 release line** with its V21 worker. No compatibility is claimed for another major version until a dedicated worker package, Siemens API baseline, binary compatibility profile, and live workflow suite have been implemented and validated for that version.

The unsigned [preview.15 installer](RELEASE_NOTES_1.0.0-preview.15.md) ships both the V21 compatibility worker and the native V21.1 worker. The Claude Desktop MCPB ships only the compatibility worker. Check `doctor` for the selected Portal release, worker path and API version. [Build from source](../README.md#build-from-source) · [Native V21.1 worker](#optional-native-v211-worker)

V21 remains the baseline for the following components.

- the project references in `src/`
- the default V21 Openness API reference path used during build
- the default integration-test paths
- the current assembly resolver preference order

## Support Levels

| Version | Status | Notes |
|---------|--------|-------|
| **V21** | Supported baseline | See the validation section for the exact API profile and scoped acceptance evidence. |
| **V21.1** | Scoped compatibility and native validation | The [V21 compatibility workflow evidence](#v211-compatibility-validation) and [optional native worker](#optional-native-v211-worker) cover different API profiles. |
| **Later V21 updates** | Unqualified | Automatic discovery requires the V21 compatibility API. Each update needs its own live validation. |
| **V22 and future major versions** | Unsupported runtime | A dedicated worker and compatibility validation will be required. |
| **V20 and earlier** | Unsupported runtime | Earlier project and archive formats can use the Siemens migration path where Siemens supports direct migration. |

## V21 API Surface Used By This Repo

The repo targets the V21 modular Openness API layout:

- `Siemens.Engineering.Base.dll`
- `Siemens.Engineering.Step7.dll`
- `Siemens.Engineering.WinCCUnified.dll`
- `Siemens.Engineering.Startdrive.dll`
- `Siemens.Engineering.Safety.dll`
- `Siemens.Engineering.SafetyValidation.dll`

Common V21 PLC surfaces used by the toolkit include:

- `PlcSoftware.BlockGroup`
- `PlcSoftware.TypeGroup`
- `PlcSoftware.TagTableGroup`
- `PlcSoftware.ExternalSourceGroup`
- `PlcSoftware.TechnologicalObjectGroup`
- `GetService<ICompilable>()` for software compilation
- `Project.GetService<VersionControlInterface>()` for VCI workspaces and synchronization

Common V21 hardware surfaces used by the toolkit include:

- `Project.Devices.CreateWithItem(...)` for catalog device and GSDML DAP instantiation
- `HardwareObject.CanPlugNew(...)` and `HardwareObject.PlugNew(...)` for module/submodule composition
  - `DeviceItem.Addresses` and writable `Siemens.Engineering.HW.Address.StartAddress` for process-image IO assignment
  - Startdrive `DriveObjectContainer`, `DriveObjects`, `Telegrams`, telegram `Addresses`, and guarded telegram mutation methods for native SINAMICS IO assignment
- `Project.HwUtilities.Find("ModuleInformationProvider")` for module identifier discovery
- `DeviceItem.GetService<GsdDeviceItem>()` for raw GSD/GSDML parameter records
- `DeviceItem.GetService<NetworkInterface>()` for subnet and IO-system connectivity
  - `NetworkInterface.Nodes` and `IoConnectors`, with attribute access for PROFINET IP, station name, and device-number configuration

Refer to the official Siemens Openness documentation for the detailed V21 API surface.

## Feature Notes

### PLC software tree

`get-software-tree` is implemented against the V21 PLC software containers and currently enumerates:

- blocks
- types
- tag tables
- external source files

The tree is built from the actual V21 software object model instead of placeholder nodes.

### PLC compilation

`compile-software` uses the V21 compile service exposed via `ICompilable`.

Current behavior:

- compilation is executed against the open PLC software
- error and warning counts come from the Siemens compiler result
- the optional `password` argument is currently accepted for command compatibility but is not used by the V21 compile-service call path

### Block creation

The public `create-block` command is enabled in the shared CLI/MCP command registration.

During V21 validation on the current test project, the loaded `PlcBlockComposition` surface exposed `CreateFB(...)` and `CreateInstanceDB(...)`, and `CreateFB(...)` only accepted the `ProDiag` language in this context. Treat generic FC/DB/OB/UDT creation as unsupported until a broader V21-safe implementation is added and validated.

### SIMATIC SD document import/export

Document-based block import/export is available in the supported V21 workflow.

### Version Control Interface (VCI)

The VCI command surface is validated against TIA Portal V21 and uses `Siemens.Engineering.VersionControl` from `Siemens.Engineering.Base.dll`.

Validated V21 behavior includes:

- workspace creation, listing, deletion, and reconnecting an existing `.vci` repository
- S7DCL (`SimaticSD`) mapping for individual FC and GlobalDB objects
- filtered block synchronization and PLC traversal across blocks, PLC types, tag tables, and technological instance DBs
- compact bulk results by default, with skipped unmapped object details available through `include-skipped=true`
- comparison state handling: Siemens rejects `Synchronize(...)` for an `Equal` mapped object, so equal content is treated as an already synchronized success
- repository reopening: omit the workspace language when attaching an existing repository whose `.vci` metadata already defines it

### Generic hardware engineering

The hardware command surface is validated on V21 with an IFM AL1403 PROFINET IO-Link master GSDML and SINAMICS Startdrive devices. The generic toolkit is not tied to those products: it discovers installed catalog identifiers, resolves hierarchical hardware targets, handles transactional topology/network edits, configures PROFINET identity and device-number attributes, relocates process-image IO address assignments, manipulates supported Startdrive telegram configuration, and reads or writes guarded GSD parameter records.

Validated V21 behavior includes:

- creating a GSDML device/DAP in a transaction
- addressing catalog-created child modules and plugging an IO-Link submodule
- reading and guarded-writing a GSD parameter dataset
- connecting the discovered PROFINET `NetworkInterface` item to an existing subnet and IO system
- reading and writing guarded PROFINET address attributes on a node exposed through `NetworkInterface.Nodes`
- configuring PROFINET station name and IO device number through their owning network children
- changing process-image IO start assignments and supported Startdrive telegram properties in dry-run transactions
- rejecting unsupported Startdrive structural edits through device capability checks or TIA safety authorization
- dry-run rollback with no remaining temporary hardware item

See [HARDWARE_AUTOMATION.md](HARDWARE_AUTOMATION.md) for the generic contract and device-skill boundary.

## Build Reference Path

The project files use the `TiaPortalPublicApiPath` MSBuild property for Siemens Openness references.

The default is the standard TIA Portal V21 installation path:

```text
C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48
```

Most users do not need to configure anything. For non-standard installations, override it at build time:

```powershell
dotnet build OpenTiaToolkit.sln /p:TiaPortalPublicApiPath="D:\Siemens\Portal V21\PublicAPI\V21\net48"
```

## Assembly Loading

The CLI and MCP choose the highest installed V21-line release that registers the V21 compatibility API. Set `OPEN_TIA_PORTAL_VERSION` to an exact release such as `V21` to pin the host, or use `auto` for automatic selection. The installation root overrides `OPEN_TIA_PORTAL_ROOT` and `TiaPortalLocation` also pin the installation. Each worker loads one API profile from the selected installation for its lifetime. A V21.1 session uses the optional native worker when both its package and the native WinCC Unified SDK are available.

In automatic mode, `list-instances` can list instances from multiple releases. `connect-instance` routes by PID and `open-tia-portal --portal-version V21` selects an installed release for a new instance. Disconnect an active attachment before changing releases.

To pin the CLI or MCP host to V21 on a side-by-side installation:

```powershell
$env:OPEN_TIA_PORTAL_VERSION = 'V21'
.\OpenTiaToolkit.CLI.exe doctor --format json
```

Check `portalRoot` and `portalFileVersion` to identify the selected Portal binaries, `opennessApiDirectory` and `opennessAssemblyVersion` to identify the worker's API, and `startdrive` for the installed Startdrive assembly and file version. The V21 worker uses assembly version `21.0.0.0` on both releases. A passing API comparison covers the V21 compatibility surface. V21.1 native API features and live workflows require their own validation.

`open-project` and `retrieve-project` choose Siemens' upgrade API for recognized project and archive formats older than V21. V21-line inputs open without migration by default. The optional `upgrade` argument overrides the detected choice. Siemens Openness determines which source releases it can migrate directly. The compatibility API rejects saves that would raise the minimum Portal version. Save As can produce a newer-format copy and reports its actual path and file extension.

## Optional native V21.1 worker

Unified HMI master-copy and engineering recipe operations use the native V21.1 profile. Check `capabilities.hmiMasterCopies` and `capabilities.hmiParameterSets` after selecting a Portal instance. Master copies also require `Siemens.Engineering.WinCC.dll` in the selected V21.1 PublicAPI. The selected device version determines which parameter set operations Siemens accepts. [Unified workflow and verification](UNIFIED_MASTER_COPIES_AND_RECIPES.md)

The native worker loads the `21.1.0.0` Openness assemblies from `PublicAPI\V21.1\net48`. A product staged with `-IncludeNativeV211` includes that worker. The compatibility worker handles V21 sessions and V21.1 sessions without the native worker or SDK. Use `doctor` to check the selected assembly and `capabilities` to check standalone screen exchange. Live native validation covered screen exchange and mapped VCI screen synchronization on WinCC Unified PC Runtime. [WinCCML screen exchange](WINCCML_SCREEN_EXCHANGE.md)

For project integrity and existing PLC tag checks, use the native V21.1 worker and review the separate entries under `capabilities.validation`. [Project and PLC tag validation](PROJECT_AND_PLC_TAG_VALIDATION.md)

[Offline declaration inspection](HARDWARE_AUTOMATION.md#offline-hardware-declaration-inspection) works with either worker without a Portal session. The source build also supports [offline comparison and compatibility analysis](HARDWARE_AUTOMATION.md#compare-hardware-declarations-offline) on both workers. These reports do not query the installed hardware catalog.

[Hardware declaration import](HARDWARE_AUTOMATION.md#hardware-declaration-import) requires the native V21.1 worker. Check `data.hardwareDeclarationImport.applyAvailable` in `capabilities` and `data.applyAvailable` in the preview. Older workers may expose only the preview.

[New PLC provisioning](HARDWARE_AUTOMATION.md#import-and-provision-a-new-plc) requires the post-candidate source build and the native V21.1 worker. Check for `import-and-provision-plc` as well as native import availability. Qualification covers a CPU 1511-1 PN V2.9 in an empty standalone project on V21.1 Hotfix 1.

[Device compilation](HARDWARE_AUTOMATION.md#device-compilation) is available in both worker builds for standalone projects. It depends on the selected station exposing a Siemens device compiler. Live tests of device compilation and hardware declaration persistence used native V21.1 both before and after Hotfix 1. The intermittent session loss during verification did not recur in the repeat run. Its cause remains unknown.

[Hardware declaration export](HARDWARE_AUTOMATION.md#hardware-declaration-export) requires the native V21.1 profile, a standalone project and an appropriate STEP 7 license. Check `data.hardwareDeclarationExport.available` in the `capabilities` response and review device coverage after export. See the [preview.15 qualification report](PREVIEW15_ACCEPTANCE.md) for the tested round trip, blocked cases and compiler diagnostics.

Standalone PLC alarm text documents and library translation workbooks use the native V21.1 worker. Check `capabilities.plcAlarmTextDocuments` and `capabilities.libraryTextExchange` after selecting a Portal instance. Mapped alarm text lists use the VCI capability checks. [Portable alarm texts and library translations](PORTABLE_ALARM_AND_LIBRARY_TEXTS.md)

## Testing Guidance

Integration tests are designed for a locally installed TIA environment and a real test project.

You can override the default paths with:

- `OPEN_TIA_TEST_PROJECT_PATH`
- `OPEN_TIA_TEST_EXPORT_PATH`
- `OPEN_TIA_TEST_OUTPUT_PATH`

When in doubt, validate new PLC behavior against **TIA Portal V21** first.

## Exact validated profile

The executable `doctor` command compares the installed API with [the committed V21 binary compatibility profile](../compatibility/tia-v21.json) and [public-surface baseline](../compatibility/tia-v21.api.json). The current validated file versions are Base/Step7/Safety/SafetyValidation `2100.0.121.1`, WinCC Unified `2100.200.5.1`, and Startdrive `2100.2.2302.1`. Exact SHA-256 and public-surface hashes remain machine-readable and are also reported by `capabilities`, `describe-api`, and `diff-api-profile`.

A V21 installation with different hashes may be a legitimate Siemens update. Compatible public API surfaces produce visible doctor warnings; they do not qualify live workflows. Keep the committed baseline intact while validating affected workflows and recording the exact measured hashes and limits. The [preview.8 matrix](PREVIEW8_ACCEPTANCE.md) records scoped installed acceptance with drift on Update 2 Hotfix 1 and Update 3, including a measured Startdrive V21 Update 1 binary. Those results do not qualify every feature on either update or remove the diagnostic warnings. Baseline replacement requires a separate reviewed compatibility change.

The [Unified HMI WinCCML validation](HMI_TAG_WINCCML_VALIDATION.md) records a grouped symbolic-tag round trip and exports with native structure definitions on the V21 profile.

## V21.1 compatibility validation

On 27 November 2026, the V21 worker passed its public API comparison on Portal `2101.0.147.1` with Startdrive `2101.0.2400.1`. All six V21 compatibility assemblies matched the committed public API surfaces and differed in binary hash. Doctor reports that drift against the V21 baseline.

With V21 and V21.1 running side by side, the worker started and independently attached to each release and inspected separate copies of the same V21 archive. Both copies exposed one PLC, two Unified HMIs, one VCI workspace with 164 mappings, and identical Startdrive telegram and I/O address data for the sampled G120C. Exporting the same PLC block produced SimaticML with `Engineering/@version` set to `V21` on Portal V21 and `V21.1` on Portal V21.1, while the worker used the V21 compatibility API on both.

Follow-up CLI and MCP checks confirmed PID-based selection, direct opening and retrieval for V21 projects, and automatic migration of V19 projects and archives to both releases. V21.1 rejected an ordinary save when it would raise the minimum project version. Save As reported the new `.ap21_1` path, and V21 reopened the original. Startdrive writes require separate qualification.

The V21 compatibility worker on V21.1 also passed live tests for exports and inbound sync across five VCI object kinds, connection of matching Unified screen and library UDT packages, and refresh of an existing Unified screen package. CLI and MCP expose the same catalog on V21 and V21.1, with runtime release checks for the newer operations. [VCI object workflow and limits](VCI_OBJECT_WORKFLOW.md)
