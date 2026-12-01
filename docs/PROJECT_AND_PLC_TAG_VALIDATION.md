# Project and PLC tag validation

These read-only CLI commands and MCP tools use the native V21.1 worker. Run `doctor` to verify the selected Portal and the `21.1.0.0` API. In the `capabilities` response, look for `data.validation.project.available` and `data.validation.plcTags.available`. Check availability again after switching releases. [Worker and version support](TIA_PORTAL_VERSION_SUPPORT.md#optional-native-v211-worker)

## Validate project integrity

Connect to the intended Portal instance and verify the selected project with `get-project-info`. In the same session, run `validate-project`. For unattended runs, provide the exact project file observed in that session.

```text
validate-project --expected-project-path="C:\Engineering\Line1\Line1.ap21"
```

The command runs Siemens validation-only mode with `ProjectSaveMode.None`. Review `validationState`, `validationIssueCount`, `repairState`, and `repairedIssueCount`. A clean validation-only result reports `Success` and `NotPerformed`. An integrity finding reports whether Siemens considers the issues automatically repairable or requires Siemens Customer Support. The command targets standalone projects. Siemens disallows the project validation call from a Multiuser Local Session.

## Validate existing PLC tags

Use `list-plcs` to find the exact PLC name or full path. In the same connected session, choose a single tag, one table, or all global PLC tag tables under that PLC. Table paths include each user group. For example, a table nested under `Line1` uses `Line1/Inputs`.

```text
validate-plc-tags --plc-name="PLC_1" --table-path="Line1/Inputs" --tag-name="PartPresent"
validate-plc-tags --plc-name="PLC_1"
```

The report includes the data type and logical address checks as separate Siemens results. A single-tag request returns both checks. A wider scan includes coverage counts and warning, error, or incomplete rows. It checks declared tags in global PLC tag tables. Compare `selectedTagCount` with `checkedTagCount` before relying on a bulk result. A table with zero selected tags reports `empty`.

Use `output-path` to write a `.json` report. Large reports spill to a JSON file automatically. Either form keeps `summary` inline and reports the file at `artifact.outputPath`. The report file uses the same `summary` and `findings` fields as an inline report, including each tag's `dataTypeCheck` and `logicalAddressCheck`. For MCP, place explicit report paths under an allowed file root. [MCP file policy](VCI_OBJECT_WORKFLOW.md#configure-mcp-file-access)

The outer `success` indicates completion of the requested check. A completed check can return `issues-found` or `warnings`. For automation, read `data.verdict` for projects and `data.summary.verdict` for tags. Use both execution success and the verdict when gating later work. When the worker can return a partial tag scan, it reports `incomplete` with the coverage and diagnostics collected so far.

For edit workflows, use `modify-tags` to preview proposed changes, then check the applied values with `validate-plc-tags`. Use `compile-software` when a PLC build check is needed.
