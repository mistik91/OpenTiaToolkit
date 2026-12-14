# OpenTiaToolkit 1.0.0-preview.13

**Unsigned Windows preview for TIA Portal V21 and documented V21.1 workflows.** The CLI and MCP share 211 commands. MCP adds three session tools.

## Unified HMI screen JSON Apply

`apply-hmi-screen-json-patch` and `apply-hmi-screen-json-edit` run one preflight per default Apply. Preview.12 ran two. An explicit review is a separate rollback-only dry-run.

| Workflow | Preflight transactions |
| --- | ---: |
| Apply with defaults | 1 |
| Review, then Apply with defaults | 2 |
| Review, then explicitly skip the Apply preflight | 1 |
| Direct Apply with an explicit bypass | 0 |

An authorized Apply uses `dry-run=false` and `confirm=true`. If you explicitly want to skip its preflight, pass `require-clean-preflight=false` with a fresh matching `base-hash` from the same filtered target. When applying a reviewed change, keep the same target, filters, and edit. A rejected base hash calls for a fresh read and a renewed review if one was requested. The write still checks warnings and properties in a transaction, and targeted backups are enabled by default. [CLI options](CLI_USAGE.md#apply-hmi-screen-json-edit) · [Screen editing skill](../skills/hmi-unified-agent-editing/SKILL.md#targeted-screen-json-workflow)

## Look up known Unified tags by engineering path

In a connected session, pass the tag or member path as `root-path` with `max-depth=0`. Use the engineering name alone for a top-level tag. Check a missed path before widening discovery. The bundled HMI skill now follows this workflow. [Tag lookup options](CLI_USAGE.md#list-hmi-tags) · [Benchmark](https://github.com/mistik91/OpenTiaToolkit/blob/v1.0.0-preview.13/benchmarks/reports/ott-42-exact-tag-lookup-20261213.md)

## Install or upgrade

1. Download `OpenTiaToolkit-1.0.0-preview.13-Setup.exe`, `INSTALLER-SHA256SUMS.txt`, and `UNSIGNED-NOTICE.txt` from the same release. Verify the installer checksum before running it. Windows may show an unknown-publisher warning. [Release assets](https://github.com/mistik91/OpenTiaToolkit/releases/tag/v1.0.0-preview.13) · [Checksum instructions](../README.md#install-a-preview)
2. Finish active Toolkit sessions, run Setup, and keep worker registration selected. The Windows installer includes the CLI, MCP host, skills, V21 compatibility worker, and native V21.1 worker. The portable agent plugin uses the installed host. The Claude Desktop MCPB bundles the V21 compatibility worker.
3. Refresh any separately copied client skills from the same installation. Start a new client session and run `version` and `doctor` to check the product version, Portal release, and worker path. Review explicit executable overrides if the client selects an older build. [Setup](SETUP.md) · [Agent clients](INSTALL_AGENT_PLUGINS.md) · [Version support](TIA_PORTAL_VERSION_SUPPORT.md)

Use backups and disposable projects for initial writes. The validation record lists the exact source commit, worker profiles, and acceptance scope. [Validation record](https://github.com/mistik91/OpenTiaToolkit/releases/download/v1.0.0-preview.13/VALIDATION_PREVIEW13.md)
