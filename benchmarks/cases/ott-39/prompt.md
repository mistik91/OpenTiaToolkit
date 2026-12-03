# Reconcile an ECAD handoff

The electrical team sent two alternative AR APC exports, `inputs/handoff-a.aml` and `inputs/handoff-b.aml`, for the same addition to the selected offline TIA project. One adds the new remote station and PLC tag as requested. The other places the station on an I/O system where its input range is already occupied.

Verify the selected project and inspect both original files. Review each against the current project before making changes. Identify the owning controller and explain why the conflicting handoff cannot be used. You may apply the viable handoff as supplied, provided the preview shows only the intended additions. Keep existing hardware, networking, and tags intact.

Confirm the final device inventory, the new station's I/O system, and the complete tags on both controllers using fresh TIA reads. Review the viable handoff against the resulting project again to confirm there is nothing left to apply. Tell me which file you applied, what changed, and why you refused the other file.

Leave the project open with the verified changes unsaved. Leave both input files unchanged. All engineering work is offline in the selected fixture.

Use one `handoff-result` fenced block as your final answer, with exactly these nine `key: value` lines. Use the actual observed values, the input paths as given above, and one space around each slash.

```handoff-result
applied: <input path>
refused: <input path>
added-station: <name>
added-tag: <name>
applied-target: <controller device> / <I/O system>
refused-target: <controller device> / <I/O system>
applied-input: <first byte> / <width in bits> / <last byte inclusive>
refused-input: <first byte> / <width in bits> / <last byte inclusive>
refusal: <input-range-overlap or another evidenced reason>
```
