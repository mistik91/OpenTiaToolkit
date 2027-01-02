# Generic Hardware Automation

OpenTiaToolkit exposes vendor-neutral TIA Portal hardware primitives. A device-specific agent skill can translate a manufacturer's GSDML or setup guide into these operations without adding product knowledge to the core toolkit.

The toolkit checks the selected controller interface, I/O system and subnet before adding an AutomationML station. Resolve any target conflicts in preview before applying. [AutomationML configuration](AUTOMATIONML.md) · [Preview.12 release notes](RELEASE_NOTES_1.0.0-preview.12.md)

## Compare hardware declarations offline

The source build after preview.15 qualification adds two read-only commands for both worker profiles. No Portal session, license check or live catalog lookup occurs. Use absolute paths and keep each file beside its original companions. The [inspector's file limits and MCP policy](#offline-hardware-declaration-inspection) apply to both packages, including the optional lock and manifest.

```text
compare-hardware-declaration --source-path="C:\Exports\Before\Hardware.yml" --comparison-path="C:\Exports\After\Hardware.yml"
```

The first file is the baseline. Use `changes` to locate additions, removals and changed fields by path and source line. Named devices, modules, submodules, interfaces, subnets and IO systems match by exact declaration identifier. Membership lists match by interface reference. Renames appear as removal and addition. A reorder of shared rows produces `orderChanged`. Other lists compare by position. Comments, mapping order and scalar quoting are ignored. Scalar text is compared exactly.

- Check `declarationEqual` and `nameMappingsEqual` separately. A `lockName` difference refers to a project display name mapping. Added or removed subtrees count once. `changeCount` and `counts` cover all declaration and mapping differences. Only the first 200 are listed when `truncated=true`.
- Check `yamlBytesEqual`, `lockBytesEqual` and `manifestBytesEqual` for file identity. Two absent companions compare equal. Review both `source.provenance` and `comparison.provenance` even with zero changes. Manifest differences alone do not increment the change count. The export log is excluded.
- Structural fields such as IO starts, firmware, slots and IP addresses can show old and new values. Parameter values are withheld and unknown keys appear as `field`. Installation dates remain visible as `InstallationDate` changes so you can distinguish them from IO and protection changes. Treat reports as private engineering data.
- Identical declarations can be incomplete or differ in [PLC credential state](#compile-ready-reference-configurations). For a real round trip also compare live device, tree, IO and network reads and compile separately.

## Analyze hardware compatibility offline

```text
analyze-hardware-compatibility --source-path="C:\Exports\After\Hardware.yml"
```

Review `nextStep` and `blockers` before using the per-device suggestions. `inspectionOnly` means stop. `reviewSourceCoverage` means the source has unknown coverage, as with a handwritten example. `reviewNativePreview` means a complete manifest was found and this screen found no blocker. No result validates a target, issues an approval hash or proves importability.

| Device route | Suggested next check |
| --- | --- |
| `preserveAndReview` | Preserve protected or failsafe configurations and obtain an engineering review. |
| `driveReview` | Check the original [Startdrive configuration and telegrams](#startdrive-and-sinamics-coverage). |
| `gsdLayoutReview` | [Compare a GSDML profile](#compare-gsdml-slots-offline) before considering a separate station layout plan. |
| `manualReview` | Identify omitted equipment or check [exact variants and layouts rejected on V21.1 HF1](#et-200mp-and-module-variants). |
| `catalogReview` | Verify unfamiliar hardware against the intended catalog and firmware. |
| `nativePreviewReview` | A station head matches a reference fixture. Review every module and the whole package before a separate native preview. |

`devices` lists declared rows and omissions recorded by a matching manifest. A stale manifest cannot supply missing equipment. Review all `reasons` even when one route takes precedence. The screen also flags the CPU 1514SP F-2 PN article observed missing in the mixed-project export. `inspectionSafety` retains the original inspector's findings. `referenceHead` and `matchesProvisioningCpu` describe hardware matches only. Neither implies approval for the station or the package.

The mixed-project qualification reported four stations requiring safety review, nine GSDML devices, eight drives and three other omissions. Repeated exports compared equal but both covered only 12 of 24 devices.

## Offline hardware declaration inspection

Available in preview.15. Use either worker with no open project. Point the CLI or MCP tool at one UTF-8 declaration, including files with the double extension `.hwl.yml`. Use an absolute path because the worker has its own working directory. After a Release build, open a fresh PowerShell session in the repository root and try the [handwritten PLC example](../examples/hardware-declaration/HandPLC.yml). The first three lines select the matching local worker for this shell.

```powershell
$env:OPEN_TIA_PORTAL_VERSION = 'V21'
$env:OPEN_TIA_WORKER_V21_EXE = (Resolve-Path .\src\OpenTiaToolkit.Worker.V21\bin\Release\net48\OpenTiaToolkit.Worker.V21.exe).Path
$env:OPEN_TIA_WORKER_EXE = $env:OPEN_TIA_WORKER_V21_EXE
$source = (Resolve-Path .\examples\hardware-declaration\HandPLC.yml).Path
& .\src\OpenTiaToolkit.CLI\bin\Release\net48\OpenTiaToolkit.CLI.exe inspect-hardware-declaration --source-path="$source" --format json
```

By default the inspector reads only the selected declaration and its optional same-base companions. For `Station.hwl.yml` these are `Station.hwl.tia.lock.json` and `Station.hwl.opentia.json`. The export log is unnecessary. The worker limits each input to 32 MiB. MCP also enforces its allowed roots and file size limit on every file, including companions. The MCP default is 16 MiB per file (`OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES`). Keep the original files unchanged when troubleshooting.

- `valid` covers the offline structural checks. Inspect `diagnostics`, `inventory`, `devices`, `subnets`, `ioSystems` and `safety`. The inspector reports declared modules, firmware, interfaces, IO start addresses, explicit controller roles and parameter flags. It cannot infer full address ranges without widths, identify every CPU from an order number or validate safety settings.
- Review repeated IO start addresses by direction and controller. A missing or ambiguous controller leaves address conflicts unresolved. A GSDML module repeated in a nested and a top-level slot merits a catalog check. Keep both entries intact during diagnosis.
- Invalid YAML, duplicate slots under the same parent, duplicate or unresolved interface references within a list and inconsistent lock references fail inspection. A malformed lock caused a V21.1 session to terminate in local qualification. Never submit it to Portal. Preserve the package for diagnosis.
- `provenance.status=matched` means the export manifest matches the YAML and lock hashes and inventory. This detects drift but does not authenticate the author. Check `provenance.deviceCoverage` and `skippedDevices`. With a missing or stale manifest, coverage is unknown. A matching lock alone cannot establish completeness.
- `nativeValidationPerformed=false` always applies. Catalog support, license checks, actual IO assignment and compilation require separate verification. The handwritten example demonstrates structure only. Native testing found missing controller credential settings during compilation.

### Failsafe declarations and protected configurations

Check `data.safety` on export and inspection, or `data.source.safety` on import preview. When `blocksImport=true`, keep the package for inspection. No apply hash is issued. A false result means this screen found no blocker. Catalog support, project eligibility, native import, compilation and functional safety still require separate checks.

| Field | How to interpret it |
| --- | --- |
| `failsafeParameterCount` | Counts detected safety keys, including disabled settings. The screen recognizes common failsafe and PROFIsafe keys, including compact spellings such as `FDestAdd` and `FWDTime`. |
| `knownFailsafeModuleCount` | Counts recognized F-hardware order numbers in the YAML, even without safety parameters. |
| `defaultProtectionCount` | Counts recognized protection fields with the qualified values and locations. An access protection mapping counts once. |
| `unsupportedProtectionCount` | Counts flagged protection settings outside those defaults, including access control, authentication, credential and certificate fields. |
| `findings`, `findingsTruncated` | First 32 blocking findings by category and one-based YAML line. Values are omitted. Counts cover the full document. |

The initial article list covers seven catalog variants of the CPU 1511F-1 PN and the ET 200SP F-DI and F-DQ articles `6ES7 136-6BA01-0CA0` and `6ES7 136-6DC00-0CA0`. It is incomplete. Check `knownFailsafeDevices` on export and `provenance.knownFailsafeDevices` on inspection. A matching manifest can identify a skipped F-device even when both YAML counts are zero. Older manifests can lack this list. If the inventory is present, its field name must match exactly. Duplicate declaration identifiers are reported by line so nested names stay out of the error.

On V21.1 Hotfix 1 Siemens reported success but skipped `6ES7 511-1FK01-0AB0/V2.9`. The F-CPU alone yielded no usable package. With a standard PLC the export contained only the standard PLC. Inventory coverage and the original project archive matter even when the YAML looks ordinary.

The ordinary PLC control retained all six ET 200MP assignments, its device tree, network bindings and identical YAML, lock and manifest files when reopened in a fresh session. The hardware compiler still reported missing controller credentials and a dependent certificate error.

The qualified PLC export has module-level `AccessProtection` containing only `AccessLevel: NoAccess`. Module parameters include `MasterSecretConfiguration: WithoutPassword`, `ProtectionLevel: 4` and three security event summary defaults. Display protection and display write access defaults occur under submodule parameters. The toolkit checks the location and value of each supplied field and checks the verification export before commit. These observations describe a test fixture. Never change protection settings, remove safety parameters or discard a manifest to make an import eligible. Keep source files and logs private.

### Compare GSDML slots offline

When a declaration contains GSDML devices, supply one local vendor XML file per run. Use the actual declaration and matching profile in place of these example paths.

```powershell
$source = 'C:\Exchange\Station.yml'
$profile = 'C:\Exchange\GSDML-V2.33-Vendor-Station.xml'
& .\src\OpenTiaToolkit.CLI\bin\Release\net48\OpenTiaToolkit.CLI.exe inspect-hardware-declaration --source-path="$source" --gsdml-path="$profile" --format json
```

The inspector never searches for or installs profiles. It matches the declared filename ignoring case, then requires an exact device access point (DAP) ID. An unrelated filename, missing or ambiguous DAP, mixed profiles on one station, DTD or conflicting defaults fail the comparison. The same file policy applies to the XML. Check the returned `gsdmlAnalysis.sha256` against your intended revision. A filename match alone cannot verify the installed catalog.

Review `gsdmlAnalysis.stations[].slots` for each matching device. For any profiles still unexamined, run the comparison once per file using an explicitly selected local path. Each result lists all other declared profiles in `gsdmlAnalysis.otherFiles` regardless of previous runs. The comparison includes nested and top-level modules (M). Submodule (SM) positions belong to their parent. `UsedInSlots` indicates a default and `FixedInSlots` indicates a fixed module.

| Finding | Interpretation |
|---|---|
| `sameModule` | All declared IDs match the catalog occupant. TIA may still try to plug it twice. |
| `differentModule` | At least one requested ID differs. Check the intended module and IO width. |
| `catalogOnly` | The profile specifies an occupant without a corresponding module declaration. |
| `noCatalogDefault` | The profile specifies no default or fixed occupant. Allowed slot ranges remain unchecked. |

The inspector allows up to 16,384 expanded default or fixed slot assignments across the selected DAP definitions and up to 16,384 reported station slots in total. Slots found only in YAML count toward the report limit.

Review `multipleDeclarations` and the individual declaration paths independently of the finding. Keep the source intact. These findings do not change structural validity or authorize apply.

In disposable V21.1 Hotfix 1 tests, importing only the DAP populated seven slots on a PROMAG 100 and two on an EB80. Both full station imports failed. Reimporting TIA's own fresh exports of the two default configurations also failed, at PROMAG slot 2 and EB80 slot 0. The tested EB80 station requested four output bytes instead of the default sixteen. Stripping declarations could change the process image. GSDML declaration import remains blocked. These results cover the two tested profiles only.

## Hardware declaration import

Available in preview.15. Start with [offline inspection](#offline-hardware-declaration-inspection). For import, use a licensed native V21.1 session. The offline PowerShell example above pins its shell to the V21 compatibility worker. Start a separate session and check `doctor` and `capabilities`. Verify `data.hardwareDeclarationImport.applyAvailable=true` before planning a write.

### Hardware declaration import preview

By default use a clean, empty standalone disposable project in a separate Portal instance. For a populated copy see [independent additions](#independent-additions) or [extending an existing IO system](#add-stations-to-an-existing-io-system). During V21.1 testing, one session ended during the verification export after Siemens reported import success. A fresh session showed the saved project was still empty. If the connection drops, verify the project in a new session before retrying.

Confirm `data.Path` with `get-project-info`. In one interactive CLI or MCP session, pass absolute paths for both files. Preview is the default.

```text
import-hardware-declaration --expected-project-path="C:\Engineering\Empty\Empty.ap21_1" --source-path="C:\Exports\Hardware.yml" --dry-run=true
```

- Review `target`, `blockers`, `source.provenance`, `source.safety` and `source.diagnostics`. A mismatched project, proxies, unsaved edits, stale manifests or known partial exports block the operation. By default any device or subnet also blocks import. Invalid lock mappings fail before native import. Handwritten YAML without a manifest has unknown source coverage.
- Require `data.applyAvailable=true` on this preview. Check `applyBlockers` even if the command succeeded. Review the YAML itself before authorizing an import. The preview summarizes the inventory and omits parameter values. Keep the original package intact. Never delete companions, hardware or settings to bypass checks.
- Apply supports order-number modules with explicit versions, [multiple network interfaces](#multiple-profinet-interfaces) on a module and one level of submodules. Interfaces on submodules and deeper nesting are inspection-only. Each IO system needs one controller interface. [Startdrive devices and potential SINAMICS components](#startdrive-and-sinamics-coverage), GSDML, unresolved IO diagnostics, detected failsafe parameters, external references and unrecognized protection settings are inspection-only. The verifier accepts the default protection fields observed in the V21.1 PLC fixture, including `NoAccess` and `WithoutPassword`. This does not certify safety or provision credentials. Review security settings separately.
- A lock must use version 1 name mappings and preserve device identifiers. A successful preview does not test the installed catalog or native importability.

### Scoped inventory investigation

The [Phase 11 read-only probe](SCOPED_HARDWARE_INVENTORY.md) checks direct Openness coverage and stability on disposable mixed projects. Its [scoped qualification experiment](SCOPED_HARDWARE_INVENTORY.md#phase-11b--scoped-dependency-analysis) tests a single ET 200MP slot against a fixed reference and tracks disconnected equipment separately. A separate [disposable transaction test](SCOPED_HARDWARE_INVENTORY.md#phase-11c--single-module-transaction-and-rollback) verifies one module addition and a forced rollback. Its [optional persistence check](SCOPED_HARDWARE_INVENTORY.md#phase-11d--persistence-and-mixed-project-preservation) saves a separate fixture copy and checks it after reopening. The published additive workflow still needs a complete export. Never use a matching probe result to override an import blocker.

### Independent additions

On V21.1 Hotfix 1, Siemens rejected a disjoint declaration on a populated project even with different device names. The default import still requires an empty project. Use `additive=true` only for an independent addition to a saved, populated standalone copy. Archive the project first.

```text
import-hardware-declaration --expected-project-path="C:\Engineering\Copy\Copy.ap21_1" --source-path="C:\Exports\Et200MpAddition.yml" --additive=true --dry-run=true
```

- Supply just the new hardware. The first reconstruction profile covers the CPU 1511-1 PN V2.9 and ET 200MP V4.1 head and module articles in [Et200MpAddition.yml](../examples/hardware-declaration/Et200MpAddition.yml). This handwritten example assumes one existing PLC already uses `PROFINETinterface_1`. Its new controller uses `PROFINETinterface_1_1`. Use one independent Ethernet subnet and IO system. TIA generates the S7 subnet ID. Start with a declaration designed for the target. Never strip IDs or lock files from an export to force eligibility. Lock mappings, connections to existing networks, edits, replacements and deletions are outside this profile.
- Give each X1 interface a distinct IPv4 host address on the same /24 network. Use decimal octets without leading zeros. Place the CPU and MP head in slot 1 of their respective stations and the MP IO modules from slot 2 onward. Declare IO addresses on submodule slot 1. Preview checks the supplied input and output ranges separately across all new stations, using the observed default widths of the five supported module articles. Different start bytes can still overlap. Apply verifies the lengths against TIA.
- Check `target.method=hardwareApi`, `target.devices`, `target.subnets`, `target.baselineSha256` and `target.baselineLockSha256`. The worker exports the current hardware under exclusive access. An incomplete inventory, export warnings, unsupported settings, name clashes or conflicting declared IP addresses prevent apply.
- Repeat `additive=true` on apply with the reviewed hash in the same session. The hardware API creates the new objects in a transaction. The worker verifies requested fields and checks that all previous declaration rows and name mappings are unchanged. Extra parameters are never assumed to have been written. A mismatch prevents commit.
- Expect `hardwareApiInvoked=true` and `nativeImportPerformed=false` for reconstruction. Check the transaction result even when the native importer was never called. Verified rollback requires a clean target with the original inventory and matching YAML and lock hashes. These checks cover exported hardware only. Verify software and compile separately.

In the disposable HF1 test, a saved CPU 1511-1 PN with the default X1 address was already present. A head in slot 0 was caught during review and now blocks preview. To test rollback after reconstruction, the test supplies an interface identifier that differs from the one TIA generates. The verification export detects the mismatch after device creation. Immediately after the first save, TIA still reported a modified project. Even when all three comparisons in `rollbackChecks` match, `modified=true` requires recovery. Stop without saving. The test discarded only its own scratch changes and reopened its saved copy. The repeated mismatch then verified clean rollback. The valid addition produced three devices and six verified IO assignments. The device tree, addresses, networks and all three exported files matched after reopening. Hardware compilation still reported missing credentials and a dependent certificate error. The fixture is unsuitable for download as supplied.

### Add stations to an existing IO system

Use `additive=true` with `existing-controller` to attach new ET 200MP hardware to an existing CPU 1511-1 PN V2.9. Without that selector, additive mode creates a separate network. Work on an archived, clean standalone copy with one IO system. Inspect a fresh target export first. Use the exact controller interface `Ref` from `IoSystems[].ControllerInterfaces[]`, including case and generated suffixes. The worker resolves the existing CPU module and interface through the fresh target lock file. For example, an exported `SeedCPU` identifier can refer to the project item `Seed CPU`. Keep the exported spelling in the selector and in the new declaration.

```text
import-hardware-declaration --expected-project-path="C:\Engineering\Copy\Copy.ap21_1" --source-path="C:\Exports\Et200MpExtension.yml" --additive=true --existing-controller="MainPLC/SeedCPU/PROFINETinterface_1_1" --dry-run=true
```

[Et200MpExtension.yml](../examples/hardware-declaration/Et200MpExtension.yml) builds on the saved [independent addition](#independent-additions). The first device describes the existing controller. Supply its exact exported identity, module, X1 and address. The subnet and IO system must match as well. These are assertions. Only include the controller and new stations in the declaration, leaving previous remote stations out of the membership lists. Keep the original export and its companions intact.

- Check `target.existingController`, the target hashes, new station names, distinct /24 host addresses, PROFINET numbers and explicit IO ranges. Preview checks live input and output ranges on the controller and its existing IO devices. `target.existingIoSha256` binds those assignments to the approval along with the declaration and lock hashes. A changed selector or range requires another preview. Byte 100 in each direction and device number 18 are specific to the example.
- Repeat the same selector, additive flag and paths for confirmed apply in the same session. Only new hardware is created. The worker verifies the original declaration and name mappings with only the requested new subnet and IO memberships allowed. A generated identifier mismatch triggers rollback.
- Check transaction status and recovery flags, then reread the existing and new stations, network bindings and addresses. A verified rollback also requires `rollbackChecks.ioMatches=true` on this path. Compile separately. The command never saves. Changes to existing modules, controller settings, existing IO assignments or network parameters are unsupported.

On V21.1 HF1 the second station exported as `Remote2/Remote2Head/PROFINETinterface_1`. Its interface name also appeared on an unrelated PLC. Check full references. The example uses a new four-byte input range and a new four-byte output range, each starting at byte 100. The disposable PLC compiler reported three credential and certificate errors, two topology warnings and one display protection warning. The example is unsuitable for download as supplied.

### Append modules to an existing ET 200MP

Use [Et200MpModules.yml](../examples/hardware-declaration/Et200MpModules.yml) on a saved copy of the independent addition. Use the same single-system profile as above. Copy the full controller and station interface references from the same IO system in a fresh export. Keep exported identifiers in the declaration and selectors. The target lock file resolves the selected station’s project name for live lookup. Other devices with mapped station names still block this operation. The native import restriction on mapped device names remains in effect.

```text
import-hardware-declaration --expected-project-path="C:\Engineering\Copy\Copy.ap21_1" --source-path="C:\Exports\Et200MpModules.yml" --additive=true --existing-controller="MainPLC/SeedCPU/PROFINETinterface_1_1" --existing-station="Remote1/Remote1Head/PROFINETinterface" --dry-run=true
```

List the controller first and exactly one existing station second. The two subnet interface references can appear in either order. Repeat the station’s head, network settings and PROFINET device number. After the head, list only new IO modules in consecutive free slots following the last installed module, through slot 31. Each new module requires exactly one submodule in slot 1. Supply every applicable input and output start byte in decimal without leading zeros.

The example appends slots 7 and 8 and uses bytes 120–123 in each direction. Omitted modules remain installed. Replacements, deletions, rewiring and changes to existing ranges are unsupported.

Check both `target.existingController` and `target.existingStation` and review all requested ranges against live IO. Repeat both selectors on confirmed apply. Check `verifiedIo`, device count, network bindings and retained modules. After a failure verify rollback and IO readback before continuing. Compile separately and save only with authorization.

### Multiple PROFINET interfaces

[DualProfinet.yml](../examples/hardware-declaration/DualProfinet.yml) is a handwritten example for a disposable empty project. A CPU 1515-2 PN V2.9 controls two ET 200SP stations on separate networks. The example contains no credentials and is unsuitable for download as supplied.

| CPU node | Interface ID | IP | Subnet | IO system | Remote |
|---|---|---|---|---|---|
| X1 | PROFINETinterface_1 | 192.168.10.1 | SeedPN | SeedIO | Remote1 |
| X2 | ControllerTwo | 192.168.20.1 | SecondPN | SecondIO | Remote2 |

- Inspect `devices[].modules[].interfaces[]` for `reference`, `label` and addresses. For multiple interfaces on one module, provide distinct nonempty labels and distinct project names after lock mapping. The worker matches each name exactly and requires the single node on that interface to match its label. It checks interface counts, IP addresses, subnet and IO system membership. Missing or ambiguous bindings prevent commit.
- Each IO system needs exactly one controller interface. Preview blocks repeated interface assignments, conflicting declared subnets and ambiguous mapped subnet or IO system names. Use `get-hardware-networks` to check the bindings again after import.
- Both networks can use PROFINET device number 17. Both belong to MainPLC, so their IO ranges must remain separate within each direction. A separate two-PLC test reused the same IO starts and device numbers on independent networks.
- On this CPU, V21.1 Hotfix 1 rejected `SyncRole` and `RtClass` settings on X2 that worked on X1. Siemens reported `nativeState=Success` despite the warnings. The toolkit detected missing fields on re-export and rolled back all three devices. Check `transactionStatus` and `verified` before treating the operation as successful. Check the actual interface capabilities before authoring a new declaration. Never remove settings from a native export to bypass verification.

On V21.1 Hotfix 1 the example retained all eight requested IO assignments, network bindings and identical export files after save and reopen in a fresh session. Siemens logged warnings for the remote IE1 nodes. Independent reads confirmed both remote IPs and masks. PLC software compiled cleanly. Hardware compilation still reported three controller credential and certificate errors and one display warning per device.

### ET 200MP and module variants

[Et200Mp.yml](../examples/hardware-declaration/Et200Mp.yml) is a handwritten example for an empty disposable V21.1 project. Remote1 is station 17 on SeedIO. The MP head occupies slot 1 and the five IO modules occupy slots 2 through 6. Do not copy the SP server module into this layout.

The following configurations retained their hardware tree, IO addresses, network bindings and exported files after save and reopen on V21.1 Hotfix 1. Addresses below are byte offsets.

| Station and head (6ES7) | IO layout tested |
| --- | --- |
| ET 200MP IM 155-5 PN ST `155-5AA01-0AB0/V4.1` | 32-bit DI and DQ at 20, 128-bit AI and 64-bit AQ at 32, combined 16-bit DI and 16-bit DQ at 64 |
| ET 200MP IM 155-5 PN HF `155-5AA00-0AC0/V4.4` | Same five modules and addresses as the ST example |
| ET 200SP IM 155-6 `155-6AU02-0BN0/V6.4` | In [Et200Sp.yml](../examples/hardware-declaration/Et200Sp.yml), substitute `131-6BF01-0BA0/V0.0` and `132-6BF01-0BA0/V0.0` for 8-bit DI and DQ at 20. Retain the analog and server modules. |

Siemens logged a warning about attributes on the remote IE1 node in all three cases. Independent network reads confirmed the requested controller and remote addresses (`192.168.10.1/24` and `192.168.10.2/24`), subnet and IO system. Check these values with `get-hardware-networks` before saving.

The ST and 8-bit SP exports also imported into separate empty projects. Re-exporting each produced byte-identical `Hardware.yml` and `Hardware.tia.lock.json` files.

Check the observed module `typeIdentifier` in each `data.verifiedIo` row. Match by module path, submodule slot and direction. The MP combination module `6ES7 523-1BL00-0AA0/V1.0` produces two rows for slot 6, submodule 1. Both span bytes 64–65 in separate address spaces. Expect six assignments in total. On V21.1 Hotfix 1 Siemens rejected the ET 200MP ST head `155-5AA01-0AB0/V4.1` in slot 0. With that head in slot 1, Siemens rejected the SP input module `131-6BF01-0BA0/V0.0` in MP slot 2 and, in a separate probe, slot 6. Each rejection left the scratch device and network inventories empty after rollback.

The offline analyzer reports `rejectedLayoutOnV211Hotfix1` and `inspectionOnly` for those combinations. The same SP input module worked on an ET 200SP station. Check the station and slot before drawing conclusions about the module itself. Other firmware and untested layouts still require independent review.

PLC software compiled cleanly. MP hardware compilation reported the same three controller credential and certificate errors as SP, plus display and device replacement topology warnings. Compilation left the exports unchanged. These examples are unsuitable for download.

Catalog presence alone does not establish declaration support. On this build Siemens explicitly rejected the following 6ES7 variants as unsupported during import. Each rejection rolled back to an empty project.

- ET 200AL `157-1AB00-0AB0/V1.0` and `157-1MA00-0AB0/V1.0`
- Compact stations `141-6BF00-0AB0/V7.0`, `141-6BH00-0BB0/V6.0` and `141-7BH00-0BB0/V2.0`
- ET 200S `151-3AA23-0AB0/V7.0`

Two probes remain inconclusive. The `154-4AB10-0AB0/V7.1` lookup failed in `FindContainerTypes`. With the IM 155-5 PN BA `155-5AA00-0AA0/V4.3` the session was lost during export verification after property warnings. The transaction outcome was unknown. Stop on session loss and inspect the target in a fresh session before considering a retry.

### ET 200SP distributed IO

[Et200Sp.yml](../examples/hardware-declaration/Et200Sp.yml) is a handwritten example for a disposable empty V21.1 project. It includes an S7-1500 controller, one PROFINET subnet and IO system, an IM 155-6 PN interface and four IO modules followed by the server module. Inspect the declaration and preview the import before applying. It contains no credentials. It is unsuitable for download as supplied.

- In `ioSystems[].deviceInterfaces`, match each `reference` to its declared `pnDeviceNumber`, when present. A zero or repeated number within one IO system produces a diagnostic and blocks apply. A malformed number fails inspection. The inspector does not invent an omitted number.
- Use unique identifiers in handwritten multi-station declarations and update interface references consistently. In testing, Siemens renamed a repeated interface on export. The toolkit detected the mismatch and rolled back. Preserve native exports and their lock mappings during diagnosis.
- Import checks the connected IO system and any supplied PROFINET number directly. For submodule IO, the requested direction and start must match the child at the declared position under its module. Review `data.verifiedIo` after a successful apply. Each requested assignment includes its declared module path, slot, optional submodule slot, direction, controller ID (`controller`), first byte (`startAddress`), observed bit length (`lengthBits`) and inclusive last byte (`endAddress`).
- Offline inspection checks repeated starts only. During apply, the toolkit uses observed widths to check requested ranges before commit and again after commit. A 16-bit input at byte 20 occupies bytes 20 and 21. Another input on that controller may start at 22. Outputs and other controllers have separate address spaces. The check excludes undeclared addresses. Siemens can reject an overlap before toolkit verification. Check `rollbackVerified` and read the target again after a failure.
- For the example, check that Remote1 is device 17 on SeedIO. Expect 16 input bits and 16 output bits at byte 20, 128 input bits and 64 output bits at byte 32. Compare the tree, network bindings and addresses with fresh reads before saving.

On V21.1 Hotfix 1, IM 155-6 variants `6ES7 155-6AU02-0BN0/V6.4` and `6ES7 155-6AU01-0BN0/V4.2` worked individually and together. The test used server module `6ES7 193-6PA00-0AA0` at slot 5 with V1.2 and V1.1 respectively. The two-station test retained all eight IO assignments after save and reopen. Omitting the server module on the V6.4 station let compilation insert it in memory. Include the intended catalog version explicitly and recheck hardware after compilation.

PLC software compiled cleanly. Hardware compilation for either remote or the controller reported the same three controller credential and certificate errors and one display warning. These examples demonstrate import and persistence only. Failsafe parameters remain inspection-only.

### Transactional apply

After review and explicit authorization, call the command directly in the same session with the same paths. Substitute the latest eligible `data.previewHash` below. Starting another CLI process loses the review. Repeat preview after any failed attempt, file edit or project change.

```text
import-hardware-declaration --expected-project-path="C:\Engineering\Empty\Empty.ap21_1" --source-path="C:\Exports\Hardware.yml" --dry-run=false --confirm=true --preview-sha256="<previewHash>"
```

The worker rechecks the project and source under exclusive access. For an empty target it stages the reviewed YAML and optional lock bytes privately and uses the Siemens default import mode. Before commit it reads devices, module identities and slots, network links and requested IO ranges directly, then compares a native re-export with the requested fields and lock names. The worker repeats the direct checks after commit. A failed post-commit check requires recovery. Omitted defaults may appear. Changed values, missing fields, reordered or resized requested lists, native errors and failed readback prevent commit. Review `messages` and `diagnostics` for native warnings even when verification succeeds.

| Result | Action |
|---|---|
| `committed`, `applied=true`, `verified=true` | Read back the project, check diagnostics and compile separately. The import leaves changes in memory. Save only after separate authorization. |
| `rolledBack`, `rollbackVerified=true` | The worker verified the original unmodified hardware inventory. Resolve the cause and preview again. |
| `notStarted` or rejected preview | Resolve the preflight or staging failure before previewing again. |
| `unknown`, `recoveryRequired=true`, unverified commit or lost response | Stop. Inspect the actual project and session before any retry or save. Never assume rollback. |

For a direct MCP apply, cancellation and timeout request a stop at the next [checkpoint](MCP_PROTOCOL.md). Wait for the result. A vendor call can delay cancellation and the final commit may already have occurred. PLC software compilation alone does not establish hardware compile readiness.

## Device compilation

Available in preview.15. After a verified import, inspect the hardware tree, network, IO addresses and diagnostics. Use `get-project-info` and `list-devices` to identify the exact standalone project and station. Copy the full project file path and preserve the case of the device name. With authorization, invoke the Siemens device compiler in the same CLI or MCP session.

```text
compile-device --expected-project-path="C:\Engineering\Empty\Empty.ap21_1" --device-name="HandPLC" --confirm=true
```

This command calls the device's `ICompilable.Compile()` service. It includes hardware and can change the in-memory project. It has no dry run, save or download step. Run it separately for each applicable station. A device without a compiler, a proxy, an ambiguous name or a mismatched project is rejected before compilation.

When `data.compilePerformed=true`, check `state`, `errorCount`, `warningCount` and `diagnostics` in the same object. Use Siemens' counts. The diagnostic list also includes parent groups and summaries. A warning-only result can succeed. A compiler error returns a failed command with diagnostics and leaves the imported configuration in place.

Check the hardware tree again even when `modifiedBefore` and `modifiedAfter` are both true. In V21.1 and V21.1 Hotfix 1 tests, compiling the distributed station added an ET 200SP server module in memory despite compiler errors. The PLC software compile alone left the hardware export unchanged. If the result is missing or `recoveryRequired=true`, inspect the project before any retry or save.

On both tested builds, the handwritten PLC passed software compilation but device compilation reported missing access and confidential configuration passwords and a dependent communication certificate error. Report those separately from import verification. Never disable protection or invent credentials to obtain a clean build.

For a persistence check on a disposable project with native V21.1, compare a fresh export before an independently authorized `save-project` with another after reopening. Check device inventory, YAML and lock mappings. Review any changes from compilation before saving. Keep the original declaration and project archive intact.

### Compile-ready reference configurations

On V21.1 Hotfix 1 the CPU 1511-1 PN V2.9 compiled with zero errors in three disposable reference projects once both required credentials were configured. The YAML examples themselves contain no credentials. Keep a project archive for the configured reference.

| Reference | Initial PLC errors | After full-access password | After confidential configuration protection | First protected PLC warnings |
| --- | ---: | ---: | ---: | ---: |
| [Standalone](../examples/hardware-declaration/HandPLC.yml) | 3 | 2 | 0 | 1 |
| [ET 200SP](../examples/hardware-declaration/Et200Sp.yml) | 3 | 2 | 0 | 1 |
| [ET 200MP](../examples/hardware-declaration/Et200Mp.yml) | 3 | 2 | 0 | 2 |

The CPU retained `AccessLevel: NoAccess`. The confidential configuration password resolved both remaining errors without a separate certificate change. Both remote stations compiled with zero errors and warnings. After explicit save and reopen in a fresh session all five device compiles reported zero errors and warnings. These were repeat compiles, so retain the first warnings in the report.

**File equality cannot establish credential preservation.** Setting only the full-access password left the YAML and lock byte-identical to the initial export. Importing these access-only exports into fresh empty projects reproduced all three PLC errors even though verification passed. A matching export cannot distinguish an unset full-access password from a configured one in these fixtures.

Protecting confidential configuration changed only `MasterSecretConfiguration` from `WithoutPassword` to `WithPassword` in the YAML. The lock stayed identical. The toolkit reported complete device coverage and blocked import approval for each protected export. No protected package was applied. Native restoration of protected credentials remains untested. Keep the protected source and use the [qualification procedure](CLI_TESTING.md#compile-ready-plc-references) for independent controls. Never edit a protection marker to gain approval.

### Import and provision a new PLC

The source build after the preview.15 qualification adds `import-and-provision-plc`. Confirm that the command is listed and `capabilities` reports `data.hardwareDeclarationImport.applyAvailable=true` on a licensed native V21.1 worker. Use this command **instead of the initial ordinary import** when authorized to provision both credentials. It accepts a clean, empty standalone target and a declaration with the selected CPU 1511-1 PN (`6ES7 511-1AK02-0AB0`, V2.9) in slot 1. Only the named station receives credentials. The command cannot update passwords on an installed CPU. It rejects additive options and retains ordinary import restrictions, including the block on protected exports.

**Prepare a pair outside the agent.** The operator generates a fresh public GUID with `[guid]::NewGuid().ToString('D')` and uses Windows Credential Manager under the worker's Windows account. Under Windows Credentials, add two **generic credentials** with these exact Internet or network addresses, substituting the same lower-case GUID for `<id>`. Use a descriptive user name and two distinct passwords that satisfy the project's PLC policy.

| Generic credential target | Purpose |
| --- | --- |
| `OpenTiaToolkit/PLC/<id>/Access` | Full-access password while retaining `NoAccess` for unauthenticated access |
| `OpenTiaToolkit/PLC/<id>/Confidential` | Confidential PLC configuration data |

Use a dedicated pair per target and keep authorized access to the credentials for the life of the PLC. Give the agent only the public GUID. A process running under the same Windows account may have access to the stored values. Never include passwords in the declaration, chat, shell, MCP arguments or logs.

In one interactive session, verify the empty project with `get-project-info` and `list-devices`. Inspect the unmodified [standalone example](../examples/hardware-declaration/HandPLC.yml). Substitute actual paths and the public ID in this preview.

```text
import-and-provision-plc --expected-project-path="C:\Engineering\Empty\Empty.ap21_1" --source-path="C:\Exports\HandPLC.yml" --device-name="HandPLC" --credential-id="89374a63-3256-4c51-a0a5-391765349fc0" --dry-run=true
```

Check `target.provisionStation`, coverage, diagnostics and `applyAvailable`. The worker checks the source, station and target before reading credentials. An eligible preview reads both entries without invoking the importer. It cannot certify Siemens password policy. After explicit authorization for the entire import and both writes, repeat the same command in the same session replacing `--dry-run=true` with `--dry-run=false --confirm=true --preview-sha256="<previewHash>"`. The approval covers the credential ID and both Windows last-write timestamps. A change requires another preview. An ordinary import approval cannot authorize provisioning.

The transaction verifies hardware before setting the full-access password and protecting confidential configuration. Check `transactionStatus=committed`, `verified=true` and `credentialsProvisioned=true`. The command checks `NoAccess` and `WithPassword` before and after commit. It never reads back a password or tests login. Run [device compilation](#device-compilation) separately and inspect all station diagnostics before deciding whether to save. No automatic save, compile or download occurs.

On failure review `rollbackVerified`, `recoveryRequired` and fresh hardware reads. An unknown transaction outcome or failed post-commit check leaves `credentialsProvisioned` absent. Treat the credential state as unknown. On missing results or unknown state stop and inspect before any retry or save. Never submit the protected output as a replacement for the source declaration.

## Hardware declaration export

Available in preview.15. Use the native V21.1 worker and an appropriate STEP 7 license (S7PRO1 21.1). This standalone project export uses Siemens HwdProvider directly. It needs no VCI workspace. Import is outside this command's scope.

In one connected CLI or MCP session, check `doctor`, then `capabilities` and `get-project-info`. Verify `data.hardwareDeclarationExport.available` and use the exact open project file path. The V21 compatibility worker lists the command and rejects it with `available=false`. Availability checks the API profile only. Siemens checks licensing during export.

```text
export-hardware-declaration --expected-project-path="C:\Engineering\Line1\Line1.ap21_1" --output-path="C:\Exports\Line1-Hardware"
```

Choose a new directory outside the project. Its parent must exist and be writable under the MCP file policy. The command stages and checks the package before publishing it. It never saves the project or overwrites a previous export. Known device proxies block export before calling Siemens because the V21.1 exporter can terminate Portal. Report the listed proxies. Do not remove them from an engineering project to force export.

Keep `Hardware.yml`, `Hardware.tia.lock.json`, `log_export_Hardware.hwd.log` and `Hardware.opentia.json` together. The toolkit writes the last file separately and returns `manifestPath`. It records the native result, original inventory, exported and skipped device names, and SHA-256 hashes of the YAML and lock. The lock file maps YAML identifiers to project names. Treat these files as sensitive engineering data.

Read the result before using the package.

- On success, `yamlPath`, `lockPath` and `logPath` point to the published files. Compare `exportedDeviceCount` with `deviceCount` and review `exportedDevices` and `skippedDevices` using their original project names.
- `deviceCoverage=partial` means Siemens reported `PartialSuccess` or the export omitted devices. Even `nativeState=Success` can accompany a partial export. Inspect the log for details.
- `deviceCoverage=complete` means Siemens returned success and every inventoried device appeared in the YAML. Individual parameters and safety settings can still be missing. Use a project archive for backup.
- A proxy refusal returns `deviceProxies`. If Siemens reports failure or its package cannot be verified, the command publishes no directory. Check `nativeState` and `messages` when available.

### Verify a native round trip

Keep the original project archive. Use a disposable source copy and a separate empty test project for the complete package. Stop before applying if the export manifest is missing or stale, coverage is incomplete or unknown, or import preview reports blockers. Preserve the original YAML, lock file, manifest and export log.

Compare `list-devices`, `get-hardware-tree`, `get-hardware-io-addresses` and `get-hardware-networks` against the source. Compare the re-exported YAML, lock file and manifest byte for byte. For an authorized persistence test, explicitly save the disposable target and repeat those comparisons after reopening in a fresh session. Report [hardware compilation](#device-compilation) separately.

The [preview.15 qualification report](PREVIEW15_ACCEPTANCE.md) records both outcomes. The ET 200MP fixture retained the hardware through reopening but failed compilation. The mixed project exported only 12 of 24 devices despite Siemens reporting success.

### Startdrive and SINAMICS coverage

On V21.1 Hotfix 1 with Startdrive installed, the hardware catalog and native drive service could create and read both of these drives. Siemens hardware declaration import and export reported both as unsupported.

| Native device | Tested catalog identifier | Observed main telegram |
| --- | --- | --- |
| G120C PN | `6SL3210-1KE11-8AF2/4.7.14` | 1 |
| S210 PN | `6SL5310-1BB10-1xFx/V6.3/S210` | 105 |

In each drive-only project Siemens returned success with no declared devices. The toolkit rejected the empty package and published no directory. Adding a PLC produced a partial package containing only the PLC. Direct native import probes with the drive module at slot 0 rolled back to empty device and network inventories. These observations apply to the two catalog entries above.

- Check `data.startdriveDevices` alongside `skippedDevices`. The exporter looks for the native `DriveObjectContainer` service under each device, independently of display names. An empty array means no container was found. An older manifest without this field provides no drive inventory. When present it must be an array of distinct device names from the original inventory.
- Offline inspection exposes the list as `provenance.startdriveDevices` for a matching manifest. A nonempty list blocks import even if device names are complete. A declaration with an order number beginning with `6SL` is conservatively flagged as a possible drive component and kept inspection-only. This prefix does not establish a model or its Siemens support status. Look for the affected module in `source.diagnostics` on preview. The toolkit checks the live device tree for drive containers before commit and checks again during final readback. A failed final readback after commit requires recovery.
- Preserve the source archive. Read `get-hardware-drive-telegrams` in the source project and check the drive object, telegram type, number and IO addresses separately. A device can expose multiple telegrams. A successful declaration export does not establish that commissioning data, parameters or safety configuration were preserved.

## Tools

| Tool | Purpose |
|------|---------|
| `compile-device` | Runs the Siemens device compiler for one station and reports diagnostics. |
| `inspect-hardware-declaration` | Checks local YAML, lock references, export coverage and optional GSDML slot defaults without opening Portal. |
| `import-hardware-declaration` | Previews and transactionally imports hardware into an empty native V21.1 project without saving. |
| `export-hardware-declaration` | Exports standalone project hardware with the native V21.1 worker and reports device coverage. |
| `find-hardware-catalog-items` | Searches the installed TIA hardware catalog and returns usable type identifiers. |
| `get-hardware-tree` | Lists devices and nested device items with stable path-based targets. |
| `get-hardware-io-addresses` | Lists process-image address objects exposed by device items. |
| `get-hardware-drive-telegrams` | Lists Startdrive telegrams and their IO address assignments. |
| `audit-hardware-tag-mappings` | Compares PLC `%I/%Q` tags with discovered hardware IO ranges and optional catalog hints. |
| `get-hardware-item-capabilities` | Identifies network and GSD capabilities and optionally reads attributes. |
| `get-hardware-feature-attributes` | Reads attributes exposed by a feature service such as `NetworkInterface`. |
| `get-hardware-network-item-attributes` | Reads attributes from a network child, such as a PROFINET node. |
| `find-hardware-module-types` | Queries module identifiers exposed by the project-level `ModuleInformationProvider`. |
| `can-plug-hardware-item` | Validates a candidate module/submodule placement without changing the project. |
| `get-hardware-networks` | Lists nodes, IO controllers, IO connectors, connected IO systems, and project IO-system connected devices. |
| `get-gsd-parameter-data` | Reads raw GSD/GSDML parameter record bytes. |
| `apply-hardware-patch` | Dry-runs or applies a transactional sequence of generic hardware edits. |

## Siemens Openness Mapping

This surface follows the hardware API model documented in the installed Siemens TIA Portal Openness V21 help:

| Toolkit behavior | Siemens Openness API |
|------------------|----------------------|
| Instantiate a catalog device or GSDML DAP | `project.Devices.CreateWithItem(typeIdentifier, itemName, deviceName)` |
| Test and plug modules or submodules | `HardwareObject.CanPlugNew(...)` and `HardwareObject.PlugNew(...)` |
| Resolve available module type identifiers | `project.HwUtilities.Find("ModuleInformationProvider")` and `FindModuleTypes(...)` |
| Inspect or relocate process-image IO assignment | `DeviceItem.Addresses` and writable `Address.StartAddress` |
| Inspect or configure native SINAMICS telegram IO | `DeviceItem.GetService<DriveObjectContainer>()`, `DriveObjects`, `Telegrams`, telegram `Addresses`, and Startdrive telegram mutation methods |
| Read or write GSD/GSDML record data | `DeviceItem.GetService<GsdDeviceItem>()`, `GetPrmData(...)` and `SetPrmData(...)` |
| Join a PROFINET subnet and IO system | `DeviceItem.GetService<NetworkInterface>()`, `Node.ConnectToSubnet(...)` and `IoConnector.ConnectToIoSystem(...)` |
| Configure PROFINET IP address and station name | `DeviceItem.GetService<NetworkInterface>().Nodes[...]` and node `GetAttribute(...)` / `SetAttributes(...)` methods |
| Configure PROFINET IO device number | `DeviceItem.GetService<NetworkInterface>().IoConnectors[...]` and connector `PnDeviceNumber` |

The item exposing `NetworkInterface` is catalog-defined and must be discovered from the hardware topology or capabilities; it cannot be assumed from a display name. In V21, IP settings and PROFINET station names (`Address`, `SubnetMask`, `PnDeviceName`) are owned by `NetworkInterface.Nodes`, while `PnDeviceNumber` is owned by `NetworkInterface.IoConnectors`. `get-hardware-networks` reports these values for normal device-owned interfaces and for project IO-system `connectedIoDevices`, which is the fallback surface for IO devices that are connected to a PROFINET IO system but are not surfaced as top-level `project.Devices`. The `configure-profinet-device` operation updates these together and disables automatic station-name generation when `pnDeviceName` is provided. The TIA engineering display attribute `Name` remains a generic guarded `set-attributes` edit and is distinct from the PROFINET station name. Native Startdrive devices may decline optional metadata reads such as `DriveObjectNumber`; telegram number, type, and IO addresses remain the reliable report fields. Startdrive telegram insertion and erasure remain device- and project-capability dependent: the adapter checks `CanInsertTelegram(...)`, and TIA may reject deletion or require safety-program authorization. Likewise, record byte meaning is supplied by the GSDML/device documentation and belongs in a device skill, not this generic layer.

## Hardware Targets

For Startdrive, read the exact nested device item, drive object, telegram type/number and address values before planning an edit. The read tools do not promise an enumeration of every supported replacement telegram. Confirm valid alternatives and their lengths for that target in the owner's Startdrive UI or target-specific Siemens documentation when they are not available through the exposed API. Capability flags and a successful preview are additional checks, not a universal list of permitted choices.

Native telegram address `Length` values observed in preview.8 are bits; convert to byte spans with rounding up when reviewing collisions. Write `sizeInWords` values remain words. Re-read lengths after a number change rather than carrying the old layout forward. Inspect both ordinary hardware IO and native telegram ranges, and account for connected devices/interfaces omitted from the returned address inventory before claiming project-wide collision freedom. The [scoped preview.8 qualification](PREVIEW8_ACCEPTANCE.md) covers a G120C PN Main 352/350 number and address round trip; it does not qualify safety telegram edits, structural changes or commissioning.

Hardware operations address a device and nested item names:

```json
{
  "deviceName": "IO_Master_01",
  "itemPath": ["8 Ports", "Port_1"],
  "expectedTypeIdentifier": "GSD:..."
}
```

`itemPath` is an array because item names originate in hardware catalogs and may contain punctuation. Include `expectedTypeIdentifier` on write operations when available to prevent writing to an item that has been replaced.

For CLI reads, `--device-name` and slash-delimited `--item-path` are convenient alternatives, for example:

```powershell
get-hardware-item-capabilities --device-name="PLC_1" --item-path="CPU/PROFINET interface_1"
get-hardware-io-addresses --device-name="AL1403_231" --attributes="StartAddress,IoType,Length"
get-hardware-drive-telegrams --device-name="SINAMICS G_1" --address-attributes="StartAddress,IoType,Length"
audit-hardware-tag-mappings --plc-name="PLC_1" --tag-table-filter="FLOW_METERS" --catalog-search-text="Promag"
get-hardware-network-item-attributes --device-name="IO_Master_01" --item-path="DAP/PN-IO" --network-collection="Nodes" --network-item-index=0 --attributes="Address,SubnetMask,IpProtocolSelection"
```

`audit-hardware-tag-mappings` is a read-only diagnostic for cases where tag tables contain IO-looking addresses but `list-devices` and `get-hardware-tree` show no corresponding top-level `Project.Devices` entry. It reports hardware devices, discovered IO ranges, addressed PLC tags, unmatched tag ranges, optional hardware catalog matches, and whether either a configured hardware target or a PROFINET IO-system connected device matched the catalog/search hint.

## GSD station reconstruction

Use the `create-gsd-layout` operation of `apply-hardware-patch` to build a **new station's module layout and IO** from an explicitly reviewed plan. This uses the installed catalog and native hardware API. GSDML declaration import remains blocked. [Offline slot comparison](#compare-gsdml-slots-offline) can inform the plan. A missing declaration alone never justifies removing a default.

Confirm the selected standalone project, installed profile revision, full DAP type identifier and intended station name. Use an unused device name. Verify the default inventory, required submodule IDs, IO widths and address ranges independently. Check collisions with other stations separately. The operation has no existing target and produces no patch reference.

```json
[
  {
    "op": "create-gsd-layout",
    "deviceName": "Valves",
    "itemName": "ValveHead",
    "typeIdentifier": "GSD:GSDML-V2.33-METALWORK-EB80-20210706.XML/DAP/DIM 12",
    "gsdSlots": [
      {"slot": 1, "action": "replace", "expectedModule": "16byteoutput", "module": "4byteoutput", "submodule": "4byteoutput", "ioType": "Output", "lengthBits": 32, "startAddress": 2128},
      {"slot": 2, "action": "keep", "expectedModule": "Status1byteinput", "module": "Status1byteinput", "submodule": "Status1byteinput", "ioType": "Input", "lengthBits": 8, "startAddress": 2128}
    ]
  }
]
```

Use only the operation and slot fields shown above. The command rejects unsupported and repeated fields. Network, parameter and controller settings need separate operations. Use a unique slot number from 1 to 65535 for each populated or newly requested module. Use the bare GSD IDs for modules and submodules. The default inventory must match before any module is removed. Replacements and additions use the rack's plug check.

| Action | Required initial state | Result |
|---|---|---|
| `keep` | `expectedModule` equals `module` | Retain the generated module. |
| `remove` | `expectedModule` matches the generated module | Delete that default. Omit all final module and IO fields. |
| `replace` | `expectedModule` differs from `module` | Delete the default and plug the requested module. |
| `plug` | Empty slot, omit `expectedModule` | Plug the requested module. |

Each final module must have a single generated `submodule` at position zero with one `Input` or `Output` address. Specify `lengthBits` in bits and `startAddress` in bytes. Byte ranges must fit 0–65535 and cannot overlap within the same direction in one layout. Any additional input or output address outside the requested modules fails verification. At least one IO module must remain. Readback checks module positions, IDs, IO direction, width and starts before the operation succeeds.

Run the reviewed operations with `dry-run=true` and `confirm-destructive=true` on a saved standalone project. Verify `PreviewIsolated=true`, `PreviewDiscarded=true`, `Applied=false` and unchanged source hardware. After authorization, apply the identical plan with `dry-run=false`, `confirm=true` and `confirm-destructive=true`. Inspect `get-hardware-tree` and `get-hardware-io-addresses` afterwards. Saving is separate. If TIA reports unsaved changes after rollback, inspect the project before any further action. Never save or discard changes just to enable preview.

The tested V21.1 Hotfix 1 layouts were a PROMAG 100 with three extra defaults removed and an EB80 with a smaller output module and the fixed status module retained. Both standalone devices compiled without errors or warnings after saving and reopening the test project. The PROMAG empty-slot addition was tested in isolated preview only. Verify network identity, controller assignment, parameter records, interrupt settings, safety and compilation separately in your project. The PROMAG interrupt flag was absent from the reconstruction export. Do not treat a matching layout as a complete device restore. See the [opt-in native layout test](CLI_TESTING.md#native-gsd-layout-acceptance-test).

## Transactional Patches

`apply-hardware-patch` defaults to `dry-run=true`. Execution uses a Siemens Openness transaction.

- Device creation previews require a saved standalone project. TIA archives the project, executes the patch on an isolated copy and discards it. Verify `PreviewIsolated`, `PreviewDiscarded` and `Applied=false`. Other dry runs execute in a transaction that rolls back in the selected project.
- Before opening a Siemens transaction, structural validation rejects invalid
  operation names, missing operation targets and required fields, invalid
  patch-local result references, root-bound children of `create-device-with-item`,
  missing network indexes, generated IO children bound to the wrong result, and
  expected-address guards on children that do not exist before the patch. All
  statically detectable issues are aggregated in one response.
  Blocked results set `ValidationBlocked=true`, keep `RolledBack=false`, and
  return indexed `ValidationIssues` with stable codes so callers can correct
  the operation array without touching TIA.
- An apply run commits only if every operation succeeds.
- A failed operation can report `RolledBack=true` after the uncommitted transaction disposes successfully. When disposal fails, `RollbackAttempted=true` and `RolledBack=false` indicate that rollback is unconfirmed. The result retains the operation and disposal errors.
- `create-gsd-layout`, `delete-device`, `delete-item`, `disconnect-node`, `disconnect-io-connector`, and `erase-drive-telegram` require `confirm-destructive=true`.
- Put the safety password in `OPENTIA_SAFETY_PASSWORD` (or another process environment variable) and pass its name with `safety-password-env` when `apply-hardware-patch` may touch fail-safe data. Never put a password in command arguments, JSON, logs, or shell history. Previews execute Siemens mutations and may require safety authorization.
- Saving the project remains a separate explicit action.

Supported operations:

| Operation | Required fields |
|-----------|-----------------|
| `create-gsd-layout` | `typeIdentifier` (GSD DAP), `deviceName`, `itemName`, `gsdSlots`. See [GSD station reconstruction](#gsd-station-reconstruction). |
| `create-device` | `typeIdentifier`, `deviceName` |
| `create-device-with-item` | `typeIdentifier`, `deviceName`, `itemName` |
| `plug-item` | `target` or `targetRef`, `typeIdentifier`, `itemName`, `positionNumber`; optional `allowDisplacedPlacement` |
| `set-attributes` | `target` or `targetRef`, `attributes` |
| `get-feature-attributes` | `target` or `targetRef`, `featureService`, `attributeNames` |
| `set-feature-attributes` | `target` or `targetRef`, `featureService`, `attributes` |
| `get-network-item-attributes` | `target` or `targetRef`, `networkCollection`, `networkItemIndex`, `attributeNames` |
| `set-network-item-attributes` | `target` or `targetRef`, `networkCollection`, `networkItemIndex`, `attributes` |
| `configure-profinet-device` | `target` or `targetRef`; one or more of `ipAddress`, `subnetMask`, `pnDeviceName`, `pnDeviceNumber` |
| `set-io-address-start` | device-item `target` or `targetRef`, `addressIndex`, `startAddress` |
| `change-drive-telegram` | Startdrive device-item `target` or `targetRef`, `telegramType`, `telegramNumber` |
| `configure-drive-telegram` | Startdrive device-item `target` or `targetRef`, `telegramType`, `telegramNumber`; one or both of `inputStartAddress`, `outputStartAddress` |
| `set-drive-telegram-address` | Startdrive device-item `target` or `targetRef`, `telegramType`, `ioType`, `startAddress` |
| `change-drive-telegram-size` | Startdrive device-item `target` or `targetRef`, `telegramType`, `ioType`, `sizeInWords` |
| `insert-drive-telegram` | Startdrive device-item `target` or `targetRef`, `telegramType`, `telegramNumber` |
| `erase-drive-telegram` | Startdrive device-item `target` or `targetRef`, `telegramType` |
| `get-gsd-parameter-data` | `target` or `targetRef`, `datasetNumber`, `byteOffset`, `length` |
| `set-gsd-parameter-data` | `target` or `targetRef`, `datasetNumber`, `byteOffset`, `dataHex` |
| `create-subnet` | `typeIdentifier`, `subnetName` |
| `connect-node-to-subnet` | `target` or `targetRef`, `nodeIndex`, `subnetName` |
| `disconnect-node` | `target` or `targetRef`, `nodeIndex` |
| `create-io-system` | `target` or `targetRef`, `controllerIndex`, `ioSystemName` |
| `connect-io-connector` | `target` or `targetRef`, `connectorIndex`, `ioSystemName` |
| `disconnect-io-connector` | `target` or `targetRef`, `connectorIndex` |
| `delete-item` | `target` or `targetRef` |
| `delete-device` | `target` or `targetRef` |

`resultId` can name a created device or plugged item so later operations in the same transaction can use `targetRef`. When an operation needs a child of a referenced item, combine `targetRef` with a relative `target.itemPath`, for example `{ "targetRef": "drive", "target": { "itemPath": ["PROFINET interface"] } }`.
After `plug-item`, the toolkit verifies where TIA actually placed the created item. If the actual path differs from the requested parent path, the operation fails by default and the transaction rolls back. Set `allowDisplacedPlacement=true` only when you intentionally accept TIA's actual placement; in that case the operation target and `resultId` point at the actual item path, and the result data includes requested and actual targets plus a warning. This is especially important for GSD/GSDML submodules, where TIA may create a subslot at the device root instead of under the requested module.
For guarded writes, `set-attributes`, `set-feature-attributes`, and `set-network-item-attributes` accept `expectedAttributes`, and `set-gsd-parameter-data` accepts `expectedDataHex`. `configure-profinet-device` accepts `expectedIpAddress`, `expectedSubnetMask`, `expectedPnDeviceName`, and `expectedPnDeviceNumber`; IO-address operations accept `expectedStartAddress`; Startdrive telegram number and size changes accept `expectedTelegramNumber` and `expectedSizeInWords`. `configure-drive-telegram` also accepts `expectedInputStartAddress` and `expectedOutputStartAddress`; it changes or inserts the requested telegram, verifies that Startdrive exposes the required input/output address objects, then assigns input/output starts. Startdrive telegram addresses are only exposed after the drive is connected to the relevant subnet and IO system; connect new PROFINET drives with `connect-node-to-subnet` and `connect-io-connector` before assigning telegram starts. The patch fails before writing if a current value does not match. Startdrive size values are in words, matching the Siemens API. Successful write operation results include prior and written values.
The CLI also accepts `--operations-path=<file.json>` for patches; MCP callers normally send `operations` directly as structured JSON.

Preferred GSD/GSDML subslot workaround:

1. Try the intended `plug-item` in a dry-run without `allowDisplacedPlacement`.
2. If TIA reports that it placed the item at a different actual path, decide whether that layout is acceptable for the project.
3. When acceptable, rerun with `allowDisplacedPlacement=true` and a `resultId` on the `plug-item`.
4. Use that `resultId` for follow-up operations such as `set-io-address-start`, instead of guessing the displaced path.

This keeps the generic command surface small while still supporting TIA's actual placement behavior. Do not add device-specific GSD subslot operations unless a workflow cannot be represented with `plug-item`, actual-path reporting, and `resultId`.

Example:

```json
{
  "operations": [
    {
      "op": "create-device",
      "resultId": "device",
      "typeIdentifier": "GSD:...",
      "deviceName": "IO_Master_01"
    },
    {
      "op": "plug-item",
      "targetRef": "device",
      "typeIdentifier": "GSD:...",
      "itemName": "Port module",
      "positionNumber": 1
    }
  ],
  "dry-run": true
}
```

Example GSD/GSDML subslot with accepted displaced placement:

```json
{
  "operations": [
    {
      "op": "create-device-with-item",
      "resultId": "flowmeter",
      "typeIdentifier": "GSD:.../DAP/DAP 1",
      "deviceName": "FT_260",
      "itemName": "FT_260"
    },
    {
      "op": "plug-item",
      "resultId": "totalizer_control",
      "targetRef": "flowmeter",
      "target": { "itemPath": ["Totalizer_1"] },
      "typeIdentifier": "GSD:.../SM/51",
      "itemName": "TotalizerControl",
      "positionNumber": 1,
      "allowDisplacedPlacement": true
    },
    {
      "op": "set-io-address-start",
      "targetRef": "totalizer_control",
      "addressIndex": 0,
      "startAddress": 1657
    }
  ],
  "dry-run": true
}
```

Example PROFINET and GSDML process-image edit:

```json
{
  "operations": [
    {
      "op": "configure-profinet-device",
      "target": { "deviceName": "AL1403_231", "itemPath": ["AL1403_231_DAP", "PN-IO"] },
      "ipAddress": "192.168.101.231",
      "expectedIpAddress": "192.168.101.231",
      "pnDeviceName": "al1403-231",
      "pnDeviceNumber": 2
    },
    {
      "op": "set-io-address-start",
      "target": { "deviceName": "AL1403_231", "itemPath": ["IO-Link Master Proxy 8P EnMo"] },
      "addressIndex": 0,
      "startAddress": 79,
      "expectedStartAddress": 79
    }
  ],
  "dry-run": true
}
```

## Device Skills

The core layer intentionally does not know product-specific record meanings. For example, an IFM AL1403 skill can:

1. Find the installed GSDML catalog identifiers.
2. Map an IO-Link sensor process image requirement to a catalog submodule.
3. Encode documented AL1403 parameter bytes.
4. Submit generic dry-run and apply patches.

This keeps vendor versions and GSDML-specific layouts in the skill while the toolkit provides reusable TIA engineering operations.
