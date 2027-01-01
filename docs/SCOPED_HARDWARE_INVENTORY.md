# Phase 11A — Direct hardware inventory on complex projects

Can Openness observe the scope of a one-module addition even if Hardware Declaration Data omits unrelated devices? The first experiment measures inventory coverage, repeatability after reopen and gaps in address ownership. It cannot authorize a change.

## Why this needs a separate path

The Phase 7C import path screens the entire project for failsafe and drive hardware, captures a complete baseline, resolves selectors through the lock file and checks the result against a new export. Relaxing the export check would also weaken identity, verification and rollback checks. Keep that path intact.

The generic device enumerator visits project devices and user groups. On the mixed fixture it returned 11 devices. The separate export inventory enumerated 24, including 13 in the ungrouped collection. Siemens wrote only 12 to YAML. The probe reads all three collections explicitly, including nested groups, without calling the HWD provider.

## Reproduce the read-only experiment

Use PowerShell 7 on the licensed V21.1 Hotfix 1 test machine with the default Siemens installation and .NET Framework 4.8. Use a fresh, closed disposable copy of a standalone project without proxies. Never point the helper at an original. Opening and closing a project can change working files. The helper owns a new headless Portal, checks the exact project path, reads under exclusive access, closes without saving and repeats. It never attaches to a running user session.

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

## Results on V21.1 Hotfix 1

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

## Next experiment

1. Build an independent disposable mixed fixture with the qualified standard controller and ET 200MP station on a separate IO system, plus unrelated unsupported hardware. Keep a pristine archive. Confirm that the proposed target and its dependency chain exclude protected, safety and drive hardware.
2. Resolve a single station, head, controller, interface, subnet and IO system. Require matching inventory across reads. Check physical slot availability and controller-specific ranges. Block ambiguous ownership in the affected scope and any potential overlap with unresolved ranges. Reject the real mixed fixture as a target.
3. Before any write, bind an exact one-module plan to the session, project and fresh inventory. Recheck under exclusive access. Allow only the new module, its generated children, expected identifiers and exact IO assignments. Require independent readback of the station and dependencies and an unchanged unrelated inventory.
4. Force a verification failure after plugging on a disposable copy. Verify rollback with fresh reads. Test stale selections, conflicting addresses, changed unrelated equipment and protected dependencies. Separately compare compilation and save/reopen results on a successful copy. Keep writes unavailable until these checks pass.
