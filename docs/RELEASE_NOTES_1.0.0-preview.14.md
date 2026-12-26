# OpenTiaToolkit 1.0.0-preview.14

**Unsigned Windows preview for TIA Portal V21 and documented V21.1 workflows.** The CLI and MCP share 211 commands. MCP adds three session tools.

## Security update

Upgrade the package that supplies your TIA Portal worker. Preview.14 updates YamlDotNet from 16.3.0 to 18.1.2 to address [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). A malformed YAML file could cause the worker to stop unexpectedly.

- **Installed CLI or MCP server** — Update the Windows installation. Setup includes the V21 and native V21.1 workers.
- **Claude Desktop MCPB** — Replace the bundle with the `opentia-toolkit.mcpb` from this release. It includes its own V21 compatibility worker.
- **Portable agent plugin** — Update the installed toolkit that the plugin launches.

## Find a command by task

Browse [24 engineering areas](COMMAND_INDEX.md), from PLC hardware and LAD or SCL editing to WinCC Unified screens, alarms and logging. The examples show how to check 12 bindings against 11 tags and validate engineering blueprints with PowerShell. [Download the searchable HTML index](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.14/command-index-preview.14.html) and open it locally to search without an internet connection.

## Install or upgrade

1. Download `OpenTiaToolkit-1.0.0-preview.14-Setup.exe`, `INSTALLER-SHA256SUMS.txt`, and `UNSIGNED-NOTICE.txt` from the same release. Verify the installer checksum before running it. Windows may show an unknown-publisher warning. [Release assets](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.14) · [Checksum instructions](../README.md#install-a-preview)
2. Finish active Toolkit sessions, run Setup, and keep worker registration selected. The Windows installer includes the CLI, MCP host, skills, V21 compatibility worker, and native V21.1 worker. The portable agent plugin uses the installed host. The Claude Desktop MCPB bundles the V21 compatibility worker.
3. Refresh any separately copied client skills from the same installation. Start a new client session and run `version` and `doctor` to check the product version, Portal release, and worker path. Review explicit executable overrides if the client selects an older build. [Setup](SETUP.md) · [Agent clients](INSTALL_AGENT_PLUGINS.md) · [Version support](TIA_PORTAL_VERSION_SUPPORT.md)

Use backups and disposable projects for initial writes. The validation record lists the exact source commit, worker profiles, and acceptance scope. [Validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.14/VALIDATION_PREVIEW14.md)
