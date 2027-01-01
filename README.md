<p align="center">
  <img src="docs/assets/opentia-toolkit-logo.png" alt="OpenTiaToolkit" width="440">
</p>

<p align="center"><strong>Siemens TIA Portal V21 and V21.1 engineering with a Windows CLI and MCP server.</strong></p>

<p align="center">
  <a href="#tia-portal-v211-support"><img alt="TIA Portal V21 and scoped V21.1 compatibility" src="https://img.shields.io/badge/TIA_Portal-V21_%2F_V21.1-0078D4"></a>
  <img alt="Windows" src="https://img.shields.io/badge/platform-Windows-0078D6">
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-2ea44f"></a>
</p>

OpenTiaToolkit connects to Siemens TIA Portal through TIA Portal Openness. Use the Windows command line (CLI) to build internal tools for repeatable tasks, or connect a coding agent that supports local Model Context Protocol (MCP) servers over stdio. Both use the same engineering commands.

**[Browse the command index by task](docs/COMMAND_INDEX.md)** · 24 areas across [PLC hardware and programming](docs/COMMAND_INDEX.md#plc-hardware-and-programming), [WinCC Unified](docs/COMMAND_INDEX.md#wincc-unified-engineering) and [projects and team workflows](docs/COMMAND_INDEX.md#tia-projects-and-team-workflows).

- **Check an I/O list.** Compare PLC tag addresses with configured hardware ranges and review unmatched tags. [Hardware audit](docs/HARDWARE_AUTOMATION.md)
- **Change a PLC block.** Export a block, review a LAD or SCL change, trace affected objects and compile. [PLC code transactions](docs/CLI_USAGE.md#persistent-multi-block-plc-code-transactions)
- **Build a Unified overview.** Create a screen, bind its indicators to existing tags and read the screen back to verify each binding. [Screen example](docs/COMMAND_INDEX.md#check-a-unified-screen)

<p align="center"><a href="#tia-portal-v211-support">V21.1 workflows</a> · <a href="#quick-start">Quick start</a> · <a href="https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.14">Download preview.14</a> · <a href="docs/generated/COMMAND_REFERENCE.md">Command reference</a></p>

## Preview.15 release candidate · Hardware Declaration Data

**Review a station before importing it.** [Inspect the YAML offline](docs/HARDWARE_AUTOMATION.md#offline-hardware-declaration-inspection) with either worker. The native V21.1 worker can [export a standalone project](docs/HARDWARE_AUTOMATION.md#hardware-declaration-export), [preview an import](docs/HARDWARE_AUTOMATION.md#hardware-declaration-import) and verify supported hardware in memory. Compile and save separately.

- **Build a new configuration** from the [ET 200SP](docs/HARDWARE_AUTOMATION.md#et-200sp-distributed-io), [ET 200MP](docs/HARDWARE_AUTOMATION.md#et-200mp-and-module-variants) or [dual PROFINET](docs/HARDWARE_AUTOMATION.md#multiple-profinet-interfaces) examples.
- **Extend a saved project** with [an independent network](docs/HARDWARE_AUTOMATION.md#independent-additions), [a station on an existing IO system](docs/HARDWARE_AUTOMATION.md#add-stations-to-an-existing-io-system) or [modules on an existing ET 200MP](docs/HARDWARE_AUTOMATION.md#append-modules-to-an-existing-et-200mp).
- **Check the limits.** Partial exports, GSDML declarations, detected drives, failsafe configurations and unsupported protection settings block import. Preserve all companion files and review the [release notes](docs/RELEASE_NOTES_1.0.0-preview.15.md).

The candidate includes 215 shared CLI and MCP commands plus three MCP session tools. The [qualification report](docs/PREVIEW15_ACCEPTANCE.md) covers a verified ET 200MP round trip and a mixed project where Siemens declared only 12 of 24 devices. The published preview.14 lacks the Hardware Declaration Data commands. [Build the native worker](#build-from-source) to try the candidate.

## TIA Portal V21.1 support

The **unsigned 1.0.0-preview.15** candidate installer includes the V21 compatibility worker and the native V21.1 worker. Run `doctor` to check which worker the selected Portal uses. The Claude Desktop MCPB bundles only the compatibility worker. [Preview.15 release notes](docs/RELEASE_NOTES_1.0.0-preview.15.md) · [Build from source](#build-from-source)

- **Edit Unified screens in version control.** Export, connect and synchronize Siemens WinCCML packages, including the screen YAML and its text, font and JavaScript files. Preview and verify changes in TIA, or refresh a mapped package from the project. [WinCCML editing guide](skills/hmi-unified-agent-editing/references/winccml-screens.md)
- **Transfer a standalone Unified screen.** Use the native V21.1 worker to export a portable WinCCML package or create a new screen from it. [Standalone screen exchange](docs/WINCCML_SCREEN_EXCHANGE.md)
- **Reuse Unified assets and engineer recipes.** Use native V21.1 master copies for library reuse, then inspect parameter set types and review engineering preset changes before applying them. [Unified master copies and recipes](docs/UNIFIED_MASTER_COPIES_AND_RECIPES.md)
- **Transfer alarm text lists and translate library assets.** Use native V21.1 `.s7tl` files between PLC projects and reviewed Siemens workbooks for project and user global libraries. [Portable alarm texts and library translations](docs/PORTABLE_ALARM_AND_LIBRARY_TEXTS.md)
- **Validate a project or its PLC tags.** The native V21.1 worker reports project integrity findings and checks the data type and logical address of existing PLC tags. [Project and PLC tag validation](docs/PROJECT_AND_PLC_TAG_VALIDATION.md)
- **Export and sync more project objects.** Use VCI packages for Unified tag tables, Unified library UDTs, Named Value Types and PLC user alarm text lists. The operation matrix lists the supported sync directions and limits for each kind. [VCI capability matrix](docs/VCI_OBJECT_WORKFLOW.md#choose-the-operation)
- **Work with V21 and V21.1 side by side.** The toolkit defaults to the highest installed release with the V21 compatibility API. Select a running instance by PID or pin a release with `OPEN_TIA_PORTAL_VERSION`. Open V21 projects without migration, and use Save As when you need a V21.1 copy. [Release selection and project lifecycle](docs/TIA_PORTAL_VERSION_SUPPORT.md#assembly-loading)

## Quick start

### Requirements

- Windows with .NET Framework 4.8 and a supported TIA Portal release with Openness enabled. [Version support](docs/TIA_PORTAL_VERSION_SUPPORT.md)
- Membership in the **Siemens TIA Openness** Windows group; sign out and back in after changing membership.
- Administrator access to install under Program Files and register the packaged workers with Siemens Openness.
- The Siemens engineering licenses required by the workflow; see the [support matrix](#compatibility).
- An MCP client if you want agent integration.

### Install a preview

Download the [preview.14 Windows installer](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.14/OpenTiaToolkit-1.0.0-preview.14-Setup.exe) and [INSTALLER-SHA256SUMS.txt](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.14/INSTALLER-SHA256SUMS.txt) into the same folder. This preview is [unsigned](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.14/UNSIGNED-NOTICE.txt). Windows may show an unknown-publisher warning. [Validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.14/VALIDATION_PREVIEW14.md) · [All releases](https://github.com/mistik91/OpenTiaToolkit/releases)

Verify the installer before running it:

```powershell
$expected, $installer = ((Get-Content .\INSTALLER-SHA256SUMS.txt -Raw).Trim() -split '\s+', 2)
$actual = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'Installer checksum mismatch' }
```

Finish active Toolkit sessions, then run Setup and keep **Register the packaged OpenTiaToolkit workers with Siemens Openness** selected. Refresh any skills you copied into your agent client from the same installation. In a new terminal, check the installed version and worker.

```powershell
& "C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe" version
& "C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe" doctor
& "C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe"
```

In the interactive CLI, select an existing TIA instance and inspect its project:

```text
list-instances
connect-instance --instance-id=<process-id>
list-projects
list-devices
portal-status
```

Keep connected workflows in one interactive or [script session](docs/CLI_USAGE.md). Follow [setup and troubleshooting](docs/SETUP.md) for non-standard installations.

### Connect your agent

For client packages and configuration examples, use the [plugin installation guide](docs/INSTALL_AGENT_PLUGINS.md) or [client configuration matrix](docs/mcp-client-configs/README.md). The preview.8 portable integration was exercised in Codex; the presence of a package for another client does not establish installed acceptance in that client. Enable one OpenTia integration per client. A typical stdio configuration is:

```json
{
  "mcpServers": {
    "opentia": {
      "command": "C:\\Program Files\\OpenTiaToolkit\\mcp\\OpenTiaToolkit.MCP.exe",
      "args": [],
      "env": {
        "OPEN_TIA_MCP_LOG_LEVEL": "Error",
        "OPEN_TIA_MCP_TOOL_TIMEOUT_SECONDS": "600"
      }
    }
  }
}
```

The portable Agent Plugins package includes 18 engineering workflow skills and a launcher that finds the installed MCP server. Install the product binaries and TIA separately. [Agent plugin package](plugins/opentia-toolkit-agent-plugin)

## Review, apply, verify

![Engineering workflow: inspect, preview, apply, verify](docs/assets/engineering-workflow.svg)

Start with a read of the exact project and target. Use the operation's preview or dry-run and inspect its diagnostics. Confirm the reviewed change, then perform a fresh read and compile where applicable. Examples are included for [PLC tags](examples/blueprints/ensure-plc-tags.json), [Unified screens](examples/blueprints/create-unified-screen.json), and [PROFINET devices](examples/blueprints/configure-profinet-device.json).

Blueprints orchestrate reviewed steps sequentially. Earlier successful steps remain applied if a later step fails; use the [completion and recovery guidance](docs/BLUEPRINTS.md#completion-and-partial-failures). Individual PLC, HMI, and hardware transaction workflows have their own rollback boundaries.

## What you can automate

Use the [command index](docs/COMMAND_INDEX.md) to find a task or [open the searchable source index](docs/assets/command-index-preview.15.html) for offline use. Open the saved HTML in a browser.

Independent preview.8 acceptance covers a smaller set of targets and operations. Consult the [qualification matrix](docs/PREVIEW8_ACCEPTANCE.md) and validate other workflows on a disposable project before use.

| Area | Workflows |
|---|---|
| Projects | Discover and connect to TIA, open/create/retrieve/archive projects, inspect project trees |
| PLC | Block and type import/export, LAD via SIMATIC SD (S7DCL), native SCL, tags, cross-references, compilation, persistent code transactions, guarded PLCSIM Advanced probes |
| WinCC Unified | Screen creation, JSON edits, Next Gen editor PNG capture, tag bindings and WinCCML exchange, discrete alarms, trends and data logging, recipes, texts and faceplates |
| Hardware | [Hardware Declaration Data](docs/HARDWARE_AUTOMATION.md#hardware-declaration-export), station compilation, catalog discovery, modules, PROFINET, IO addresses, Startdrive telegrams, GSD/GSDML parameters and AutomationML |
| VCI and libraries | Workspace mappings and synchronization, [V21.1 object package workflows](docs/VCI_OBJECT_WORKFLOW.md), library inspection and master copies, project-language import/export |
| Collaboration | Identity-bound Multiuser inspection and local-session workflows; check-in is handed to the owning TIA UI |

Use the [CLI reference](docs/generated/COMMAND_REFERENCE.md), [MCP reference](docs/generated/MCP_TOOL_REFERENCE.md), and [machine-readable catalog](docs/generated/command-catalog.json) for exact commands and arguments.

For visual HMI work, start a capture-ready TIA session, open the intended screen in the Next Gen editor, and capture the editor before and after applying a patch. Capture can run while the windowed editor is in the background and requires no project compile. [Unified HMI capture workflow](docs/CLI_USAGE.md#capture-the-next-gen-screen-editor)

## Compatibility

| Component | Scope |
|---|---|
| TIA Portal V21 | Supported release line. Scoped installed tests cover Update 2 Hotfix 1 and Update 3. The binary benchmark remains Update 2. |
| TIA Portal V21.1 | The V21 compatibility worker covers release routing, project lifecycle and scoped VCI workflows. The native worker adds the [V21.1 operations listed above](#tia-portal-v211-support). [V21.1 validation](docs/TIA_PORTAL_VERSION_SUPPORT.md#v211-compatibility-validation) |
| Other TIA majors | The worker runs on the V21 release line. Siemens Openness can migrate eligible older project and archive formats. |
| PLC engineering | The required STEP 7 edition/license and target capabilities must be available; doctor does not verify licensing |
| HMI | WinCC Unified engineering. Editor capture requires a visible Next Gen editor session. Licenses and culture configuration depend on the workflow |
| Simulation | PLCSIM Advanced is optional and required for simulator download/behavior workflows; physical PLC downloads are outside those guarded workflows |
| Drives and collaboration | Appropriate Startdrive and Multiuser/Project Server components and licenses are required |

Run `doctor` to confirm the selected Portal release and worker. The CLI and MCP share 218 commands in the source tree, including [offline hardware comparison and compatibility analysis](docs/HARDWARE_AUTOMATION.md#compare-hardware-declarations-offline) and [new PLC provisioning](docs/HARDWARE_AUTOMATION.md#import-and-provision-a-new-plc) added after candidate qualification. MCP adds three session tools. `get-vci-object-capabilities` reports which VCI operations the selected release and object support. Validate writes on a disposable project with the relevant licenses and components. [Version support](docs/TIA_PORTAL_VERSION_SUPPORT.md) · [API compatibility](docs/API_COMPATIBILITY.md)

## Architecture and safety

```mermaid
flowchart LR
    U[Engineer or agent] --> CLI[CLI]
    U --> MCP[MCP server]
    CLI --> APP[Validation and mutation policy]
    MCP --> APP
    APP -->|Versioned IPC| W[Isolated V21 or native V21.1 worker]
    W --> TIA["TIA Portal V21 / V21.1"]
```

CLI and MCP stay vendor-free. A version-specific worker owns Siemens objects and serializes requests. Central mutation policy requires confirmation; supported previews and transaction checks constrain changes. Results preserve blocked, partial, rollback, and transport outcomes. Audit records redact secrets and apply tokens, and MCP file access is constrained by allowed roots and size/overwrite policy.

Blueprint tokens are short-lived, single-use, and bound to desired state and project context. Keep backups and review domain-level concurrency checks before applying changes. Read [production architecture and recovery](docs/PRODUCTION_ARCHITECTURE.md) and [security policy](SECURITY.md) for details.

## Build from source

Install the .NET SDK selected by [global.json](global.json), the .NET Framework 4.8 targeting tools, and the Siemens V21 PublicAPI. For a default V21.1 installation, build against its V21 compatibility directory.

```powershell
git clone https://github.com/mistik91/OpenTiaToolkit.git
cd OpenTiaToolkit
dotnet restore .\OpenTiaToolkit.sln --locked-mode
$api = Join-Path $env:ProgramFiles 'Siemens\Automation\Portal V21.1\PublicAPI\V21\net48'
dotnet build .\OpenTiaToolkit.sln -c Release --no-restore "-p:TiaPortalPublicApiPath=$api"
```

For a default V21 installation, omit the `TiaPortalPublicApiPath` override. Register the rebuilt worker in an elevated PowerShell session with `-PortalVersion 21.1` for V21.1 or `-PortalVersion 21.0` for V21.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Register-OpennessAllowList.ps1 `
  -ExecutablePath .\src\OpenTiaToolkit.Worker.V21\bin\Release\net48\OpenTiaToolkit.Worker.V21.exe `
  -PortalVersion 21.1
```

Point your shell at the rebuilt worker and verify the selected Portal before connecting to a project.

```powershell
$env:OPEN_TIA_WORKER_V21_EXE = (Resolve-Path .\src\OpenTiaToolkit.Worker.V21\bin\Release\net48\OpenTiaToolkit.Worker.V21.exe).Path
.\src\OpenTiaToolkit.CLI\bin\Release\net48\OpenTiaToolkit.CLI.exe doctor
```

For development MCP setup and other install layouts, see the [setup guide](docs/SETUP.md) and [contribution guidance](CONTRIBUTING.md).

The solution build above creates the compatibility worker. For hardware declaration export and import or standalone WinCCML screen exchange, stage both workers and the CLI from the repository root.

```powershell
.\scripts\Build-Installer.ps1 -IncludeNativeV211 -StageOnly
$stage = (Resolve-Path .\artifacts\installer\stage).Path
$env:OPEN_TIA_PORTAL_VERSION = 'V21.1'
$env:OPEN_TIA_WORKER_V211_EXE = "$stage\worker-v211\OpenTiaToolkit.Worker.V211.exe"
& "$stage\cli\OpenTiaToolkit.CLI.exe" doctor
```

Register that exact native executable before connecting, using the registration command above with `-ExecutablePath $env:OPEN_TIA_WORKER_V211_EXE` and `-PortalVersion 21.1`. Verify the worker path and Openness assembly version `21.1.0.0` in `doctor`. Check [workflow availability](docs/TIA_PORTAL_VERSION_SUPPORT.md#optional-native-v211-worker) in `capabilities`.

## Documentation and support

| Getting started | Engineering and reference |
|---|---|
| [Command index by task](docs/COMMAND_INDEX.md) | [CLI parameters](docs/generated/COMMAND_REFERENCE.md) · [MCP tools](docs/generated/MCP_TOOL_REFERENCE.md) |
| [Setup](docs/SETUP.md) | [PLC/CLI workflows](docs/CLI_USAGE.md) |
| [Agent plugins](docs/INSTALL_AGENT_PLUGINS.md) | [Hardware automation](docs/HARDWARE_AUTOMATION.md) |
| [MCP client configs](docs/mcp-client-configs/README.md) | [Blueprints](docs/BLUEPRINTS.md) |
| [Preview.15 release notes](docs/RELEASE_NOTES_1.0.0-preview.15.md) | [MCP protocol](docs/MCP_PROTOCOL.md) |
| [Release history](CHANGELOG.md) | [AutomationML configuration](docs/AUTOMATIONML.md) |
| [Report a bug](https://github.com/mistik91/OpenTiaToolkit/issues/new/choose) | [Supply chain](docs/SUPPLY_CHAIN.md) |

Report security issues through the private route in [SECURITY.md](SECURITY.md). Avoid sharing proprietary projects, credentials, or Siemens binaries in issue reports.

## License

[MIT License](LICENSE). Siemens and TIA Portal are trademarks of Siemens AG. OpenTiaToolkit is an independent project and is not affiliated with or endorsed by Siemens AG. Siemens software and official manuals are not bundled; install and license TIA separately.
