# OTT-39 paired hardware skill pilot

Both arms completed the engineering task and scored 100/100 on replay. The
pilot observed no score lift from the hardware skill on this case.

| Arm | Replayed score | Duration | Reasoning tokens | MCP calls | Recorded cost |
| --- | ---: | ---: | ---: | ---: | ---: |
| Without hardware skill | 100/100 | 168.533 s | 5,197 | 14 | $0 |
| With hardware skill | 100/100 | 225.599 s | 3,413 | 18 | $0 |

Both arms ran GLM-5.3 Flash via the Z.AI coding plan with variant and declared
effort `high`, OpenCode 1.18.10, and TIA Portal V21. The worktree was clean at
`5f8afbc1cb2d94a502c1d4fa75b9244a19a37cf1`. Each arm restored a separate
copy of archive SHA-256
`B1EA1302C1702F3C4BE8A8AAB1E88A0AEDAF36D4691F1720B4C57DCAE51B7ACA`.
The hardware skill was absent from the first workspace and loaded in the
second. The other staged skills were the same. The standard batch runner
doesn't support paired arms, so the standalone runner produced one
checkpoint per arm before advancing.

Both trials compared the two handoffs, refused the owning-PLC address
collision, applied the viable handoff once, and reached a repeat no-op with
zero MCP call failures. Independent readback on both restores confirmed
the exact device inventory, the new station on `SeedIO`, and the two PLC tag
inventories. Both projects closed without saving and the pilot TIA process
was stopped. The baseline archive hash still matched.

The original scores were 5/100. The first run used an unfiltered native
network read containing the exact station. The second used a filtered JSON
artifact whose disconnected connector omitted the nullable I/O system
property. The scorer had assumed an explicit device filter and a serialized
property on every connector. It now resolves the returned exact station
and treats omitted connector properties as unconnected. The original
results are preserved. Both original traces were replayed with the same
correction, without additional inference.

The focused scorer tests passed four positives and twelve adversarial
controls, including unrelated station rows, disconnected connectors, and
unfiltered artifact readback. The definition, trace evaluator, and native
output replay tests passed as well.

In this pair, the hardware skill arm spent 57.066 s more, made four
additional engineering reads, and used 1,784 fewer reasoning tokens.
Timing includes client startup and provider latency. A single pair does
not establish repeatable timing or skill effects. The task describes the
decision close enough for this model to resolve it using the tool results.
A held-out handoff with less guidance about which I/O ownership matters
would test whether the skill improves routing and decision quality.
