# OpenTiaToolkit MCP Client Configs

This folder contains ready-to-adapt MCP client configuration snippets for the OpenTiaToolkit MCP server.

There are two config families:

- Development checkout snippets point at a built executable inside this repository.
- Product-install snippets point at the stable installed executable:

```text
C:\Program Files\OpenTiaToolkit\mcp\OpenTiaToolkit.MCP.exe
```

For end users, setup registers the isolated `worker-v21\OpenTiaToolkit.Worker.V21.exe` with Siemens Openness. The stable MCP executable is vendor-free. Developers refresh the allow-list only after rebuilding or signing the worker because entries are tied to its hash and path.

The Windows installer also copies all plugin packages and canonical skills under:

```text
C:\Program Files\OpenTiaToolkit\plugins
C:\Program Files\OpenTiaToolkit\skills
```

After installation, users can ask their agent to install or configure OpenTiaToolkit from that local plugin folder. See [`../INSTALL_AGENT_PLUGINS.md`](../INSTALL_AGENT_PLUGINS.md) for suggested prompts.

The MCP executable is produced by the `OpenTiaToolkit.MCP` project:

```text
<OpenTiaToolkitRoot>\src\OpenTiaToolkit.MCP\bin\Debug\net48\OpenTiaToolkit.MCP.exe
```

If you switch to a Release build, replace `Debug` with `Release` in the snippets.

## Portal Release Selection

Builds with V21.1 support default to the highest installed V21-line release with the V21 compatibility API. Add `OPEN_TIA_PORTAL_VERSION` with the value `V21` or `V21.1` to the MCP server environment to pin a release. Restart the MCP host after changing its environment and check `doctor` in the client. The shared tool catalog stays stable while newer VCI operations check the Portal release at runtime. [Version support](../TIA_PORTAL_VERSION_SUPPORT.md#assembly-loading)

## Protocol Compatibility

OpenTiaToolkit uses `ModelContextProtocol` 2.0.0 and newline-delimited JSON-RPC over stdio. Modern MCP `2026-07-28` clients use `server/discover` and the required protocol, client-info, and client-capabilities request metadata. Initialize-based clients remain supported for the `2025-11-25`, `2025-06-18`, `2025-03-26`, and `2024-11-05` revisions provided by the stable SDK.

The server advertises tools only. It does not advertise prompts, resources, Tasks, Apps, sampling, elicitation, or HTTP transports. Tasks and Apps are optional MCP extensions and are not required for OpenTiaToolkit's local, serialized TIA Portal command model. See [`../MCP_PROTOCOL.md`](../MCP_PROTOCOL.md) for the wire-level behavior and validation commands.

## Files

### Development Checkout

- `codex.config.toml`: OpenAI Codex `config.toml` server block.
- `opencode.jsonc`: OpenCode project or user `opencode.json` MCP server block.
- `claude-code-add.ps1`: Claude Code CLI registration command for PowerShell.
- `claude-code.mcp.json`: Claude Code project `.mcp.json` snippet.
- `antigravity.mcp_config.json`: Google Antigravity raw MCP config snippet.
- `vscode.mcp.json`: VS Code / GitHub Copilot workspace `.vscode/mcp.json` snippet.
- `vscode-user-settings.json`: VS Code user settings snippet.

### Product Install

- `codex.installed.config.toml`: OpenAI Codex `config.toml` server block for the installed product.
- `opencode.installed.jsonc`: OpenCode project or user `opencode.json` MCP server block for the installed product.
- `claude-desktop.installed.json`: Claude Desktop config snippet.
- `claude-code-installed-add.ps1`: Claude Code CLI registration command for PowerShell.
- `claude-code.installed.mcp.json`: Claude Code project `.mcp.json` snippet.
- `antigravity.installed.mcp_config.json`: Google Antigravity raw MCP config snippet.
- `vscode.installed.mcp.json`: VS Code / GitHub Copilot workspace `.vscode/mcp.json` snippet.
- `vscode-user-settings.installed.json`: VS Code user settings snippet.

These snippets are manual fallbacks for clients or environments where installing the local plugin package is not preferred.

## Portable Agent Plugins 1.0 Package

The repo includes a portable Agent Plugins 1.0 package at [`plugins/opentia-toolkit-agent-plugin`](../../plugins/opentia-toolkit-agent-plugin). It is loadable by compatible ChatGPT/Codex, Cursor, GitHub Copilot, Kiro, VS Code, and other Agent Plugins clients. It bundles:

- the `opentia` MCP server configuration through `scripts/run-opentia-mcp.ps1`
- the `opentia-toolkit-workflow` router skill and specialized workflow skills
- the `basic-tia-interaction` skill for TIA Portal instance/project selection
- the `hmi-unified-agent-editing` skill and references
- a helper script for manually registering the installed V21 worker during development or manual installs

The root `plugin.json` and `mcp.json` follow the Agent Plugins 1.0 contract. The launcher uses `OPEN_TIA_MCP_EXE` when explicitly set; otherwise it discovers an adjacent installer payload, the default installed product, or this repo's Debug/Release MCP build output.

The plugin is an integration package, not the Windows product payload. Install OpenTiaToolkit and register its packaged workers before using MCP tools. If the product is absent, the skills remain available but starting the `opentia` MCP server reports an installation-focused error.

The older Codex-format package remains at [`plugins/opentia-toolkit`](../../plugins/opentia-toolkit), with its marketplace entry at [`../../.agents/plugins/marketplace.json`](../../.agents/plugins/marketplace.json).

## Claude Code Plugin

The repo includes a Claude Code plugin package at [`plugins/opentia-toolkit-claude-code`](../../plugins/opentia-toolkit-claude-code). It bundles:

- the `opentia` MCP server configuration through `scripts/run-opentia-mcp.ps1`
- the `opentia-toolkit-workflow` router skill and specialized workflow skills under `skills/`
- the `basic-tia-interaction` skill and references under `skills/`
- the `hmi-unified-agent-editing` skill and references under `skills/`

The launcher uses `OPEN_TIA_MCP_EXE` when set; otherwise it searches upward for this repo and runs the Debug or Release MCP build output.

The local Claude Code marketplace entry lives at [`../../.claude-plugin/marketplace.json`](../../.claude-plugin/marketplace.json). From the repo root, add and install it in Claude Code with:

```text
/plugin marketplace add .
/plugin install opentia-toolkit@opentia-toolkit-local
```

For development, you can also launch Claude Code with:

```powershell
claude --plugin-dir .\plugins\opentia-toolkit-claude-code
```

Claude Code does not load a plugin-root `CLAUDE.md` as project context. Plugin-specific operational guidance should live in skills, agents, hooks, or MCP configuration.

## Claude Desktop MCPB Package

The repo includes Claude Desktop MCPB source at [`plugins/opentia-toolkit-claude-desktop`](../../plugins/opentia-toolkit-claude-desktop). MCPB packages are installable Claude Desktop extensions that bundle a local MCP server and `manifest.json`.

Claude Desktop MCPB does not currently bundle Codex/Claude Code/OpenCode-style skill folders. For equivalent behavior, keep project or prompt guidance available that tells the agent to discover TIA instances first, verify the open project after connecting, and select the instance matching a specified project automatically.

Because build outputs are not committed, generate the `.mcpb` package from a local build:

```powershell
.\scripts\Pack-ClaudeDesktopMcpb.ps1
```

Install the MCPB CLI first if needed:

```powershell
npm install -g @anthropic-ai/mcpb
```

The pack script stages the MCP executable under `artifacts\claude-desktop-mcpb\opentia-toolkit`, verifies the stable SDK assemblies and modern/downlevel stdio behavior against the staged server and worker, validates the manifest with `mcpb` or `npx -y @anthropic-ai/mcpb`, and writes `artifacts\claude-desktop-mcpb\opentia-toolkit.mcpb` plus `MCPB-SHA256SUMS.txt`.

## OpenCode Plugin Bundle

The repo also includes a copyable OpenCode bundle at [`plugins/opentia-toolkit-opencode`](../../plugins/opentia-toolkit-opencode). It bundles:

- the `opentia` MCP server configuration through `.opencode/plugins/run-opentia-mcp.ps1`
- an `AGENTS.md` rule file with the required TIA Portal connection and project-discovery sequence
- a local `.opencode/plugins/opentia-toolkit.js` plugin that sets the default OpenTiaToolkit shell log level
- the `opentia-toolkit-workflow` router skill and specialized workflow skills under `.opencode/skills`
- the `basic-tia-interaction` skill and references under `.opencode/skills`
- the `hmi-unified-agent-editing` skill and references under `.opencode/skills`

OpenCode uses `opencode.json` for project or user config, `.opencode/plugins/` for local plugins, and `.opencode/skills/<name>/SKILL.md` for reusable skills. The launcher uses `OPEN_TIA_MCP_EXE` when set; otherwise it searches upward for this repo and runs the Debug or Release MCP build output. You can also use `opencode.jsonc` from this folder for development checkouts, or `opencode.installed.jsonc` for installed-product paths.

The supplied OpenCode configurations use a 600-second MCP timeout because some TIA Portal Openness reads on real projects can take longer than one minute, especially broad HMI tag enumeration.

## Generic Hardware Tools

The MCP server also exposes vendor-neutral hardware tools for catalog discovery, hierarchical targets, module plugging, PROFINET identity/network attachment, process-image assignment, Startdrive telegram edits, and transactional GSD/GSDML parameter operations. The generic interface and dry-run safety guidance are documented in [`../HARDWARE_AUTOMATION.md`](../HARDWARE_AUTOMATION.md).

Device-specific workflows should keep their catalog identifiers and parameter-byte encodings in skills or project instructions while invoking the generic MCP operations. Packaged agents should use `hardware-configuration-workflow` for the generic discovery, dry-run, apply, and verification loop.

## MCP-Only Client Snippets

The Antigravity snippets and manual VS Code snippets in this folder configure only the `opentia` MCP server. Prefer the portable Agent Plugins package in VS Code and other conforming clients so the reusable workflow skills are installed together with MCP. Use these snippets when plugin installation is unavailable or an MCP-only configuration is desired.

## Required TIA Portal Sequence

Agents should use the `opentia-toolkit-workflow` skill for fresh or ambiguous OpenTiaToolkit requests, then `basic-tia-interaction` for a fresh live MCP session. When the user says an instance or project is already open, start with `list-instances`; if one instance exists, use `connect-instance`, then verify the project with `list-projects` or `get-project-info`. If multiple instances exist, probe each instance and choose the one matching the specified project, or ask if no project was specified.

When opening a project from scratch, the important sequence is:

```text
connect-portal
list-projects or get-project-info
open-project only if discovery proves no project is open or the user requested a different project
open-unified-hmi
```

Calling `open-project` before `connect-portal` can fail because the MCP server has not attached to TIA Portal yet. Do not report "no project open" from a connect response alone; verify the project after connecting. When multiple TIA instances are running, probe each instance and choose the one whose open project matches the prompt, or ask the user if no project was specified and multiple instances are plausible.

## Siemens Openness Allow-List

Siemens Openness allow-list entries are hash-based and path-based. For shipped product builds, registration should happen once for the installed worker path. After rebuilding or signing the worker during development, refresh the registry entry for the exact worker `.exe` the hosts will launch:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Register-OpennessAllowList.ps1 -ExecutablePath .\src\OpenTiaToolkit.Worker.V21\bin\Debug\net48\OpenTiaToolkit.Worker.V21.exe
```

The CLI and MCP executables are vendor-free and must not be registered with Siemens Openness.

## Notes For Windows Paths

- JSON configs need escaped backslashes, for example `E:\\Path\\To\\OpenTiaToolkit\\...`.
- TOML configs can use single-quoted Windows paths, for example `'E:\Path\To\OpenTiaToolkit\...'`.
- OpenCode local MCP configs use a `command` array and `environment` object inside an `mcp.<server-name>` entry.
- Keep `OPEN_TIA_MCP_LOG_LEVEL` at `Error` unless you are debugging startup or tool execution.
- `OPEN_TIA_MCP_TOOL_TIMEOUT_SECONDS` sets a positive timeout in seconds. A timed-out `list-hmi-tags` scan gets a grace period to stop cooperatively. For direct `import-hardware-declaration` and `import-and-provision-plc` calls, the timeout requests cancellation and waits for the transaction outcome, which may take longer than the configured timeout. Other timeouts and scans that outlast the grace period trigger worker replacement.
- `OPEN_TIA_MCP_RESET_GRACE_SECONDS` controls how long `reset-session` waits after requesting cooperative cancellation (default 5 seconds). If the active call does not quiesce, reset fails closed and leaves that worker and TIA attachment intact.
- `OPEN_TIA_MCP_ALLOWED_ROOTS` is a semicolon-separated allow-list for MCP path parameters and paths resolved by VCI object commands. It defaults to Documents, Desktop, and `%TEMP%\OpenTiaToolkit`.
- `OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES` caps each existing input file at 16 MiB by default, including files read through VCI object mappings.
- `OPEN_TIA_MCP_ALLOW_FILE_OVERWRITE` defaults to `false`. Enable it for an intentional overwrite of an explicit output path or a reviewed VCI screen refresh. [VCI object file policy](../VCI_OBJECT_WORKFLOW.md#configure-mcp-file-access)
- For [PLC provisioning](../HARDWARE_AUTOMATION.md#import-and-provision-a-new-plc), use the worker account’s Windows Credential Manager and pass only the public pair GUID. Keep both passwords out of client configuration and tool arguments.
- `operation-status` reports the active operation, including tag scan counts. `cancel-operation` requests a cooperative stop for `list-hmi-tags`, `import-hardware-declaration` and `import-and-provision-plc`. It replaces the worker for other active commands. `reset-session` waits for the active operation to stop before replacing the worker.
- PLC batch tag commands (`modify-tags`, `find-replace-tags`, `find-replace-db-members`, and `find-replace-udt-members`) report per-operation or per-item progress and honor cooperative cancellation between items and before TIA write calls.
- `OPEN_TIA_ARTIFACT_RETENTION_DAYS` controls best-effort cleanup for temporary command artifacts written under `%TEMP%\OpenTiaToolkit\CommandArtifacts`; the default is 7 days.
- Do not enable parallel MCP tool calls for this server. TIA Portal sessions are stateful and should be driven serially.
