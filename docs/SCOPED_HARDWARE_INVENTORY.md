# Phase 11 â€” Direct inventory and scoped hardware qualification

Can Openness observe the scope of a one-module addition even if Hardware Declaration Data omits unrelated devices? The first experiment measures inventory coverage, repeatability after reopen and gaps in address ownership. It cannot authorize a change.

## Why this needs a separate path

The Phase 7C import path screens the entire project for failsafe and drive hardware, captures a complete baseline, resolves selectors through the lock file and checks the result against a new export. Relaxing the export check would also weaken identity, verification and rollback checks. Keep that path intact.

The generic device enumerator visits project devices and user groups. On the mixed fixture it returned 11 devices. The separate export inventory enumerated 24, including 13 in the ungrouped collection. Siemens wrote only 12 to YAML. The probe reads all three collections explicitly, including nested groups, without calling the HWD provider.

## Reproduce the read-only experiment

Use PowerShell 7.4 or newer on the licensed V21.1 Hotfix 1 test machine with the default Siemens installation and .NET Framework 4.8. Use a fresh, closed disposable copy of a standalone project without proxies. Never point the helper at an original. Opening and closing a project can change working files. The helper owns a new headless Portal, checks the exact project path, reads under exclusive access, closes without saving and repeats. It never attaches to a running user session.

Compile the isolated test helper from the repository root. Keep the executable and all reports private. The rows contain hardware names, identifiers and network addresses.

```powershell
$api = 'C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48'
$dir = New-Item -ItemType Directory -Path "artifacts\inventory-$([guid]::NewGuid())"
$exe = Join-Path $dir.FullName 'ScopedInventoryProbe.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:$exe /r:"$api\Siemens.Engineering.Base.dll" /r:System.Web.Extensions.dll scripts\test-assets\ScopedInventoryProbe.cs
if ($LASTEXITCODE) { throw 'Probe compilation failed.' }
./scripts/Register-OpennessAllowList.ps1 -CheckOnly -ExecutablePath $exe -SkipVersionedWhitelist
```

If registration is missing, use the authorized [registration workflow](CLI_TESTING.md) for this exact executable. Recheck the match. Run the helper from the ordinary shell. Set the project path and independently known device names for the fixture. The example uses the two-device ET 200MP project.

```powershell
$copy = 'C:\Disposable\Reference\Reference.ap21_1'
$expected = 'MainPLC','Remote1'
$snapshot = Join-Path $dir.FullName 'reads.jsonl'
& $exe $copy > $snapshot
if ($LASTEXITCODE) { throw 'Inventory capture failed.' }
./scripts/Test-ScopedHardwareInventory.ps1 -SnapshotPath $snapshot -ExpectedDevices $expected
```

Use a trusted independent list of project device names, never the shorter list of declared devices. Two identical, ordinally sorted snapshots and exact inventory agreement establish repeatability for the captured fields only. Check repeated paths and unresolved IO independently. The verifier always returns `ApplyAvailable=false`. Missing associations are unknown, even when a station appears connected. Zero-length diagnostic rows remain in the comparison but do not consume process IO.

## Phase 11A results on V21.1 Hotfix 1

Both disposable projects produced identical sorted records after reopening. The name sets matched the project inventories recorded during the earlier export campaign. No import, save, compile or online operation was performed.

| Measured field | ET 200MP reference | Mixed project |
| --- | ---: | ---: |
| Project devices | 2 | 24 |
| Device items | 24 | 371 |
| Process IO rows | 6 | 146 |
| Zero-length diagnostic rows | 4 | 57 |
| Process IO rows without controller association | 0 | 12 |
| Repeated logical item paths | 0 | 10 |
| Repeated combined logical and physical paths | 0 | 0 |
| Network nodes | 2 | 27 |
| IO controller interfaces | 1 | 2 |

- Each of ten GSD submodule paths appeared three times with identical name, position and type. Walking `DeviceItem.Container` distinguished the enclosing modules. Preserve both ownership and physical placement, including the slot chain. Reject unresolved identity or ambiguous group paths.
- The two controller interfaces used the same IO system display name with numbers 100 and 101. Twenty connectors were assigned to one and one to the other. Resolve the actual controller interface, system number and connector together.
- Of 146 process IO rows, 134 identified one CPU. Ten rows on a GSD device without a connected IO system and two rows on a connected ET 200SP station lacked a direct address controller. Membership cannot substitute for an address association. Preserve unresolved ranges and never count them as free.
- The mixed project contained no qualified ET 200MP head. All four ET 200SP stations had failsafe evidence, including the controller station. It is a useful refusal case. A standard module alone does not make a protected dependency eligible.

The probe compares a subset of observable state. It cannot certify drive parameters, safety configuration, protected content, PLC credentials or every device attribute. Identical sorted rows can hide a swap between indistinguishable objects. No application command or import restriction changed.

## Phase 11B — Scoped dependency analysis

The opt-in `-QualifyEt200Mp` check tests one proposal against the [direct Openness reference rows](../scripts/test-assets/Et200MpScope.json) captured from the [standard example](../examples/hardware-declaration/Et200Mp.yml). Use PowerShell 7.4 or newer to preserve UTF-8 output when redirecting the native probe to a file. Build a fresh probe for this test. The check consumes no HWD export, lock file or manifest. It has no write entry point.

The proposed module is `ExtraInputs`, a 32-bit DI `6ES7 521-1BL00-0AB0/V1.0` in slot 7 at input bytes 120–123. The check requires all 44 reference rows exactly once. These include the CPU 1511-1 PN V2.9 in MainPLC, ET 200MP ST V4.1 in Remote1, physical and logical paths, existing modules and hardware identifiers, subnet SeedPN, SeedIO number 100, device number 17 and the six existing assignments with their physical address owner. The probe asks the rack `CanPlugNew` for that article, name and slot. The analyzer separately checks bit-range overlap. The Siemens call does not check the proposed input address.

The scope is deliberately narrow. Other station names, hardware identifiers, initial IO layouts or firmware require independent qualification. The check refuses groups, additional subnets, outside IO rows, peer connectors, connected peers and unresolved ownership. The only tested peer is one disconnected CPU 1511F-1 PN V2.9. Its interface item, physical CPU parent, controller and node must agree. Reject unknown peer articles and additional peers. Equipment outside the selected pair is included in a separate fingerprint. A changed outside fingerprint requires investigation even if the scope still matches.

The CPU service must report `NoAccess` and `WithoutPassword`. Missing or changed evidence blocks the experiment. These values cannot prove the absence of an access password. The test only qualifies a known disposable seed with controlled history. Never use these results as authorization to change an existing customer project.

### Build a disposable mixed fixture

Start with the exact closed, unprovisioned reference used for Phase 11A. The test expects `TestF09.ap21_1`, created by importing [Et200Mp.yml](../examples/hardware-declaration/Et200Mp.yml) into a clean disposable TestF09 project and saving without provisioning credentials. Follow the [guarded import procedure](HARDWARE_AUTOMATION.md#hardware-declaration-import-preview). The repository contains the example and expected inventory only. Recreating it on another installation may produce different identifiers. Stop if the probe disagrees.

Use the same shell variables as the probe build. The separate fixture executable checks the clean seed against the 44 pinned reference records, creates `Reference.zap21_1`, retrieves it under `Build`, and repeats the checks. It **adds and saves a disconnected F-CPU only on that restore** and creates `Mixed.zap21_1`. The two device names alone cannot qualify a seed. Use a new run directory after any failure. Keep the two executables separate. Register only the exact test executables through the authorized workflow and verify their entries before running.

```powershell
$fixture = Join-Path $dir.FullName 'ScopedMixedFixture.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:ScopedMixedFixture /out:$fixture /r:"$api\Siemens.Engineering.Base.dll" /r:System.Web.Extensions.dll scripts\test-assets\ScopedInventoryProbe.cs scripts\test-assets\ScopedMixedFixture.cs
if ($LASTEXITCODE) { throw 'Fixture compilation failed.' }
foreach ($program in $fixture,$exe) {
    if (!(./scripts/Register-OpennessAllowList.ps1 -CheckOnly -ExecutablePath $program -SkipVersionedWhitelist).Registered) {
        throw 'Check the exact test executable registration.'
    }
}
$seed = Join-Path $dir.FullName 'Seed'
if (Test-Path -LiteralPath $seed) { throw 'Use a fresh directory.' }
Copy-Item -LiteralPath 'C:\Disposable\TestF09' -Destination $seed -Recurse
& $fixture $dir.FullName --confirm-disposable
if ($LASTEXITCODE) { throw 'Mixed fixture setup failed.' }
$archive = Get-FileHash (Join-Path $dir.FullName 'Mixed.zap21_1')
$working = Join-Path $dir.FullName 'Readback'
if (Test-Path -LiteralPath $working) { throw 'Use a fresh copy.' }
Copy-Item -LiteralPath (Join-Path $dir.FullName 'Build\TestF09') -Destination $working -Recurse
$reads = Join-Path $dir.FullName 'mixed.jsonl'
& $exe (Join-Path $working 'TestF09.ap21_1') > $reads
if ($LASTEXITCODE) { throw 'Mixed fixture probe failed.' }
if ((Get-FileHash $archive.Path).Hash -ne $archive.Hash) { throw 'Archive changed.' }
./scripts/Test-ScopedHardwareInventory.ps1 -SnapshotPath $reads -ExpectedDevices MainPLC,Remote1,ExcludedStation -QualifyEt200Mp | ConvertTo-Json -Depth 6
./scripts/Test-ScopedQualificationCases.ps1
```

### Results and limitations

| Disposable test | Result |
| --- | --- |
| Standard ET 200MP seed | Qualified for the one-module experiment |
| Same seed plus disconnected CPU 1511F-1 PN | Identical selected scope, 11 separately tracked outside rows |
| Same reference with confidential protection provisioned | Blocked by `WithPassword` even though the rack allowed the slot |
| Mixed 24-device project | Blocked by missing target, unsupported dependencies and unresolved IO |

All four projects matched across two opens. The setup archive hash remained unchanged. Twenty-three offline regression cases cover both positive and negative outcomes. No proposed DI module was inserted. The experiment did not compile hardware or inspect protected contents. Both `ApplyAvailable` fields remain false, including when `Qualification.QualifiedForExperiment` is true. The report's controller and station names describe the requested profile even on a refusal. Compare the fingerprints only for the same probe and serialization version. They represent observations and have no approval semantics.

## Phase 11C — Single-module transaction and rollback

[ScopedTransaction.cs](../scripts/test-assets/ScopedTransaction.cs) is an isolated acceptance executable for the Phase 11B archive. It cannot attach to a user session. By default it retrieves three new copies and closes each without saving. It does not call the HWD provider or change the CLI, MCP, or production import guards.

The executable requires explicit confirmation, a new output directory and the previously recorded archive digest. It holds the archive open for reading and checks the hash again at the end. Each copy must be unmodified and match the pinned SHA-256 of all 55 sorted records from the qualified mixed fixture, including the 11 outside records. The digest covers the UTF-8 compact JSON array without a line terminator. A different seed, hardware identifier, locale-dependent item name or changed peer can invalidate it. Stop on mismatch. Never substitute a digest from an unreviewed project.

| Copy | Check |
| --- | --- |
| Baseline | Compile the PLC and station separately. Capture messages and verify that the observed hardware stays unchanged. |
| Rollback | Recheck the project path, clean state, inventory and rack under exclusive access. Plug the DI, assign byte 120 and verify the full result. Then deliberately expect byte 121 in a test assertion. Dispose without committing and require an immediate baseline match with no unsaved changes. |
| Commit | Repeat the same insertion on a fresh copy. Commit in memory only after verification. Reread the project, compile both devices, compare diagnostics with the baseline and verify the hardware again. |

Each transaction uses a fresh preview and the same project object within a single exclusive session. There is no reusable approval token. The verifier preserves multiplicity when matching the original rows. Only the slot eligibility flag can change from true to false. The three extra rows must describe the slot 7 module, its generated submodule at position 1 with a new hardware identifier, and 32 input bits starting at byte 120 with the expected physical controller. Any unexpected failure aborts the run. Keep failed copies private and discard them after investigation.

### Reproduce the experiment

Use the Phase 11B shell variables and its reviewed archive hash. Compile the separate transaction executable. Follow the [registration workflow](CLI_TESTING.md) for that executable alone. Run in an ordinary shell after checking registration. Keep the output directory private. It contains project copies and compiler diagnostics.

```powershell
$transaction = Join-Path $dir.FullName 'ScopedTransaction.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:ScopedTransaction /out:$transaction /r:"$api\Siemens.Engineering.Base.dll" /r:System.Web.Extensions.dll scripts\test-assets\ScopedInventoryProbe.cs scripts\test-assets\ScopedTransaction.cs
if ($LASTEXITCODE) { throw 'Transaction probe compilation failed.' }
if (!(./scripts/Register-OpennessAllowList.ps1 -CheckOnly -ExecutablePath $transaction -SkipVersionedWhitelist).Registered) {
    throw 'Check the exact transaction probe registration.'
}
$run = Join-Path $dir.FullName "transaction-$([guid]::NewGuid())"
& $transaction $archive.Path $run $archive.Hash --confirm-disposable
if ($LASTEXITCODE) { throw 'Inspect the failed run. Do not reuse its project copies.' }
```

### Observed result on V21.1 Hotfix 1

Both runs observed 55 records before insertion and 58 afterwards. The forced rollback restored all 55 immediately with `IsModified=false`. The commit, post-compile and pending snapshots matched. After closing without saving, a new headless Portal reopened all three projects with the original 55 records and no unsaved changes. The archive hash stayed unchanged.

The transaction passed. Hardware compilation still failed with the same three errors and two warnings for each device before and after the change. The errors concerned full-access and confidential configuration passwords and the dependent communication certificate. The fixture is unsuitable for download. Compiler results are evaluated separately from transaction success.

These tests cover observable inventory on a controlled fixture with a disconnected failsafe peer. They do not prove hidden safety data, drive settings, access password state or persistence of the inserted module.

## Phase 11D — Persistence and mixed-project preservation

The optional `--save-fixture-copy` flag adds a fourth independent restore to the Phase 11C test. Only this copy can be saved. It must pass the same archive, project, clean state, scope, slot and transaction checks first. The harness saves once before compilation, closes the project, starts a new headless Portal and checks the exact project path and full inventory again. Both the save and reopen checks require a clean project. The tool then compiles the reopened PLC and station, compares each diagnostic with the baseline, rechecks the inventory and closes without saving compilation changes.

Use the reviewed archive and both registered executables from the earlier steps. Run this only on the synthetic fixture. Keep all project files, snapshots and compiler output private.

```powershell
$run = Join-Path $dir.FullName "persistence-$([guid]::NewGuid())"
foreach ($program in $transaction,$exe) {
    if (!(./scripts/Register-OpennessAllowList.ps1 -CheckOnly -ExecutablePath $program -SkipVersionedWhitelist).Registered) {
        throw 'Check the exact test executable registration.'
    }
}
& $transaction $archive.Path $run $archive.Hash --confirm-disposable --save-fixture-copy
if ($LASTEXITCODE) { throw 'Inspect the failed run. Do not retry on the same project.' }
$reads = Join-Path $run 'independent.jsonl'
& $exe (Join-Path $run 'persist\TestF09\TestF09.ap21_1') > $reads
if ($LASTEXITCODE) { throw 'Independent inventory read failed.' }
./scripts/Test-ScopedPersistence.ps1 -RunDirectory $run -IndependentReads $reads
if ((Get-FileHash $archive.Path).Hash -ne $archive.Hash) { throw 'Archive changed.' }
```

The [offline check](../scripts/Test-ScopedPersistence.ps1) compares the saved and reopened evidence with the in-memory commit and two additional reads from the separate inventory executable. For this fixed fixture it also requires the same inserted hardware and generated identifier on the rollback and unsaved commit controls. Missing intermediate snapshots fail the check. Both executables share the snapshot reader. The check compares all original rows, including the disconnected peer, and allows only the slot eligibility change and the three expected new rows. Keep the original three copies as controls. A matching inventory does not attest to hidden safety parameters or credentials.

### Persistence result on V21.1 Hotfix 1

The three unsaved controls reopened with 55 records each. The fourth copy had 58 records at commit, immediately after saving, after reopening and after compilation. Both separate probe reads matched the committed snapshot byte for byte. All 11 records for the disconnected failsafe station remained unchanged. The new input retained slot 7, submodule position 1, its hardware identifier, the controller binding and input bytes 120–123.

Saving and reopening both left the project clean. Compilation again marked it modified but produced the same hardware inventory and the same three errors and two warnings per device as the baseline. The test discarded compilation changes. The project remains unsuitable for download. These results apply to the pinned mixed fixture only. They do not establish safe writes on a shared IO system, a protected target or an arbitrary mixed project.
