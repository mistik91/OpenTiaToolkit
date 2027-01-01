# OpenTiaToolkit 1.0.0-preview.15 validation

**Unsigned Windows candidate.** Source commit `856c70005655f21eca32d0b2d24f8bfa13ee41fd`. The installer SHA-256 is `2fe2134ec48b3996d2f5609e6c654169957303477e4ad662fe788c61acbe32ce`.

## Hardware qualification on TIA Portal V21.1 Hotfix 1

**A complete restore of the mixed production configuration is unsupported.** Keep the original project archive. These tests used local project copies and isolated, headless Portal sessions. No PLC download or online operation was performed.

| Case | Observed result |
| --- | --- |
| Real project with a device proxy | The export guard rejected the project before Siemens export. No output directory was published. |
| Previously prepared proxy-free copy | Siemens returned success but declared only 12 of 24 devices. The manifest recorded partial coverage and eight Startdrive devices. Offline inspection found 305 failsafe parameters and seven known F-modules. Two exports produced identical YAML, lock file and manifest. YAML and lock file also matched the historical export. Source hardware reads were unchanged. |
| Partial package against a clean target | Preview blocked import without an approval hash or hardware writes. Device and network inventories stayed empty. No missing equipment was removed from the declaration to force acceptance. |
| Supported CPU 1511-1 PN and ET 200MP project | The packaged worker exported both devices and imported the complete, unchanged native package into an empty copy. Six declared IO assignments were verified. The source and target matched across device inventory, hardware tree, all ten IO address objects and three network interfaces. Re-exported YAML, lock file and manifest matched byte for byte. |
| Persistence | After explicit save and a separate compilation check, the export still matched. A fresh worker and Portal session reopened a copy of the saved project and reproduced all four hardware reads and all three export files. |

**Compilation failed on the supported fixture.** Three errors concern the full-access password, confidential PLC configuration password and dependent communication certificate. Two warnings concern missing topology and display password protection. Protection settings were unchanged. Import and persistence checks do not establish download readiness or safety validation.

## Candidate checks

- Locked Release build, both staged workers and installer build completed without warnings from the compiler. 1,342 unit tests, 54 architecture tests and 18 worker integration tests passed.
- Both staged profiles passed `doctor`, `describe-api` and `diff-api-profile`. The CLI catalog and searchable HTML index cover 215 shared commands. Required arguments matched. MCP exposed 218 tools including the three session tools.
- Two V21 lifecycle tests passed, including archive retrieval and rejection of a replayed blueprint token. All three packaged blueprint examples validated. A live packaged MCP run created and archived one disposable project via a blueprint and verified session reset.
- Installer extraction matched all 627 staged files. Checked 624 checksum and provenance subjects, the source commit, SPDX inventory and unsigned status. The compatibility and native workers and Claude Desktop bundle carry YamlDotNet 18.1.2.
- Verified the source archive, portable plugin with 18 skills, launcher and Claude Desktop MCPB. The MCPB includes the compatibility worker only. Native declaration import and export require the Windows installation with the V21.1 worker and an appropriate license.

## Scope still open

No clean-machine setup, in-place upgrade, uninstall, independent-machine acceptance, client installation or public download verification was performed. The installer was extracted and its staged payload exercised locally. The package is unsigned. Publication, signing and changes to the installed toolkit are separate steps.
