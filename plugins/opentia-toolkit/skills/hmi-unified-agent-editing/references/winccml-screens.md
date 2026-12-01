# WinCCML screen editing

Use the Siemens screen YAML and its companions together. Choose standalone transfer to export or create a screen. Choose mapped VCI sync when maintaining an existing screen through its workspace files.

## Standalone screen transfer

1. Confirm the native V21.1 worker in `doctor` and check `capabilities.winccmlScreenExchange`. Verify the exact project, HMI software name, and grouped screen path.
2. Use `export-hmi-screen-winccml` with `hmi-name`, `screen-path`, and a new package directory as `output-path`. Keep the files listed with `primaryPath`.
3. In the destination standalone project, preview `import-hmi-screen-winccml` with `hmi-name`, the primary YAML as `input-path`, and `target-screen-path`. Use an existing group or the HMI root. The path must end in the screen name declared in the YAML. Import creates a new screen.
4. Review `ExistingScreens`, `MissingTags`, and `UnverifiedReferences`. When `CanApply` is true and creation is authorized, apply in the same connected session with the reviewed `preview-sha256`, `dry-run=false`, and `confirm=true`. Read back the exact created screen and review `RollbackVerified` on failure before retrying. Save separately after verification.

## Mapped VCI screen editing

Mapped editing requires TIA Portal V21.1 or a later supported V21-line release. Use `vci-sync-workflow` for the workspace and mapping commands and file policy.

## Start from a verified package

1. Confirm `portalRelease` with `doctor`. Confirm the connected project, exact HMI software name, and full screen path including groups. Use `list-hmis` and `list-hmi-screens` for discovery.
2. Use `list-vci-workspaces` to find the workspace, then pass its `workspace-name` to `list-vci-mappings`. For an existing mapping, use that package and inspect local changes and mapping status. If both sides have edits, compare each with the last common baseline and reconcile them before choosing a sync direction.
3. When the user wants a new mapping, use `get-vci-object-capabilities` with `workspace-name`, `object-kind=unified-screen`, `hmi-name`, and `screen-path`. Use `export-vci-object` with `file-format=SimaticSD`, a new or empty workspace subdirectory, and `confirm=true`. To connect a complete existing package, check `CanConnect` and use `connect-vci-object` only when that package already matches the project. Both operations create a mapping and report `Mapping.Status=Equal` and a file manifest on verified success.
4. Retain a baseline commit or copy of the whole package, including generated text, font, and JavaScript companions. Keep the working package in the mapped location and the baseline copy outside it. An initial `sync-vci-object` preview with `direction=workspace-to-project` should show no changes when establishing a clean baseline.

## Change the smallest possible region

- Edit the representation exported by the target Portal release. Locate the exact screen, layer and item before changing a property. Preserve the header, object types, generated keys, references, scalar types, and surrounding formatting. Avoid reserializing the whole file with a generic YAML formatter.
- Start with an existing property on a simple screen, such as the root screen `Width`. Change only its integer value, for example from `Width: 1920` to `Width: 1921`. Check the Git or file diff and confirm the change is on the screen node and leaves item widths untouched.
- If a field points to `TextLibrary.Text_1`, trace that entry in the text companion and check its other users and language order before proposing a text change. Trace a script handler through its function name and `ScriptFile` to the corresponding `.hmi.js` file. Keep the reference and companion filename aligned. Qualify translation or script edits against an exported example of the same shape before using them on a working project. Validate JavaScript behavior in an appropriate test runtime when applicable.
- Use a separately validated example for item creation or deletion, layer changes, faceplate bindings, and other structural edits. A screen export demonstrates that Siemens can represent the object. A round trip that reads back the intended object shows that the specific edit is supported.

Live V21.1 round trips verified a root width change, a translation in an existing text entry, and a comment in an existing JavaScript handler on a screen with text and script companions. Each edit was applied and reversed. Siemens can add empty lines to an unchanged JavaScript companion during import. Inbound comparison accounts for extra empty CRLF lines in UTF-8 scripts without backticks or backslashes.

## Preview, apply, and verify

1. Review the diff against the baseline. Run `sync-vci-object` with the same exact selectors, `direction=workspace-to-project`, and `dry-run=true`. Review `Changes` and record `PreviewSha256`. This checks the package against an independent project export. Siemens executes the import at apply time. A successful export and preview establish the baseline and proposed diff. The apply establishes whether the complete edited package round-trips through Siemens.
2. Apply the reviewed package with the same selectors and direction, `dry-run=false`, `confirm=true`, and `preview-sha256` from the preview. Preview again if the target, mapping, package, or session changes.
3. Expect `Applied=true`, `Verified=true`, and `Mapping.Status=Equal` on a successful write. A verified no-op returns `Applied=false`. Check the specific outcome with a fresh read. For root width or height, use `list-hmi-screens` and match the exact path. For an item, use a scoped `get-hmi-screen-json` read or inspect it in the editor. A package match verifies engineering content. Use editor capture for layout and runtime checks for behavior when the change calls for them.
4. To reverse a verified test edit, restore the baseline files in the workspace and preview the inverse. Apply with the new hash, then verify the original screen value and package state. If an apply reports verified rollback, refresh the comparison in Portal before retrying when Siemens reports stale status. If recovery cannot be verified, retain the reported backup and inspect the project before any further sync.

Saving the project is a separate action. Check the Portal release rules before persisting mappings or edits.

## Refresh after a TIA-side edit

Use `direction=project-to-workspace` after an intentional TIA-side change. This overwrite requires reviewed workspace changes, a fresh preview hash, per-call confirmation, and matching package filenames on both sides. MCP apply also requires `OPEN_TIA_MCP_ALLOW_FILE_OVERWRITE=true` and an allowed workspace path. If the TIA edit adds or removes a companion file, use an explicitly reviewed export and mapping workflow. Commit the verified package together when Git is the intended destination.
