# OpenTiaToolkit 1.0.0-preview.15

**Unsigned Windows release candidate for TIA Portal V21 and scoped V21.1 workflows.** The installer includes both workers. The Claude Desktop MCPB bundles the V21 compatibility worker. Use the installed MCP server for native V21.1 operations and check the selected worker with `doctor`.

## Hardware Declaration Data

1. [Export a standalone project](HARDWARE_AUTOMATION.md#hardware-declaration-export) with a licensed native V21.1 session. Keep the YAML, Siemens lock file and toolkit manifest together. Check device coverage even when Siemens reports success.
2. [Inspect offline](HARDWARE_AUTOMATION.md#offline-hardware-declaration-inspection) with either worker. Review safety, protection, drive inventory and optional [GSDML comparisons](HARDWARE_AUTOMATION.md#compare-gsdml-slots-offline).
3. [Preview on a disposable project](HARDWARE_AUTOMATION.md#hardware-declaration-import). Native import targets an empty standalone project. For a saved populated target, additive mode uses the hardware API for [independent additions](HARDWARE_AUTOMATION.md#independent-additions), new ET 200MP stations or [additional modules](HARDWARE_AUTOMATION.md#append-modules-to-an-existing-et-200mp). Review selectors, IO ranges and the preview hash before authorizing a change.
4. Verify readback and transaction status. Stop if recovery is required. [Compile the device](HARDWARE_AUTOMATION.md#device-compilation) and review diagnostics before deciding whether to save. No import saves or downloads to hardware.

## Qualification limits

Keep the project archive. A hardware declaration alone cannot restore the complete engineering project. Partial exports, GSDML declarations, detected Startdrive devices, failsafe configurations and unsupported protection settings block import. A separate [GSD station layout patch](HARDWARE_AUTOMATION.md#gsd-station-reconstruction) covers selected modules and IO only.

The [candidate validation record](PREVIEW15_ACCEPTANCE.md) distinguishes a complete ET 200MP round trip from a mixed project that exported only 12 of 24 devices. The ET 200MP fixture retained its hardware but failed compilation with three credential and certificate errors. The candidate has 215 shared commands and three MCP session tools. The [source command index](COMMAND_INDEX.md) also includes subsequent work. Verify the installer against its published SHA-256 checksum before running it.
