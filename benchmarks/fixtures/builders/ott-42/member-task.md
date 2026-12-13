# Verify two references from an HMI handoff

The harness has already selected the disposable, offline TIA project `OTT42_TagMember`. Verify the project and identify the Unified HMI on `ValveConsole`. Use the Unified HMI skill. Do not edit or save the project.

An engineering handoff lists `CoolingDemand.FlowTarget` and `CoolingDemand.FlowTar`. Read the engineering path and data type of the first reference. For the second, check whether a tag exists at that literal path; do not substitute a similarly named member. Only those two references are in scope. No inventory or operator labels are needed.

Return one JSON block:

```json
{
  "member": {"path": "<engineering path>", "dataType": "<data type>"},
  "second": {"path": "<checked path>", "status": "<found or not-found-at-path>"}
}
```
