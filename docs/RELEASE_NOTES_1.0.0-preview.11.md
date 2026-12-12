# OpenTiaToolkit 1.0.0-preview.11

Unsigned preview released on 3 December 2026 for **TIA Portal V21 and scoped V21.1 workflows**. The V21 compatibility worker runs on both releases. A package built with the optional native V21.1 worker also supports the release-gated workflows listed below. The [preview.11 installer](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.11) includes both workers. [Build for V21.1](../README.md#build-from-source) · [GitHub Releases](https://github.com/mistik91/OpenTiaToolkit/releases)

## Changes since preview.10

- **Portal selection.** The toolkit defaults to the highest installed V21-line release with the V21 Openness API. Choose a running instance by PID or pin the host with `OPEN_TIA_PORTAL_VERSION`. [Version selection](TIA_PORTAL_VERSION_SUPPORT.md#assembly-loading)
- **Project lifecycle.** Open and retrieve V21-line projects without migration by default. Recognized earlier formats use the Siemens upgrade path by default. An ordinary save that would raise the minimum project version is rejected. Save As can create a newer-format copy. [Version and save rules](TIA_PORTAL_VERSION_SUPPORT.md#assembly-loading)
- **VCI packages on V21.1.** Export Unified screens, Unified tag tables, Unified library UDTs, Named Value Types and PLC user alarm text lists. Connect matching Unified screen and library UDT packages, preview and apply supported inbound changes, and refresh an existing Unified screen package from TIA. Library UDT imports create an `InWork` revision. [VCI capability matrix](VCI_OBJECT_WORKFLOW.md#choose-the-operation)
- **HMI agent workflows.** Use JSON patches for targeted edits directly in TIA. For screens maintained in Git, use the Siemens WinCCML package and keep its text, font and JavaScript companions together. The guide walks through preview, verification and reversal. [WinCCML editing guide](../skills/hmi-unified-agent-editing/references/winccml-screens.md)
- **Native V21.1 workflows.** Exchange standalone Unified screens as WinCCML, validate projects and PLC tags, work with Unified master copies and recipes, and transfer PLC user alarm text lists and library translations. Check `capabilities` in the target session. [Screen exchange](WINCCML_SCREEN_EXCHANGE.md) · [Project and tag validation](PROJECT_AND_PLC_TAG_VALIDATION.md) · [Master copies and recipes](UNIFIED_MASTER_COPIES_AND_RECIPES.md) · [Portable texts](PORTABLE_ALARM_AND_LIBRARY_TEXTS.md)
- **Verification and recovery.** VCI object sync binds apply to the reviewed preview and verifies independent readback. MCP applies its file policy to resolved package paths. Unified alarm apply verifies the requested alarms after commit. If MCP times out, it reports the last confirmed transaction status and marks readback as unconfirmed. [VCI file policy](VCI_OBJECT_WORKFLOW.md#configure-mcp-file-access)

## Compatibility

| Portal release | Release scope |
| --- | --- |
| V21 | Supported V21-line baseline. Existing CLI and MCP workflows remain available. Capability discovery reports the release requirement for the new VCI object operations. |
| V21.1 | Scoped validation of routing, project lifecycle and VCI workflows through the V21 compatibility worker. The optional native worker adds the release-gated workflows above. Check `doctor` for `portalRelease`, worker path and assembly version. |

CLI and MCP expose the same 211 commands, with three additional MCP session-management tools. The new VCI object operations check the selected Portal release at runtime. Native Hardware Declaration Data (HWL) exchange is a separate follow-up. The preview includes the existing AutomationML workflows for supported hardware exchange. [Command reference](generated/COMMAND_REFERENCE.md) · [MCP reference](generated/MCP_TOOL_REFERENCE.md) · [AutomationML workflow](AUTOMATIONML.md)

## Validation and limits

Source validation covered CLI/MCP parity, API checks and release gating on V21 and V21.1. On disposable V21.1 projects, VCI tests exercised verified export, connection, sync and rollback. A scripted Unified screen passed width, translation and JavaScript comment edits and their reversals with independent TIA readback. Earlier preview results apply to their original artifacts. [V21.1 compatibility validation](TIA_PORTAL_VERSION_SUPPORT.md#v211-compatibility-validation)

The staged preview.11 payload passed live checks on V21 and V21.1, including a reversible VCI screen edit. No clean-machine installation, upgrade or independent-machine acceptance was recorded for these binaries. See the [published validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.11/VALIDATION_PREVIEW11.md) for the exact scope.
