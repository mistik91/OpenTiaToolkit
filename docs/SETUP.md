# Setup

OpenTiaToolkit runs on Windows. The unsigned [preview.15 installer candidate](RELEASE_NOTES_1.0.0-preview.15.md) includes the V21 compatibility worker and a native V21.1 worker for the documented V21.1 workflows. [Version support](TIA_PORTAL_VERSION_SUPPORT.md) · [Build from source](../README.md#build-from-source)

## Prerequisites

- Windows
- A supported TIA Portal release with Openness enabled and the Siemens engineering licenses and components for your workflow
- .NET Framework 4.8 for the installed CLI, MCP host, and worker
- Membership in the Siemens TIA Openness Windows group (sign out/in after changing it)
- For source builds: the .NET SDK pinned by `global.json`, .NET Framework 4.8 targeting tools, and Git
- Inno Setup 6, only when building the installer

Run `doctor` to check access and API readiness, and validate your licensed workflow on a disposable project. [Portal version and validation](TIA_PORTAL_VERSION_SUPPORT.md)

The build defaults to the V21 Openness reference path.

```text
C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48
```

For V21.1, point `TiaPortalPublicApiPath` at the installation's `PublicAPI\V21\net48` directory. [Build for V21.1](../README.md#build-from-source)

## Installed Product Setup

Check the release version as well as the Portal version. Hardware Declaration Data commands require preview.15 or later. Preview.14 lacks these commands even with TIA Portal V21.1 installed. From the selected release, download the Windows installer and `INSTALLER-SHA256SUMS.txt`, plus `UNSIGNED-NOTICE.txt` for an unsigned preview. Verify the installer hash, then run Setup with the worker registration task selected and approve Windows elevation when requested. [GitHub Releases](https://github.com/mistik91/OpenTiaToolkit/releases) · [Checksum verification](../README.md#install-a-preview)

The installer places OpenTiaToolkit under:

```text
C:\Program Files\OpenTiaToolkit
```

Setup installs isolated `mcp\`, `cli\`, `worker-v21\` and `worker-v211\` directories, plus plugins, skills, schemas, compatibility metadata and docs. Keep **Register the packaged OpenTiaToolkit workers with Siemens Openness** selected to register both executables. The CLI and MCP host do not require allow-list entries.

Setup sets `OPEN_TIA_MCP_EXE`, `OPEN_TIA_WORKER_V21_EXE` and the legacy `OPEN_TIA_WORKER_EXE`. The native worker is discovered in the sibling `worker-v211` directory. For a custom worker path, use `OPEN_TIA_WORKER_V211_EXE`. On V21.1, check `doctor` for the selected worker and Openness API before using native features. [API compatibility](API_COMPATIBILITY.md)

After installation, ask your agent to install or configure the local plugin from the installed folder. See [INSTALL_AGENT_PLUGINS.md](INSTALL_AGENT_PLUGINS.md).

Installer environment changes do not update an already-running shell or agent client; open a new terminal and restart the client when needed. Preview.7 and later also discover the installed sibling worker directly without these variables. Explicit overrides still take precedence: inspect process/user/machine `OPEN_TIA_*` values if startup selects an old development worker. Run `doctor` and confirm its reported worker path. Binary baseline warnings require review and affected-workflow testing; see [API compatibility](API_COMPATIBILITY.md).

## First run

Open a new terminal and check the installed identity before connecting:

```powershell
& "C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe" version
& "C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe" doctor
& "C:\Program Files\OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe"
```

Use one interactive/script session for a connected workflow. Inspect running instances and the exact project before mutations; see the [README example](../README.md#install-a-preview). Begin engineering on a disposable project copy with independent backups. Use `compile-software` for PLC software. Preview.15 includes [`compile-device`](HARDWARE_AUTOMATION.md#device-compilation) for station hardware. Use the TIA UI for HMI checks or when the station compiler is unavailable.

### Select a Portal release

Builds with V21.1 support default to the highest installed V21-line release with the V21 compatibility API. Set `OPEN_TIA_PORTAL_VERSION` to `V21` or `V21.1` in the CLI or MCP host environment to pin a release. In automatic mode, use `list-instances` and `connect-instance` with the PID to select an already-running instance. Disconnect before switching releases and use `doctor` to confirm the selected release and worker path. Review the open, retrieve and save rules before working across releases. [Version selection and project lifecycle](TIA_PORTAL_VERSION_SUPPORT.md#assembly-loading)

## Configure MCP Clients

Ready-to-adapt snippets live in `docs/mcp-client-configs`.

Use the development checkout snippets when running from this repository. Use the installed-product snippets only when an installer or your own deployment has placed the MCP executable at:

```text
C:\Program Files\OpenTiaToolkit\mcp\OpenTiaToolkit.MCP.exe
```

For installed-product setups, the recommended path is to ask your agent to install the local plugin or configure the MCP server from:

```text
C:\Program Files\OpenTiaToolkit\plugins
```

See [INSTALL_AGENT_PLUGINS.md](INSTALL_AGENT_PLUGINS.md) for suggested prompts and manual fallbacks.

The portable Agent Plugins 1.0 package lives in `plugins/opentia-toolkit-agent-plugin`. Compatible clients discover its skills from `skills/` and its stdio MCP definition from `mcp.json`. Its launcher uses `OPEN_TIA_MCP_EXE` when explicitly set, discovers an adjacent installed-product payload for default or custom installer locations, or falls back to this repo's Debug/Release MCP build output. It includes the top-level `opentia-toolkit-workflow` router plus specialized TIA interaction, Multiuser collaboration, HMI editing, Unified discrete-alarm engineering, hardware, PLC, library, trend logging, VCI, and repo development skills.

The portable package requires a supported TIA Portal installation, the MCP and isolated worker binaries, and Siemens Openness registration to run its tools. Clients can still load and inspect the packaged skills when the local product is absent.

The legacy Codex plugin remains in `plugins/opentia-toolkit` as a separate package so its `.codex-plugin` and `.mcp.json` files do not become non-portable files inside the Agent Plugins 1.0 package.

The Claude Code plugin package lives in `plugins/opentia-toolkit-claude-code` and uses the same launcher pattern. It includes the same workflow skills. The repo root also has a local Claude Code marketplace at `.claude-plugin/marketplace.json`.

The Claude Desktop MCPB source package lives in `plugins/opentia-toolkit-claude-desktop`. Claude Desktop MCPB packages expose the MCP server but do not currently bundle skill folders, so keep equivalent project/prompt guidance available when using Claude Desktop. Build a `.mcpb` extension from a local MCP build with:

```powershell
.\scripts\Pack-ClaudeDesktopMcpb.ps1
```

The packer writes `opentia-toolkit.mcpb` and `MCPB-SHA256SUMS.txt` under `artifacts\claude-desktop-mcpb`.

The OpenCode bundle lives in `plugins/opentia-toolkit-opencode`. Copy its contents into an OpenCode project root to get the MCP launcher config, `.opencode` plugin, OpenTiaToolkit workflow skills, and `AGENTS.md` rules. For a development checkout, you can also use `docs/mcp-client-configs/opencode.jsonc` and replace the placeholder path with your local build output.

Generic hardware configuration, including GSD/GSDML instantiation, PROFINET identity/wiring, process-image address assignment, Startdrive telegram edits, and guarded parameter-record changes, is available through both CLI and MCP. See [HARDWARE_AUTOMATION.md](HARDWARE_AUTOMATION.md) before building device-specific workflows.

## Clone And Build (contributors)

```powershell
git clone https://github.com/mistik91/OpenTiaToolkit.git
cd OpenTiaToolkit
dotnet build OpenTiaToolkit.sln
```

Pass `TiaPortalPublicApiPath` for V21.1 or a non-standard installation path.

```powershell
dotnet build OpenTiaToolkit.sln /p:TiaPortalPublicApiPath="D:\Siemens\Portal V21\PublicAPI\V21\net48"
```

## Register A Rebuilt Worker (contributors)

An Openness registration belongs to the selected worker's absolute path, UTC modification time, and SHA-256.

Check the selected worker and request elevation for the registration helper when needed. [Openness registration guide](CLI_TESTING.md#openness-registration)

## Run The Development CLI (contributors)

Interactive mode:

```powershell
.\src\OpenTiaToolkit.CLI\bin\Debug\net48\OpenTiaToolkit.CLI.exe
```

Single command mode:

```powershell
.\src\OpenTiaToolkit.CLI\bin\Debug\net48\OpenTiaToolkit.CLI.exe help
```

Script mode:

```powershell
.\src\OpenTiaToolkit.CLI\bin\Debug\net48\OpenTiaToolkit.CLI.exe --script .\inspect-project.commands.txt
```

## Build The Installer (contributors)

Pass `-IncludeNativeV211` to bundle the optional native worker for standalone WinCCML screen exchange. The build uses the installed `PublicAPI\V21.1\net48` SDK. The Siemens Openness registration task includes the native executable when the installer bundles it. [WinCCML screen exchange setup](WINCCML_SCREEN_EXCHANGE.md#select-the-native-worker)

Install Inno Setup for the current Windows user with:

```powershell
winget install --id JRSoftware.InnoSetup --exact --scope user
```

For local development or release packaging, build the installer from the repo root:

```powershell
.\scripts\Build-Installer.ps1
```

That command produces an unsigned installer when no signing certificate is configured. Unsigned builds are permitted only for an explicitly labeled preview and include `UNSIGNED-NOTICE.txt`. Stable release builds require a certificate in the Windows certificate store:

```powershell
$env:OPEN_TIA_SIGNING_CERT_THUMBPRINT = "<certificate-thumbprint>"
.\scripts\Build-Installer.ps1 -RequireSigning
```

To validate the payload without compiling an installer, stage the product layout:

```powershell
.\scripts\Build-Installer.ps1 -StageOnly
```

## Run Tests

Fast tests do not require a live TIA Portal session:

```powershell
dotnet test .\tests\OpenTiaToolkit.Tests\OpenTiaToolkit.Tests.csproj --filter "TestCategory!=Integration"
```

Live integration tests require TIA Portal V21, Openness allow-list registration, and a test project:

```powershell
$env:OPEN_TIA_TEST_PROJECT_PATH = "D:\Siemens\V21\MCP_TEST_V21\MCP_TEST_V21.ap21"
$env:OPEN_TIA_TEST_EXPORT_PATH = "D:\Siemens\V21\MCP_TEST_V21\Exports"
$env:OPEN_TIA_TEST_OUTPUT_PATH = "D:\Siemens\V21\MCP_TEST_OUTPUT"
dotnet test .\tests\OpenTiaToolkit.Tests\OpenTiaToolkit.Tests.csproj --filter "TestCategory=Integration"
```

Unified HMI validation can use a separate project:

```powershell
$env:OPEN_TIA_TEST_HMI_PROJECT_PATH = "D:\Siemens\V21\HmiTest\HmiTest.ap21"
$env:OPEN_TIA_TEST_UNIFIED_HMI_NAME = "HMI_1"
```

## Troubleshooting

If build cannot find Siemens assemblies, confirm the PublicAPI path exists or pass `/p:TiaPortalPublicApiPath=...`.

If TIA rejects access, refresh the Openness allow-list entry for the exact rebuilt `OpenTiaToolkit.Worker.V21.exe`.

If an MCP client cannot start the server, run the MCP executable directly from PowerShell first and verify the path in the client config. After rebuilding or changing which Debug/Release executable is used, restart the MCP client so it launches the newly registered binary.

## Archive and file-access policy

MCP path parameters default to Documents, Desktop and `%TEMP%\OpenTiaToolkit`. Existing input files are capped at 16 MiB. `OPEN_TIA_MCP_ALLOWED_ROOTS` accepts semicolon-separated roots and `OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES` accepts a positive byte limit. The VCI object commands also apply these checks to paths resolved from existing Portal workspaces. Use an explicit, narrowly scoped client configuration if a reviewed workflow needs another root or limit. [VCI object file policy](VCI_OBJECT_WORKFLOW.md#configure-mcp-file-access)

For a large test archive, the owner can retrieve it through normal TIA UI into a new disposable folder under a permitted root, close it, then open that copy through a newly owned toolkit session. Verify its exact path and ownership before edits. Keep the original/archive unchanged. Device-creation previews require a saved standalone snapshot without unsaved changes and never save or close the selected project automatically.

## Upgrade, recovery and uninstall

Use one enabled OpenTia integration per client. An upgrade can stop the installed MCP/worker while the client retains a closed transport; restart the client normally and verify an actual doctor call and selected worker path. Missing desktop wrappers can coexist with complete backend discovery and are not guaranteed to be repaired by another restart.

If an operation loses its session, inspect its returned result, reset explicitly and reselect/reopen the intended instance/project before further writes. Obtain fresh state; do not blindly replay a timed-out mutation. Closing a project/portal through the API can leave a GUI root alive. Close remaining windows normally and avoid process-name-wide termination.

Uninstall can retain exact-worker Siemens entries and client-managed configuration/cache. Complete immediate product-root removal was not observed in one first-use lifecycle test. Stop using the installed integration before uninstalling; review remaining product files and client entries individually without deleting shared Siemens registrations or development installations. See [the qualification record](PREVIEW8_ACCEPTANCE.md) for the exact observations.

The accepted installer includes a pre-acceptance documentation snapshot. Current repository guidance and release `VALIDATION_PREVIEW8.md` supplement it; documentation follow-ups do not silently replace accepted installer or plugin bytes.
