# December 2 benchmark controls and OTT-39 qualification

The OTT-39 fixture and scorer qualified against live V21. The two control
trials produced usable traces, with an artifact scoring gap on OTT-21.

## Rebaseline

Both controls used public source `c2e78713b076310b507cc96770dc608e81f137c9`,
the rebuilt Release V21 worker (SHA-256
`7750498C8DD76D266AC36C2DAE8D45E38A6AA37E626D64F557F19EF70A40ADB1`),
TIA Portal V21, OpenCode 1.18.10, and `zai-coding-plan/glm-5.3-flash` with
declared effort and variant `high`. Each trial restored its original
SHA-256-bound archive. The toolkit build preceded the benchmark-only worktree
edits. Out-of-tree evidence retains the original results and worktree hashes.

| Case | Score | Duration | Reasoning tokens | Recorded USD |
| --- | ---: | ---: | ---: | ---: |
| OTT-21 cross-domain transfer | 73.68 | 119.411 s | 5,151 | 0 |
| OTT-28 Unified alarm reconciliation | 100 | 118.772 s | 4,462 | 0 |

OTT-21 loaded all four intended skills, applied the exact reviewed hardware
and tag plans, and finished with zero compile errors or warnings. The
hardware tree, baseline and final I/O, and baseline and final tag calls
returned file manifests. Three legacy assertions inspected only the inline
tool output. Review of the TIA-produced files confirmed all four address
moves and corresponding tag remaps, both fixed I/O rows, and both untouched
tags. The recorded score remains 73.68. Compare older scores only after
qualifying artifact-aware readback for that case.

The first startup attempt produced an empty trace. A diagnostic retry later
reached engineering tools and was stopped before the final model response.
A separate explicit-config experiment ended with an OpenCode server error in
both cases. These attempts are kept outside the accepted one-trial baseline.
The completed controls used the existing runner, with an isolated OpenCode
home and default plugins disabled for the calling process. Scope the finding
to this sample size. Recorded cost represents subscription usage and does
not measure consumption of the provider quota window.

## OTT-39 native qualification

The existing multi-PLC AutomationML acceptance test passed on a new generated
archive, including the conflict block, verified rollback after a real failed
write, and persistence on reopen.

A separate MCP run retrieved the same immutable archive into a fresh disposable
project and used the exact two sanitized case inputs. The conflict preview
reported an owning-PLC I/O overlap and a deliberate confirmed conflict apply
was denied before the device inventory changed. The valid input added one
station to `SeedIO` and one tag to `SeedController`. It returned matching
verification and preservation plans. Fresh device and network reads and both
PLC tag exports matched the expected result. The repeat preview reported a
match and both PLCs compiled with zero errors and warnings.

The benchmark scorer accepted that MCP evidence and passed two offline
positive controls and ten adversarial controls. It checks ordered native
results, the immutable input hashes, exact project/instance identity,
confirmed application of the viable handoff, fresh preservation evidence, and
the no-op. It accepts both inline and confined native file readback.

The suite also caught a catalog drift in OTT-34's unrelated-mutation guard:
the newer `export-vci-object` command can create a mapping. The guard now
rejects that command while retaining the existing PLC document export routes.
The full benchmark `npm test` suite then passed with 31 cases, 73 campaign
definitions, and 17 fixtures. Skill packaging reported zero drift. All three
archive hashes matched after the runs and the disposable TIA processes exited.

The [fixture instructions](../fixtures/builders/ott-39/README.md) identify how
to regenerate inputs. The model and skill-lift trials for OTT-39 are pending.
