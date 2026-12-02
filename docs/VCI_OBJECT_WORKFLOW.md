# V21.1 VCI object workflow

Use the VCI object commands to export a package, connect a matching package to an engineering object, or synchronize an existing mapping. The commands require TIA Portal V21.1 or a later V21-line release. The workflows below were validated on V21.1 with the V21 compatibility worker. [Portal version support](TIA_PORTAL_VERSION_SUPPORT.md)

## Choose the operation

| Object kind | Format | Export and map | Connect existing package | Workspace to project | Project to workspace |
| --- | --- | --- | --- | --- | --- |
| `unified-screen` | `SimaticSD` | Yes | Matching package | Existing mapping | Existing mapping with the same package file names on both sides |
| `unified-tag-table` | `SimaticSD` | Yes | Unsupported | Existing mapping | Unsupported |
| `unified-library-udt` | `SimaticSD` | Yes | Matching package | Creates an `InWork` revision | Unsupported |
| `named-value-type` | `Document` | Yes | Unsupported | Decimal edits to existing members of one unpublished type | Unsupported |
| `plc-user-alarm-text-list` | `s7tl` | Yes, in a dedicated empty workspace | Unsupported | Existing translations through a mapping exported in the same session | Unsupported |

- Use `export-vci-object` to write a new package and create its mapping. Use a new or empty subdirectory inside the workspace.
- Use `connect-vci-object` to map an existing, complete package that already matches the project.
- Use `sync-vci-object` to preview and apply changes through an existing mapping. Pick the direction based on which copy should supply the content.
- Use the [PLC block VCI commands](CLI_USAGE.md#version-control-interface-vci) for PLC blocks and bulk PLC synchronization.

## Select the Portal and exact target

Use `doctor` to check `portalRelease`. Use `list-instances`, `connect-instance`, and `get-project-info` to verify the intended open project. In automatic mode the toolkit starts with the highest installed V21-line release that exposes the V21 compatibility API. Selecting a running PID routes the connection to that instance's release. Disconnect the current attachment before switching releases. To pin the host, set `OPEN_TIA_PORTAL_VERSION` in the CLI or MCP host environment. Both releases expose the same command catalog. On V21, capability discovery reports the release requirement in `UnavailableReason`, and export, connect, and sync reject the operation.

Use `list-vci-workspaces` and `list-vci-mappings` for the workspace and mapping inventory. Pass `workspace-name`, `object-kind`, and the exact selectors to `get-vci-object-capabilities`. Read `CanExport`, `CanConnect`, `FileFormats`, and `UnavailableReason` for the selected operation. For sync, use the inventory and the operation table above. If Siemens exposes an ambiguous mapped name, identify the mapping in Portal before proceeding.

| Object kind | Exact selectors |
| --- | --- |
| Unified screen | `hmi-name` and `screen-path`. Use `list-hmis` and `list-hmi-screens` to identify the software name and full path including any screen groups. |
| Unified tag table | `hmi-name` and `table-path`, including any tag-table groups. |
| Unified library UDT | `library-type-path` relative to the project library Types folder. Use `list-library-types` with `library-scope=project`. |
| Named Value Type | `plc-name`, `unit-name`, and `document-path` including any type groups and the `.nvt` suffix. An explicit export `file-name` includes `.nvt`. |
| PLC user alarm text list | `plc-name` and `text-list-name`. Add `unit-name` for a software-unit list. Import also requires the workspace-relative `mapping-path` to the exact `.s7tl` file. |

Keep the session open between steps. Use interactive CLI, a single CLI script, or the same MCP session. Save the project only as a separate lifecycle action. When a V21 project is open in V21.1, check the [save behavior and release rules](TIA_PORTAL_VERSION_SUPPORT.md) before persisting a mapping or an import.

## Export or connect a package

Run these commands in the connected CLI session, replacing the names and paths with your selected target. MCP accepts the same command names and fields as tool names and arguments.

```text
get-vci-object-capabilities --workspace-name="HMI_Repo" --object-kind=unified-screen --hmi-name="HMI_RT_1" --screen-path="Main/Overview"
export-vci-object --workspace-name="HMI_Repo" --object-kind=unified-screen --hmi-name="HMI_RT_1" --screen-path="Main/Overview" --relative-directory="Screens/Overview" --file-format=SimaticSD --confirm=true
```

Export checks the primary file, required companions, and a fresh Siemens `Equal` status before reporting success. The result lists the relative path, size and SHA-256 of each package file. Keep all files together, including referenced script, text and font files.

For a complete package already present in the chosen workspace, use `connect-vci-object` when `CanConnect` is true. Set `relative-directory` to the existing package directory or `.` for the workspace root. Set `file-name` to the base name before the format suffix.

```text
get-vci-object-capabilities --workspace-name="Library_Repo" --object-kind=unified-library-udt --library-type-path="Drives/Motor"
connect-vci-object --workspace-name="Library_Repo" --object-kind=unified-library-udt --library-type-path="Drives/Motor" --relative-directory="Types" --file-name=Motor --file-format=SimaticSD --confirm=true
```

The library package contains `Motor.def.hmi.yml`, `Motor.def.hmi.libinfo`, and `Motor.def.hmi.libint`. After a failed export or connection, inspect the inventory and package directory before retrying. If Siemens returned a new mapping and verification failed, the toolkit attempts to remove that mapping. Inspect any files left by a failed export before deciding whether to reuse the directory.

## Preview, apply, and verify a sync

For Unified screens maintained in Git, use the [mapped WinCCML editing reference](../skills/hmi-unified-agent-editing/references/winccml-screens.md#mapped-vci-screen-editing). For a one-time transfer into a new screen, use [standalone WinCCML screen exchange](WINCCML_SCREEN_EXCHANGE.md). For a targeted edit directly in TIA, use the [screen JSON patch workflow](CLI_USAGE.md#apply-hmi-screen-json-patch).

1. Review the package diff and run `sync-vci-object` with the exact target, direction, and `dry-run=true`. Review `Changes` and `PreviewSha256`. Package previews report changed files and hashes. Named Value Type previews report changed member values.
2. Apply only the reviewed changes with the same arguments, `dry-run=false`, `confirm=true`, and `preview-sha256` set to the exact value returned by the preview. Run a fresh preview when the source, target, mapping or session changes.
3. Verify `Applied=true`, `Verified=true`, and `Mapping.Status=Equal` on a completed screen, tag-table, Named Value Type, or alarm sync. A no-op reports `Applied=false` with independently verified matching content. For a library UDT import, verify `DraftVersion` and use `get-library-type-versions` to inspect the new draft and committed default.

### Import from the workspace

Choose `workspace-to-project` to import file edits. Keep the baseline package for review and reversal.

```text
sync-vci-object --workspace-name="PLC_Repo" --object-kind=named-value-type --plc-name="PLC_1" --unit-name="Unit_1" --document-path="Types/Mode.nvt" --direction=workspace-to-project --dry-run=true
sync-vci-object --workspace-name="Alarm_Repo" --object-kind=plc-user-alarm-text-list --plc-name="PLC_1" --text-list-name="Messages" --mapping-path="Alarms/Messages.s7tl" --direction=workspace-to-project --dry-run=true
```

- **Named Value Type.** Edit decimal values of existing members in one unpublished UTF-8 `.nvt` document. Preserve the name, namespace, integer base type, attributes, member names and order, and default. The toolkit compiles the selected software unit and independently verifies the original document if it rolls back after a compiler failure.
- **Tag table.** Keep the complete exported representation, including defaults. Siemens may add defaults to abbreviated definitions or retain a tag omitted from the file. A readback mismatch triggers rollback.
- **PLC alarm text list.** Export the exact list into a dedicated empty workspace in the same toolkit session before import. Retrieve the `.s7tl` mapping path through `list-vci-mappings` and pass it relative to the workspace root. Change existing translations and preserve the list identity, metadata, languages and ranges. Openness can leave the mapped object name blank. `MappingIdentityUnavailable` is expected even when the toolkit has the same-session export binding it needs for import. If that binding is lost after a reset or restart, export to a new dedicated workspace and review the edits against that fresh package before applying.

- **Unified library UDT.** Edit the definition YAML and preserve the metadata and integrity companions. The toolkit verifies the new `InWork` revision and the existing committed default. Siemens can report `Unequal` while the draft is open. Review or release the draft in Portal as a separate action. Resolve an existing draft before importing again.

Use the native V21.1 document commands to transfer an alarm list between projects or import one without a VCI workspace. [Standalone PLC alarm text lists](PORTABLE_ALARM_AND_LIBRARY_TEXTS.md#plc-alarm-text-lists)

### Refresh a Unified screen from TIA

Choose `project-to-workspace` when the project supplies the intended content. Both sides must have the same set of package file names. The toolkit backs up the workspace package and verifies the refreshed bytes against an independent project export.

Pass the following arguments to preview a refresh with the MCP tool `sync-vci-object`.

```json
{
  "workspace-name": "HMI_Repo",
  "object-kind": "unified-screen",
  "hmi-name": "HMI_RT_1",
  "screen-path": "Main/Overview",
  "direction": "project-to-workspace",
  "dry-run": true
}
```

For a failure that reports verified recovery, check the mapping status before retrying. Siemens can retain stale comparison status after rollback, even when independent readback verified the original content. If recovery cannot be verified, inspect the retained backup path from the error before making further changes.

## Configure MCP file access

Include the resolved package directories in `OPEN_TIA_MCP_ALLOWED_ROOTS`. The worker checks those paths even when they come from an existing Portal mapping. `OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES` applies to each input file read through the mapping. For an intentional screen refresh, the MCP client must also enable `OPEN_TIA_MCP_ALLOW_FILE_OVERWRITE=true` alongside the per-call confirmation. Use an MCP host and worker from the same toolkit build so both support resolved-path enforcement. [MCP setup](SETUP.md)
