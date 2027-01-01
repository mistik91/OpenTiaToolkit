# MCP Protocol Support

OpenTiaToolkit's vendor-free MCP host uses the stable `ModelContextProtocol` and `ModelContextProtocol.Core` 2.0.0 packages. It targets .NET Framework 4.8, communicates over newline-delimited JSON-RPC on stdio, and starts the existing isolated TIA Portal V21 worker through the same typed IPC contracts used by the CLI.

The implementation follows the official [MCP `2026-07-28` specification](https://modelcontextprotocol.io/specification/2026-07-28) and the [C# SDK 2.0.0 release](https://github.com/modelcontextprotocol/csharp-sdk/releases/tag/v2.0.0).

## Compatibility Matrix

| Client revision | Handshake and request model | OpenTiaToolkit behavior |
|---|---|---|
| `2026-07-28` | `server/discover`; every request carries protocol version, client identity, and client capabilities in `_meta` | Supported. Discovery, cache hints, and `resultType: "complete"` are emitted by the stable SDK. |
| `2025-11-25` | `initialize` / `notifications/initialized` | Supported and exercised by the raw stdio compatibility smoke. Modern-only result decoration is omitted. |
| `2025-06-18` | `initialize` / `notifications/initialized` | Supported by the stable SDK's downlevel negotiation. |
| `2025-03-26` | `initialize` / `notifications/initialized` | Supported by the stable SDK's downlevel negotiation. |
| `2024-11-05` | `initialize` / `notifications/initialized` | Supported by the stable SDK's downlevel negotiation. |

OpenTiaToolkit does not add a REST or HTTP endpoint. Stdout is reserved for protocol messages; diagnostics are written only to stderr. Closing stdin is the normal graceful-shutdown signal and also disposes the isolated worker.

## Advertised Capabilities

The [command index by task](COMMAND_INDEX.md) groups the shared engineering commands by workflow and lists the three [MCP session tools](generated/MCP_TOOL_REFERENCE.md#infrastructure-tools) separately. For client setup, see the [configuration examples](mcp-client-configs/README.md).

The server advertises MCP tools. The runtime command catalog is projected to MCP without a manually maintained expected total, then the three infrastructure tools `operation-status`, `cancel-operation`, and `reset-session` are added. Startup validation rejects duplicate, non-kebab-case, or infrastructure-colliding runtime names. `tools/list` is deterministic and preserves parameter names, required fields, JSON types, array item types, defaults, and `additionalProperties: false`.

Prompts, resources, sampling, elicitation, Tasks, Apps, and HTTP transports are not advertised or implemented. Tasks and Apps were evaluated as optional extensions: neither is required for the current local, serialized command surface, and advertising them without a real lifecycle or UI contract would be misleading.

## Tool Results and Errors

Successful and failed command outcomes both use MCP tool results:

- `structuredContent` contains `success`, `message`, typed `error`, `data`, and `correlationId`.
- A JSON text content block is included as a fallback for clients that do not consume structured content.
- Business, validation, policy, timeout, cancellation, and worker errors set `isError: true` while preserving the typed OpenTiaToolkit error code.
- Unknown or blank tool names are JSON-RPC Invalid Params (`-32602`), not tool-execution results.
- Worker results larger than 512 KiB spill to a UTF-8 JSON artifact under `%TEMP%\OpenTiaToolkit\CommandArtifacts`; the inline data becomes typed artifact metadata.

Calls into the TIA worker remain serialized. Concurrent domain calls return a typed conflict. For `list-hmi-tags`, request a progress token in `_meta.progressToken` to receive `notifications/progress`. The progress value counts inspected tags. The message includes matches. During the scan, `operation-status` also exposes `data.TagProgress.Scanned` and `data.TagProgress.Matched`. There is no pre-scan to count the tree.

For `list-hmi-tags`, `cancel-operation` requests a cooperative stop. Wait for the active call to return before issuing another domain command. The worker checks with the host at the start, about every half second between tag reads, and before publishing the scan. A single Siemens call can delay cancellation. A stopped scan returns `Cancelled`, leaves the output file untouched and preserves the session. A late cancellation after the final checkpoint can race with normal completion. A configured timeout allows the session reset grace period for a cooperative stop and returns `TimedOut` on cancellation. If the worker remains stuck it is replaced.

For a direct `import-hardware-declaration` or `import-and-provision-plc` call, cancellation and configured timeouts request a cooperative stop and wait for the worker result. Apply checks before the transaction, before verification and before commit. A synchronous Siemens call can delay the result beyond the timeout. A late cancellation can race with commit. Check `transactionStatus` and `rollbackVerified` before retrying. Treat a lost session or missing result as unknown. See [hardware declaration import](HARDWARE_AUTOMATION.md#hardware-declaration-import).

For other commands, cancellation and configured timeouts terminate and replace the active worker. `reset-session` requests cancellation and waits for the configured grace period. It replaces the worker only after the active call quiesces. Otherwise it returns a conflict and leaves the worker and TIA attachment intact.

For `apply-unified-discrete-alarms`, `operation-status` includes `data.TransactionStatus` while the operation is active. The worker reports completion of the TIA transaction before it starts readback. A `TimedOut` result for this tool includes `data.transactionStatus` (`committed`, `rolled-back`, or `unknown`) and `data.readbackStatus` (`unconfirmed`). A confirmed commit describes a change to the open engineering project. Saving the project is a separate operation. After a timeout with a confirmed commit or unknown outcome, inspect the current project state before retrying.

For Unified HMI tag tables, `export-hmi-tags` reports the file actually written and its WinCCML compatibility. `import-hmi-tags` reports command success only after the transaction verifies every requested tag. A false-success Siemens import with an unresolved PLC binding produces a failed tool result. Use the [WinCCML workflow and file policy guidance](CLI_USAGE.md#unified-hmi-tag-tables-and-winccml).

For native V21.1 project and PLC tag validation, MCP `success` reports whether the check completed. Inspect `data.verdict` for project integrity and `data.summary.verdict` for PLC tags, including when a tag report is written to a JSON artifact. [Project and PLC tag validation](PROJECT_AND_PLC_TAG_VALIDATION.md)

## Validation

Build the Release hosts, then exercise the exact binaries:

```powershell
dotnet build .\src\OpenTiaToolkit.MCP\OpenTiaToolkit.MCP.csproj -c Release
dotnet build .\src\OpenTiaToolkit.CLI\OpenTiaToolkit.CLI.csproj -c Release
dotnet build .\src\OpenTiaToolkit.Worker.V21\OpenTiaToolkit.Worker.V21.csproj -c Release

.\scripts\Test-McpStdio.ps1 `
  -ExecutablePath .\src\OpenTiaToolkit.MCP\bin\Release\net48\OpenTiaToolkit.MCP.exe `
  -CommandCatalogExecutablePath .\src\OpenTiaToolkit.CLI\bin\Release\net48\OpenTiaToolkit.CLI.exe `
  -WorkerExecutablePath .\src\OpenTiaToolkit.Worker.V21\bin\Release\net48\OpenTiaToolkit.Worker.V21.exe
```

The smoke verifies stable 2.0.0 SDK assembly metadata, modern discovery, a downlevel initialize session, complete catalog and schema parity with the exact worker, structured and text results, protocol errors, policy denial, stderr separation, graceful shutdown, and absence of orphan workers. Installer and MCPB packaging run the same smoke against their staged payloads.

For an explicitly authorized live read-only campaign, use `scripts\Test-McpLiveReadOnly.ps1` with the exact Release MCP, CLI, worker, and selected TIA instance. It stays on modern `2026-07-28`, derives identifiers only from prior discovery results, writes a per-tool JSON coverage matrix, checks safe negative cases, and proves stable project identity and `tools/list` across reset/reconnect. Representative exports and large-result artifacts stay under `%TEMP%\OpenTiaToolkit` for evidence and are governed by `OPEN_TIA_ARTIFACT_RETENTION_DAYS` (default 7 days).

The official [`@modelcontextprotocol/conformance`](https://github.com/modelcontextprotocol/conformance) server runner was also evaluated. As of 2026-07-30, stable 0.1.16 has no `2026-07-28` scenarios; 0.2.0-alpha.10 includes those scenarios but its server command accepts only `--url <url>`. It cannot launch or attach to a stdio server binary, and OpenTiaToolkit deliberately exposes no HTTP endpoint. The official runner is therefore transport-inapplicable rather than silently bypassed; the raw stdio harness above covers the produced executable directly without adding a test-only production transport.
