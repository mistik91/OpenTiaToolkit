# Unified HMI master copies and recipes

These workflows use the native V21.1 worker and TIA Portal V21.1. Connect to the intended instance and verify the project with `get-project-info`. Pass the exact software name or device path from `list-hmis` as `hmi-name`. Use the device path when names repeat. Check `capabilities` after switching Portal instances. The `hmiMasterCopies` and `hmiParameterSets` entries describe the selected worker profile.

Use one MCP connection, CLI interactive session, or CLI script for preview and apply. A preview is bound to the project and worker session.

## Reuse a Unified asset

1. Use `list-master-copies` to browse the selected project or open global library. `path` identifies the library entry. `contents` describes its top-level objects. The entry name can differ from the actual object name.
2. Use `create-hmi-master-copy` to capture an existing object. Specify its `object-kind`, exact `source-path`, and the destination library and folder. Use `hmi-name` for device objects. Project graphics are resolved from the open project.
3. Use `copy-hmi-from-master-copy` with the library entry path, object kind, and destination HMI and parent. The preview reports the contained name, collision status, and visibility of the content kind. Siemens may describe Unified objects with an opaque type or a legacy WinCC type. The native destination checks the kind during creation.
4. Review the dry run. Apply only when `review.canApply` is true. Pass the returned `previewSha256` back as `preview-sha256` with `dry-run=false` and `confirm=true`. Inspect the copied object and any bindings in readback. The operation creates a single library entry or a single top-level object.

| Object kinds | Device parent path |
| --- | --- |
| `screen`, `screen-group` | Unified screen group path or root |
| `tag` | Exact tag table path, including any groups |
| `tag-table`, `tag-table-group` | Tag table group path or root |
| `parameter-set-type`, `parameter-set-type-group` | Parameter set type group path or root |
| `script-function` | Exact script module name |
| `script-module`, `scheduled-task`, `text-list`, `graphic-list`, `system-text-list` | Native root collection |
| `project-graphic` | Project graphics |

For screens and parameter set types, pass `expected-tag-bindings` when you know which tags the copy must reference. Each assertion contains `path`, `connection`, and `address` strings as reported by Siemens. The tested internal tag reported connection `<Internal tag>` and an empty address. The preview checks these properties on the destination. Apply also checks that the created object uses the asserted tag paths. Dynamic references in JavaScript need their own review.

Use `copy-library-master-copy` to copy between an open project library and a global library or between library folders. Select a writable user global library for a global destination and explicitly save the library in TIA when persistence is required. Library and project changes commit to the current engineering session. Saving or saving as a new release is a separate step. [Library command parameters](generated/COMMAND_REFERENCE.md#copy-library-master-copy)

## Inspect and patch engineering recipes

WinCC Unified calls the recipe definition a **parameter set type** and each engineering preset a **parameter set**. Use `list-hmi-parameter-set-types` to get its exact path, then use `get-hmi-parameter-set-type` to read its fields, bindings, and presets. The field's `initialValue` and each preset value have separate meanings.

Send a version 1 `patch` object to `apply-hmi-parameter-set-patch`. Fields bind to existing HMI tags. Presets identify their exact name and create or update mode. Values are strings in the native Siemens representation. Text fields use exact readback, including leading zeroes in values such as `"0007"`.

```json
{
  "schemaVersion": 1,
  "mode": "create",
  "fields": [
    { "name": "FillAmount", "defaultTag": "RecipeFillAmount", "initialValue": "6", "minValue": "1", "maxValue": "100" }
  ],
  "presets": [
    { "name": "BatchA", "mode": "create", "values": { "FillAmount": "22" } },
    { "name": "BatchB", "mode": "create", "values": { "FillAmount": "44" } }
  ]
}
```

For an existing type, set `mode` to `update` and provide the `baseHash` from its latest read as `base-hash`. Review the dry run and apply with its preview hash and confirmation. Read the type again to verify field bindings, limits, and preset values. To create a UDT-backed type, supply the Siemens `tagType` value and the compatible HMI `defaultTag` at the type level. Inspect the members Siemens derives before proposing edits. The patch edits top-level elementary fields and their preset values. Array and nested fields are read-only, including type-level rebinding on types that contain them.

The device version can support copying a parameter set type and still reject creating engineering presets. For example, the acceptance project has a Unified target that accepted the type but returned a device-version error on preset creation. Check the reported device type identifier and the Siemens result for the selected target. A failed patch returns the outcome of the rollback check.

## Reuse a recipe definition and its presets

1. Read the donor type and retain the engineering presets from the snapshot.
2. Capture and install the parameter set type master copy. Check target tag bindings and verify the installed fields with a fresh read.
3. Compare the destination presets with the donor. If a target that supports engineering presets needs additional sets, create them using an update patch and its fresh `baseHash`.

On V21.1, the copy between matching Unified PC Runtime devices at device version 21.0.1.0 retained the field, binding, initial value, and both engineering presets. The other test device retained the definition and omitted the presets. Siemens rejected creating presets on that device version. Use a fresh read to verify what the selected target received. Operator recipes and PLC transfers take place in the Runtime workflow.

## Live qualification

| Workflow | Result on the native V21.1 worker |
| --- | --- |
| Screens and screen groups | Captured and placed in Unified PC Runtime. Repeated grouped screen placement on an independent project copy. |
| Tags, tag tables, and tag table groups | Captured and placed on the tested Unified PC Runtime and Unified Comfort targets. An initial value change invalidated a previously reviewed tag capture. |
| Parameter set types and groups | Copied on Unified PC Runtime. The binding check distinguished same-named tags connected to different destinations. |
| Simple-tag engineering recipes | Created and edited on Unified PC Runtime 21.0.1.0. Verified that values survived Save As and reopen. A destination that rejected preset creation rolled back the earlier field change in the same patch. |
| UDT-backed engineering recipes | Created a type from a five-member HMI library UDT, then set a member's initial value and an engineering preset value on an independent project copy. |
| Array-backed recipe inspection | Read a three-element array on Unified PC Runtime. Siemens exposed one preset parameter for the array. Toolkit previews rejected array field edits, array preset edits, and array tag bindings for new fields. |
| Text lists, graphic lists, script modules and functions | Captured and placed on the tested Unified targets. |
| Scheduled tasks | Captured and placed on Unified PC Runtime. Verified the copied 10-second trigger in TIA after reopen. |
| Project graphics | Captured, transferred to a writable global library, and installed in a fresh project from the reopened library. Existing project graphic names block creation. |
| System text lists | Captured successfully. On the tested Unified Comfort target, the native call did not produce an object at the selected destination. The toolkit rolled back the operation. |

Use the Siemens type label such as `Unified_UDT_TEST V 0.0.1` for `tagType`. Openness may return a different string for that same type when reading the bound HMI tag.

Direct capture into an open writable user global library and copying in both directions between project and global libraries were verified on V21.1.
