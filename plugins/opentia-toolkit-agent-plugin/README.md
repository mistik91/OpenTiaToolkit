# OpenTiaToolkit Agent Plugin

This portable Agent Plugins 1.0 package combines 18 OpenTiaToolkit workflow skills with the `opentia` stdio MCP server configuration for compatible agent clients.

Install OpenTiaToolkit and register its isolated V21 worker with Siemens Openness before using MCP tools. Preview.11 supports TIA Portal V21 and scoped V21.1 workflows. Run `doctor` to confirm the selected release and `get-vci-object-capabilities` before exporting or connecting a VCI package. The MCP launcher uses an explicit `OPEN_TIA_MCP_EXE`, discovers an adjacent or default installed-product payload, or falls back to Debug/Release output in a source checkout.

## Included

- `plugin.json`: Agent Plugins 1.0 portable manifest.
- `mcp.json`: portable stdio MCP server configuration.
- `scripts/run-opentia-mcp.ps1`: installed-product and development launcher.
- `skills/`: the shared OpenTiaToolkit router and specialized workflow skills.
- `skills/hmi-unified-agent-editing`: Unified HMI screen editing, tag-table creation, and WinCCML export and verified import.

The legacy Codex, Claude Code, Claude Desktop, and OpenCode packages remain as separate sibling directories.
