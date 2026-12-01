# Unified master copies and engineering recipes

1. Verify the selected project and HMI with `get-project-info` and `list-hmis`. Pass the exact software name or device path as `hmi-name`. Use the path when names repeat. Check `capabilities` for `hmiMasterCopies.available` or `hmiParameterSets.available` in the same session.
2. For library reuse, start with `list-master-copies`. Distinguish the library entry path from the contained object name. Preview `create-hmi-master-copy` or `copy-hmi-from-master-copy` with the exact kind and parent group, tag table, or script module. Project graphics use the project scope. Apply a copy only when `review.canApply` is true.
3. For recipe editing, use `list-hmi-parameter-set-types` and `get-hmi-parameter-set-type`. Read the member tree, actual tag bindings, initial values, and engineering presets before authoring a patch.
4. Preview `apply-hmi-parameter-set-patch` with a version 1 patch and the returned `baseHash` for updates. Use native string values and exact top-level elementary field names. Treat array and nested fields as read-only. Apply a reviewed mutation with `dry-run=false`, `confirm=true`, and its `preview-sha256` in the same session.
5. After installing a recipe type master copy, use a fresh read to verify the type, bindings, and presets. Matching PC Runtime devices retained the presets in the V21.1 test. A different device version omitted them and rejected preset creation. When a supported destination needs additional sets, create them with a separate patch and verify the values again.

To create two presets on the installed type, pass the following patch alongside the destination `hmi-name`, `type-path`, and `base-hash`.

```json
{
  "schemaVersion": 1,
  "mode": "update",
  "presets": [
    { "name": "BatchA", "mode": "create", "values": { "FillAmount": "22" } },
    { "name": "BatchB", "mode": "create", "values": { "FillAmount": "44" } }
  ]
}
```

For a copy with known tag dependencies, use `expected-tag-bindings` with the actual destination path, connection and address for each required reference. Preserve the user's explicit save lifecycle. Operator-created sets belong to WinCC Unified Runtime.
