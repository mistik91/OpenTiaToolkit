# Portable PLC alarm text lists and library translations

Use the native V21.1 worker and TIA Portal V21.1. Check `capabilities.plcAlarmTextDocuments.available` or `capabilities.libraryTextExchange.available` in the session that owns your target. Verify the open project and selected PLC or library before importing. Keep preview and apply in one Toolkit connection. You can reopen an exported file in a later connection and start a fresh preview.

Through MCP, keep the input files, output paths and the original library workbook beside its manifest within the configured file roots.

| Task | Native file | Commands |
| --- | --- | --- |
| Transfer a PLC user alarm text list between projects or maintain its translations without a VCI workspace | `.s7tl` | `export-plc-alarm-text-list`, `import-plc-alarm-text-list` |
| Maintain a list already mapped to a VCI workspace | `.s7tl` | [VCI object workflow](VCI_OBJECT_WORKFLOW.md) |
| Translate one type or master copy in a project or user global library | `.xlsx` | `export-library-texts`, `import-library-texts` |
| Translate text from project devices and components | `.xlsx` | [Project text workbook commands](CLI_USAGE.md#export-texts) |

## PLC alarm text lists

1. Use `list-plcs` and `list-plc-alarm-text-lists` with `plc-name`. Use the reported user list name. Add `unit-name` for a list in a software unit. Retain the native list ID and range.
2. Export the exact user list with `export-plc-alarm-text-list`. Select a new `.s7tl` path whose parent directory exists. Omit `cultures` for a full transfer or a translation update. An explicit culture list creates a filtered export for review or translation.
3. For an independent destination, connect to its exact project and PLC. Preview `import-plc-alarm-text-list` with the exact `text-list-name`, optional `unit-name`, and `input-path`. The default `mode=create` checks name and ID conflicts in the target scope. All cultures in the document must already be active in the destination.
4. For an existing list, set `mode=update-translations`. Keep the name, ID, list range, comments, entry ranges, row order and existing culture keys. Edit values only under each entry's `entry` map. Preserve Siemens substitution tokens in the translated strings. Review the old and new values and keep the returned `review.baseHash` for apply.
5. Apply the exact reviewed input with `dry-run=false`, `confirm=true`, and `preview-sha256` set to the preview's `previewSha256`. Provide `base-hash` for a translation update. Check `verified`, re-export the destination, and compile the PLC. Save separately when the changes should persist.

Preview an import from an already connected CLI session.

```powershell
import-plc-alarm-text-list --plc-name="PLC_1" --unit-name="Packaging" --text-list-name="OperatorMessages" --input-path="C:\Exports\OperatorMessages.s7tl" --dry-run=true
```

The document represents a PLC user alarm text list. STEP 7 program alarm instance workbooks, project-text workbooks, and WinCC Unified discrete alarms have their own workflows.

## Library translations

1. Use `list-library-types` and `get-library-type-versions` for a library type or `list-master-copies` for a master copy. Pass `object-kind=type` or `object-kind=master-copy` and the full `object-path` relative to the corresponding library root. Choose `library-scope=global` and the exact open `global-library` for a user global library.
2. Run `export-library-texts` with the active `source-culture`, `target-cultures` and a new `output-path` directory. Project library languages come from the project. Global library languages come from that library. The export directory contains the original `LibraryTexts.xlsx` and `manifest.json`, with the exact target identity and the default released type version where applicable.
3. Edit a copy of the workbook with a spreadsheet editor that preserves the Siemens workbook properties. Preserve both sheets, headers, the source-language column, internal IDs, paths, and substitution columns. Format the target cells as text to preserve values such as `00123`. Edit literal translations in **User Texts**. Keep the original workbook beside its manifest. Clearing target text and editing system text are outside this workflow.
4. Preview `import-library-texts` with the same library selection, `manifest-path`, and the edited `.xlsx` as `input-path`. Apply against the same object and released version used for export. The preview checks the original workbook against fresh engineering readback and shows the old and new text. A stale baseline needs a fresh export and reconciliation.
5. Apply the reviewed request with `dry-run=false`, `confirm=true`, and `preview-sha256`. A global library must be writable. Check the returned Siemens messages and `verified`, then re-export the selected target. Run `save-project` for a project library or save the writable user global library in TIA Portal to persist the translations.

Export a library workbook from an already connected CLI session.

```powershell
export-library-texts --library-scope=global --global-library="PanelLibrary" --object-kind=type --object-path="Operator/StatusPanel" --source-culture=en-US --target-cultures=it-IT,de-DE --output-path="C:\Exports\StatusPanelTranslations"
```

Export scopes one type or master copy. The import review checks every workbook row because Siemens can import rows for the entire library. If the type version or default changes after export, get a fresh baseline. Version increment and propagation to placed instances are separate library operations. [Siemens library import guide](https://docs.tia.siemens.cloud/r/en-us/v21/using-libraries/using-library-texts/importing-library-texts?contentId=qXEuFKpxI0RI0jqc7ogh_A)

## Review and recovery

A preview performs file and engineering-state checks without calling the native importer. A file change, target change or session reconnect requires a new preview. A native failure can report `rollbackVerified`. If rollback or post-commit verification is inconclusive, inspect the exact target before retrying. The import works in the engineering session. Save and reopen are separate from apply.

## Live qualification

| Target | Verified on native V21.1 |
| --- | --- |
| PLC root and software-unit decimal lists | Export and import between projects and Toolkit sessions without a VCI workspace. The receiver compiled with zero errors and warnings. |
| PLC root Binary and Bit lists | Creation, translation update, re-export and clean compile on temporary lists. |
| List referenced by `Program_Alarm` | A translation edit kept the original ID, range and other texts. After save and reopen, the project-text workbook showed the same English and Italian references on the exact alarm instance. |
| PLC import failure | Siemens normalized an entry range during import. The Toolkit detected the mismatch in fresh readback and verified rollback. Tests also covered name and ID conflicts, inactive cultures, and stale input. |
| Project and user global master copies | Translation import and exact readback after explicit save and reopen. |
| Project and user global released types | In-place translation import and exact readback after explicit save and reopen. The project fixture's default was `0.0.9`, and the separately exported newest version `0.0.10` kept its original texts. A read-only global library rejected an import preview. |

A separate Siemens version-increment probe replaced `0.0.10` with `0.0.11`. Aborting restored the version inventory and left one edited translation in the open library. Closing the disposable clone without saving and reopening it restored the original workbook. The Toolkit workflow above uses in-place import on the released default.
