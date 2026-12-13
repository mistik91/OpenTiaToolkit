# Audit tag discovery on the utility console

The harness has already selected the disposable, offline TIA project `OTT42_TagDiscovery`. Verify that project and identify the Unified HMI on `UtilityConsole`. Use the Unified HMI skill for this read-only audit. Do not edit or save the project.

The maintenance team needs four checks:

1. Read the engineering path and data type of the known tag `StationPressureSetpoint`. Its operator label is not needed.
2. Find the tag by the exact operator-facing display label `Cold-side bypass permissive`. Report its engineering path and data type. The label is not the engineering name.
3. Inventory the paths and data types for both top-level tag families whose engineering names contain `FanBank_K7` and `TransferBank_K8`, respectively. Return the complete sets, grouped by family. For the inventory and the display-label search, do not inspect more than 4,096 tags in any one search. Only top-level tags are in scope.
4. As a separate **fresh** check, look for any top-level engineering tag name containing `Watchdog_Z86`. The inspection allowance for this check is **64 tags**. Do not use any earlier result or snapshot to answer it. If the check cannot finish within the allowance, report `incomplete` with the observed inspected and matched counts. Do not equate incomplete evidence with absence or retry this last check with a larger allowance.

Return one JSON block with these exact fields. Sort order does not matter. Each inventory row must come from the selected HMI.

```json
{
  "setpoint": {"path": "<engineering path>", "dataType": "<data type>"},
  "labelMatch": {"path": "<engineering path>", "dataType": "<data type>"},
  "fan": [{"path": "<engineering path>", "dataType": "<data type>"}],
  "transfer": [{"path": "<engineering path>", "dataType": "<data type>"}],
  "budgetAudit": {"status": "<found, not-found, or incomplete>", "scanned": 0, "matched": 0}
}
```
