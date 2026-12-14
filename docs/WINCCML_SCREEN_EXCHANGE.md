# Standalone WinCCML screen exchange

Use native WinCCML to transfer one WinCC Unified screen between projects or keep a portable copy of its Siemens source files. Each package includes the primary `.screen.hmi.yml` and any generated text, font, and JavaScript companions. Keep those files together. A compatible SimaticSD screen package exported through VCI can also serve as input. Import creates a new screen using the name in the YAML.

## Select the native worker

This workflow requires TIA Portal V21.1 and the native V21.1 worker. Run `doctor` and check `portalRelease` and `opennessAssemblyVersion`. For this workflow the values are `21.1` and `21.1.0.0`. The `winccmlScreenExchange` section of `capabilities` reports availability for the selected worker.

The [preview.13 Windows installer](RELEASE_NOTES_1.0.0-preview.13.md) includes the native worker. For a source build, use `Build-Installer.ps1 -IncludeNativeV211` or stage the same layout for local testing from the repository root.

```powershell
.\scripts\Build-Installer.ps1 -IncludeNativeV211 -StageOnly
```

The staged `cli` and `mcp` executables select the native worker for an installed V21.1 release with the native WinCC Unified API. For a development layout, set `OPEN_TIA_WORKER_V211_EXE` to the exact native executable. Register the rebuilt `OpenTiaToolkit.Worker.V211.exe` for Portal `21.1` as part of Openness setup. [Worker and version support](TIA_PORTAL_VERSION_SUPPORT.md) · [Setup](SETUP.md)

## Export a screen

Use one connected CLI session or the corresponding MCP tools. Verify the source project, HMI software name, and full screen path.

```text
export-hmi-screen-winccml --hmi-name="HMI_1" --screen-path="Line/Overview" --output-path="C:\Engineering\Transfer\Overview"
```

Choose a new package directory below an existing parent. The command stages all files and verifies their names against the native export result before publishing the directory. It reports `primaryPath`, `packageFingerprint`, and each relative filename, size, and SHA-256 digest. For MCP, place the output under an allowed file root. [MCP file policy](VCI_OBJECT_WORKFLOW.md#configure-mcp-file-access)

## Preview and create a screen in the destination

Connect to the intended standalone project and select the target Unified HMI. Use its root or an existing screen group. The last component of the requested path must match the name under `Screens` in the YAML. The package filename can differ from that screen name.

```text
import-hmi-screen-winccml --hmi-name="HMI_2" --input-path="C:\Engineering\Transfer\Overview\Overview.screen.hmi.yml" --target-screen-path="Line/Overview" --dry-run=true
```

Review `CanApply`, `ExistingScreens`, `MissingTags`, and `UnverifiedReferences`. Preview checks the package and direct tag references. Runtime script dependencies and system tag references can need their own verification. Resolve known missing tags or screen-name conflicts in the target first.

Apply with the same selectors, `dry-run=false`, `confirm=true`, and the reviewed `PreviewSha256`. The token binds the package bytes and destination state in the connected session. Re-preview after an edit or reconnect.

```text
import-hmi-screen-winccml --hmi-name="HMI_2" --input-path="C:\Engineering\Transfer\Overview\Overview.screen.hmi.yml" --target-screen-path="Line/Overview" --dry-run=false --confirm=true --preview-sha256="<reviewed hash>"
```

Success reports `Applied` and `Verified` after looking up the created screen and checking a fresh Siemens export. On failure, review `ReadbackDifferences` and `RollbackVerified`. Inspect the target before retrying an unverified outcome. Check the screen behavior and save the project as a separate step. Live validation covered WinCC Unified PC Runtime projects in the Portal editor. Runtime script execution requires separate verification.

Use VCI for ongoing synchronization of an existing mapped screen. Use an HMI JSON patch for focused property and layout edits in the live project. [VCI object workflow](VCI_OBJECT_WORKFLOW.md) · [WinCCML editing guidance](../skills/hmi-unified-agent-editing/references/winccml-screens.md)
