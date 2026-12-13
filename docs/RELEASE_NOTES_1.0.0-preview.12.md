# OpenTiaToolkit 1.0.0-preview.12

**Unsigned Windows preview for TIA Portal V21 and scoped V21.1 workflows.** This release makes large Unified HMI inventories easier to search, speeds up bulk AutomationML comparisons and streams CSV exports. The CLI and MCP share 211 commands. MCP adds three session tools.

## Search large Unified tag trees

Use `--root-path` when you know the tag or subtree. For a broader search, choose the smallest amount of data you need.

| Goal | Options for `list-hmi-tags` |
| --- | --- |
| Find names and paths | `--include-details=false` |
| Keep types, tag tables and member counts without reading multilingual labels | `--include-display-names=false` |
| Match text in display names | Keep details and display names enabled, the default |
| Limit work on a sparse or missing match | `--max-scanned=2500` counts all inspected tags, including parents and nonmatches |
| Limit returned matches | `--max-results=100` stops a live search after the first 100 matches in traversal order, then sorts those matches by path |

Skipping display names also excludes them from filtering. JSON returns a null label and CSV leaves that field empty. If a scan cannot finish within the inspection limit, it reports `scanIncomplete=true`, returns no partial rows and leaves the output file untouched. A scan limit counts tags, so elapsed time still depends on Siemens reads.

### Search the same snapshot twice

In a connected interactive CLI or script, substitute your Unified HMI name. Use the same session for both commands. The first reads the selected tree through depth 6. The second searches the captured values in memory.

```text
list-hmi-tags --hmi-name="HMI_1" --allow-full-scan=true --include-display-names=false --max-depth=6 --snapshot-mode=capture --max-scanned=60000 --filter="Motor" --max-results=100
list-hmi-tags --hmi-name="HMI_1" --allow-full-scan=true --include-display-names=false --max-depth=6 --snapshot-mode=reuse --filter="Pump" --max-results=100
```

Capture requires a positive scan limit and reads nonmatches too. Reuse requires compatible coverage. After edits, capture again or use the default live mode. For one search, start with a scoped live read.

On one disposable V21 project, a live lookup returned 2,500 rows in 4.10 seconds. Capturing 50,512 tags took 61.76 seconds. Reusing the snapshot returned the same 2,500 rows in 7.74 milliseconds. All three CSV files were byte-identical. These single-run timings include CSV creation with display names disabled. [Test conditions](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.12/VALIDATION_PREVIEW12.md)

The CLI reports progress on standard error. Ctrl+C requests cancellation at the next checkpoint after the active Siemens read returns. MCP clients can supply a progress token or call `operation-status`. [CLI examples and snapshot rules](CLI_USAGE.md#list-hmi-tags) · [MCP progress and cancellation](MCP_PROTOCOL.md)

## Other changes since preview.11

- AutomationML comparison reuses object and parent lookups. Batch planning checks tag names and occupied address ranges per PLC. A single missing object uses a direct conflict check. Large batches benefit most. Small comparisons can take slightly longer.
- AutomationML station preview and apply check the same controller interface, I/O system and subnet. Resolve missing or ambiguous targets before applying. [Supported additions](AUTOMATIONML.md)
- PLC, hardware and VCI CSV exports stream rows through a shared writer. Existing columns, escaping and output formats are preserved.
- The MCP host uses System.Text.Json 10.0.16. Contributors can run `dotnet format` on the solution without the previous project-reference warnings.

## Install or upgrade

1. Download `OpenTiaToolkit-1.0.0-preview.12-Setup.exe`, `INSTALLER-SHA256SUMS.txt` and `UNSIGNED-NOTICE.txt` from the same [preview.12 release](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.12). Verify the [installer checksum](../README.md#install-a-preview). Windows may show an unknown-publisher warning.
2. Finish active Toolkit sessions, run Setup and keep worker registration selected. The Windows installer includes the V21 compatibility worker and the native V21.1 worker. The portable agent plugin needs the installed product. The Claude Desktop MCPB bundles only the V21 compatibility worker.
3. Restart the client or open a new shell. Run `version` and `doctor` to confirm the build, selected Portal release and worker path. Review explicit `OPEN_TIA_*` overrides if an older worker is selected. [Setup](SETUP.md) · [Version support](TIA_PORTAL_VERSION_SUPPORT.md) · [Agent clients](INSTALL_AGENT_PLUGINS.md)

Use backups and disposable projects for initial writes. The [validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.12/VALIDATION_PREVIEW12.md) covers the exact source commit, staged workers and extracted installer files. Clean-machine installation and in-place upgrades remain untested.
