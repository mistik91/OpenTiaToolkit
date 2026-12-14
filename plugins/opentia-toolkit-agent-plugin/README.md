# OpenTiaToolkit Agent Plugin

This portable Agent Plugins 1.0 package combines 18 OpenTiaToolkit workflow skills with the `opentia` stdio MCP server configuration for compatible agent clients.

Install OpenTiaToolkit and register its packaged workers with Siemens Openness. The preview.13 Windows installer includes the V21 compatibility worker and native V21.1 worker. Run `doctor` to verify the selected release and worker. The launcher checks `OPEN_TIA_MCP_EXE`, then an adjacent or default installation, then Debug or Release output in a source checkout.

## Included

- `plugin.json`: Agent Plugins 1.0 portable manifest.
- `mcp.json`: portable stdio MCP server configuration.
- `scripts/run-opentia-mcp.ps1`: installed-product and development launcher.
- `skills/`: the shared OpenTiaToolkit router and specialized workflow skills.
- `skills/hmi-unified-agent-editing`: Unified HMI screen editing, tag-table creation, and WinCCML export and verified import.

The legacy Codex, Claude Code, Claude Desktop, and OpenCode packages remain as separate sibling directories.
