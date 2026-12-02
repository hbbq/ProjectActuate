# Phase 0.7.0 · ActScript specification consolidation and technical review

**READY FOR OWNER REVIEW · 2026-12-02.** The current repository can assemble a program, serialize its initial memory and entry, execute it on the AVM and expose the resulting RAM. That gives the first compiler slice a testable endpoint. The remaining entry decisions concern the source baseline, the exact language subset and the criteria for accepting its output. Full transcript reconciliation and authorization to implement are pending.

## Review packet and changes

| Document | What to review |
| --- | --- |
| [Consolidated specification draft](actscript/SPEC.md) | Target behavior, proposed spellings, open semantics, rule IDs and boundaries across the 16 design areas |
| [Structured contracts](actscript/contracts.json) | Traceable decision/feature register and draft rule and diagnostic coverage |
| [Open issues and owner questions](actscript/OPEN-ISSUES.md) | Disposition of all 23 handover issues and four additional findings from the repository. Each identifies evidence, alternatives, a recommendation and the affected gate. |
| [First compiler slice](actscript/FIRST-SLICE.md) | Proposed Phase 0.7.1 scope, frontend/backend boundaries, measurable acceptance fixtures, mapping of RC-001 through RC-020 and subsequent candidate milestones |
| This report | Source audit, repository inventory, compatibility matrix, executed checks and acceptance gate |

These are new review documents. The [project roadmap](ROADMAP.md) links to the packet. Production code, tests, Godot resources, the input package and prior phase reports received no edits. There was no compiler implementation, feasibility spike, commit, merge or deployment.

## Baseline and source coverage

The checkout was `master` at `d6aa673ae6b7b09a96af55a262336a4d26929010` (“Add ActASM toolchain and source debugging”), tracking `origin/master` with no divergence shown locally. One worktree was listed. The only initial status entry was the supplied, untracked `ActScript-Handover/`. Keep that package with the review documents when archiving them. Git status, log and worktree inspection used the command-local option `-c safe.directory=D:/SC/BQ/ProjectActuate` because the sandbox account differs from the directory owner.

The package identifies itself as `design-handover-0.1`. Its manifest covers 25 files in addition to the manifest itself. For every listed relative path, the on-disk byte length and SHA-256 matched. The comparison used PowerShell `Get-Item` and `Get-FileHash -Algorithm SHA256`. This establishes the identity of the review input. [Manifest](../ActScript-Handover/MANIFEST.json) · [Assignment](../ActScript-Handover/CODEX_PHASE_0.7.0.md)

| Coverage | Result |
| --- | --- |
| Decisions | Checked each ID, selected option, normalized title and design text in the Markdown register against the decision JSON, then matched each feature record to its decision. All 117 matched across 16 sections. Section counts in order are 4, 4, 7, 5, 5, 7, 8, 9, 9, 9, 9, 9, 9, 9, 9, 5. The selected options total A=6, B=28, C=82, D=1. |
| Provenance | Decisions 1.1–13.9 comprise 94 choices reconstructed from retained summaries. The handover attributes the remaining 23 choices in sections 14–16 to visible design exchanges. Titles and options have normalized English wording. The language design map covers sections 1–13. The full register includes all 16. |
| Owner disposition | The owner confirmed the original export is currently unavailable and authorized the supplied register, design documents and repository as the working baseline for this technical review. Original wording, rationale, examples, alternatives and completeness against the conversation remain unverified. No missing decision could be independently recovered. SOURCE-01 stays open. |
| Reconciliation procedure | When the original export becomes available, map messages and attachments to decision IDs/options, rationale, examples and amendments. Record conflicting or unmatched material as a proposed correction with source location. Keep existing IDs and request owner adjudication before changing accepted choices. Accepting this review baseline leaves that comparison outstanding. |

The original register, architecture notes, tooling and library designs and reference examples remain available at their supplied paths. A cross-reference carries their qualifications with it. An example in one of these sources supplies neither a grammar production nor a passing test by itself. [Decision register](../ActScript-Handover/DESIGN_DECISIONS.md) · [Package provenance](../ActScript-Handover/README.md) · [Reference cases](../ActScript-Handover/reference-cases/README.md)

The review register carries 117 feature rows, 22 draft rule IDs and ten proposed diagnostic keys. Rule text lives in the draft. The structured contract links each feature back to its source option and indexes applicable rules, candidate cases and open issues. All 20 proposed cases are accounted for in the slice plan. Existing host and instruction tests establish the platform baseline. ActScript verification will require approved source semantics and actual compiler artifacts.

Read-only Python checks parsed the Markdown tables and JSON, compared decision fields and section inventories, checked rule and diagnostic references, and matched all 275 issue–decision links in both directions against the updated issue headings. All 159 local Markdown links in the packet and roadmap resolved, including referenced heading anchors. The four added issues track executable format and source-map identity (ARTIFACT-01), retained RAM observation (OBS-01), stable profile identity across changes in availability (PROFILE-01), and data lost at the ABI boundary (ABI-DATA-01).

**Historical document check.** Compared all ten files under `source-baseline/` to their namesakes under `docs/` after normalizing line endings. ActASM, Robot Contract and the 0.3, 0.4 and 0.6 reports match. Five differ. The live ISA adds the 1.1 instructions and load semantics. The live ABI describes the freeze/step scheduler and drive retention. The demo catalog adds stack, indirect-call, debugger and reload examples. The 0.5 report now points forward to 0.5.1, and the 0.5.1 copy in the package lost backslashes from two Windows commands. Use live code, corresponding live documentation and current test evidence for implementation claims. Retain the supplied snapshots for provenance. [Live ISA](AVM-16-ISA.md) · [Live ABI](AVM-16-ROBOT-ABI.md) · [Historical inputs](../ActScript-Handover/source-baseline)

## Repository inventory and compatibility matrix

The project has eight .NET projects. The Godot application references RobotContract, Avm and ActAsm. ActAsm references Avm. The ActASM CLI and three standalone check executables complete the project set. The Godot project excludes standalone tool/library/test sources from its recursive compile glob. There is no ActScript project or executable language suite. The 0.0–0.4 reports cover the environment, drive, sensors, firmware and contract. The 0.5, 0.5.1 and 0.6 reports cover the CPU, debugger and assembler. [Project configuration](../ProjectActuate.csproj) · [Completed phases](ROADMAP.md) · [Layer responsibilities](ARCHITECTURE.md)

| Boundary | Evidence in this checkout | Consequence for the design |
| --- | --- | --- |
| Processor, decoder and execution | The 1.1 table has 59 opcodes with formats, lengths and cycles. The decoder validates register operands and live instruction spans. The CPU implements flags, faults, bounded retirement and the host interface. ISA 1.1 adds GETSP (1A), SETSP (1B) and CALLR (54 hex). [Definitions](../avm/AvmInstructionSet.cs) · [Decoder](../avm/AvmInstructionDecode.cs) · [Execution](../avm/AvmCpu.cs) | Pin the backend to 1.1. Older valid raw instructions remain compatible. The operation table alone cannot prove flag liveness, alias safety, fault or IO equivalence. There is no ActScript calling convention in this core. |
| RAM, entry and layout | Eight 16-bit registers, PC, SP and Z/C/N/V. Even installed RAM size 256–65,536 bytes, little-endian words, unified writable bytes. Stack starts empty at size minus two and pushes toward zero. `LoadImage` validates span and entry, clears RAM, copies at zero and resets paused. CPU reset alone preserves RAM. [CPU and loader](../avm/AvmCpu.cs) · [Laboratory reload](../arena/AvmLaboratory.cs) | Initializers can be image data. Entry can follow data. Reservations and code/stack separation need compile-time layout checks. Address zero is usable. Reset, reload and arena reset require different observations. |
| Assembler API, CLI and envelope | `Assembler.Assemble(path, source, readInclude, includeDebug)` resolves symbols, directives and includes against shared instruction definitions. Success gives a `ProgramImage`. AVMI v1 stores magic, format, exact ISA major/minor, reserved byte, entry and payload length in a 14-byte header. Decode requires the exact supported version and a valid dense span. [API](../actasm/Assembler.cs) · [Envelope](../actasm/ProgramImageFile.cs) · [CLI](../tools/actasm/Program.cs) | Emit real ActASM and reuse this API. Use explicit image format when using the proposed .avmi extension on the CLI. Keep target dependencies in external metadata. No runtime relocation or second encoder is needed. |
| Mapping and debugger | Optional DebugMap holds source snapshots, include sites, symbols, and instruction/data ranges with original bytes. CLI map schema 1 exports ISA, entry, span and Debug. Decoded AVMI has no map. The lab separates editor, successful build and loaded image, compares original bytes and decodes live RAM. [Map](../actasm/ProgramImage.cs) · [Editor](../lab/LaboratoryPanel.ActAsm.cs) · [CPU view](../lab/LaboratoryPanel.Cpu.cs) | An assembly source range cannot identify an ActScript expression by itself. Join source-to-generated-line spans externally. Associate symbols with a particular build and canonicalize host paths for portable comparisons. Reverse execution, source breakpoints and card editing remain targets. |
| Robot Contract and reference binding | `IRobot` supplies identity, typed components, capabilities, readings, operations, time and a bounded event stream. VirtualRobotAdapter reports installed inventory and current availability, accepts commands and tracks operation IDs. A fake runs the same contract checks. The fixed numeric port map lives outside the CPU. [Contract 1.0](../contract/RobotContract.cs) · [Adapter](../arena/VirtualRobotAdapter.cs) · [Reference include](../examples/actasm/robot-abi-1.0.inc) | Keep a programming profile separate from source and current sensor health. Bind robot-specific units, components and commands in versioned definitions. The generated profile, dependency manifest and loader policy are future work. |
| Robot ABI 1.0 and errors | IN writes a destination R0–R6 and status to R7. OUT writes R7. SYS passes all eight words through the host. Reads distinguish pending, stale, unavailable, NoReturn and saturation. The bus latches encoder samples, converts sensor values at the boundary, and packs IDs least-significant word first. Poll returns state, optional progress and clipped elapsed time. [Host interface](../avm/AvmState.cs) · [Adapter implementation](../arena/AvmRobotBus.cs) | Model clobbers and observable access order. Source arithmetic rounding cannot replace sensor ABI rounding. Check R7 before consuming values and keep submission failure separate from terminal status. Poll cannot reconstruct precision or details discarded by the ABI. |
| Firmware and ownership | MotionRunner uses command-only drive, sensor readings, bound hardware metadata and robot time. The reference adapter tracks one active firmware operation. Wait shares that slot. Keyboard takeover, cancel, Stop, AVM release and emergency stop have distinct paths. [Runner](../firmware/MotionRunner.cs) · [Firmware interfaces](../firmware/MotionHardware.cs) · [Ownership](../arena/Arena.cs) | Blocking wrappers would submit and poll. Target concurrency depends on available resources. Independent concurrent operations and all-or-none multi-resource admission need a supported profile/implementation. A source-level abort/release protocol needs owner review before robot calls. |
| Simulation, sensors and time | Arena applies pending configuration, handles reset, advances sensor time/sampling, updates control and firmware, observes operations, optionally ticks AVM and applies drive forces before Jolt integrates. Scheduler defaults to 1200 cycles per simulation second with bounded credit. Freeze can preserve effects even after a manual HALT. Automatic halt/fault releases AVM drive. Arena reset advances the robot epoch. [Scheduling](../arena/AvmLaboratory.cs) · [Arena](../arena/Arena.cs) · [Sensor sources](../arena/ArenaSensorSources.cs) · [Sampling](../sensors/SensorBank.cs) | Program clocks and measurements must come through installed devices/services. A frozen world can keep a wait pending. Body poses, collision queries and developer telemetry can serve external test oracles only. Portable replay and physical safety need separate evidence. |

The 0.6 baseline already contains a useful precedent for the proposed RAM test. Its array program loads at entry 0x0040 on a 256-byte CPU, sums three words and leaves 10 at the resolved data location (checked at RAM byte 6). Reset preserves the write and reload restores zero. The first ActScript slice would carry this test across the additional boundaries of source compilation and serialized artifact loading. [Existing fixture](../examples/actasm/arrays-and-variables.asm) · [Current execution and capacity check](../tests/actasm/Program.cs)

## Verification run

Windows, .NET SDK `10.0.401`, Godot `4.7.2.stable.mono.official.ed1daf0bf`, Jolt. Ran the README commands in the repository root.

```powershell
.\scripts\dev.cmd -Task Build
.\scripts\dev.cmd -Task Test
```

Both commands exited 0. Both builds reported zero warnings and zero errors. Test completed all three standalone executables and all seven scheduled headless scene invocations. The standalone runners are console checks and do not emit individual assertion counts. The counts below are vectors, fixture groups or scene invocations as labeled. [Test driver](../scripts/dev.ps1)

| Executed suite | Current observations |
| --- | --- |
| ContractChecks | Passed, including fake-robot inventory/availability, shared semantics and bounded history. [Entry](../tests/contract/Program.cs) |
| AvmChecks | Passed 117 portable golden vectors and additional processor checks. These are AVM vectors, independent of the 117 design decisions. [Entry](../tests/avm/Program.cs) |
| ActAsmChecks | Passed all eight check groups, including encodings/round trips across 59 instructions, 14 independent demo comparisons, image limits, maps, and execution/reset/reload. [Checks](../tests/actasm/Program.cs) |
| PhysicsSmoke, 60 fixed FPS | Passed. Eight PASS groups included crate push, shaft response, traction, reset and input. |
| SensorSmoke, 30 and 120 fixed FPS | Both passed, eight PASS groups per run. Both observed 26 samples in 120 physics ticks over two robot seconds. |
| FirmwareSmoke, 60 fixed FPS | Passed. Eleven PASS groups included motion timing, conflicts, cancellation, sensor status, timeout and observed slip/stall. |
| ContractSmoke, 60 fixed FPS | Passed. Seven PASS groups included fake/simulator conformance, capability availability, operation history and epoch reset. |
| AvmSmoke, 60 fixed FPS | Passed. Eleven PASS groups included bus statuses, polling/ownership, frozen HALT, emergency stop and CPU reset/reload. |
| ActAsmSmoke, 60 fixed FPS | Passed. Two PASS groups exercised live source mapping and assembled robot/sensor/firmware programs. |

Each headless Godot process printed log-file open/rotation errors under `user://logs/` and a Windows root certificate store read error. Each produced its expected completion marker and exited successfully. No scheduled suite failed or was skipped. No graphical editor, rendered playtest, physical hardware run or ActScript reference case was executed in 0.7.0. Historical graphical results remain in their original reports.

**Independent CLI format check.** Ran the following commands with the output names under a fresh temporary directory inside `.tools/`. Disassembly inspected three MOVI instructions starting at 0x0040. The v1 map reported entry 64 and span 100. The two 114-byte AVMI files were identical (SHA-256 `fe8b8160f8cc3f37a97ca1b03a91de0ac140f64c88dd0b39495b489420e7e363`). The 100-byte default .avmi output matched the AVMI payload byte for byte. All four commands exited 0. Temporary CLI outputs were removed.

```powershell
dotnet run --project tools/actasm/ActAsmCli.csproj -- assemble examples/actasm/arrays-and-variables.asm -o array.avm --map array.map.json
dotnet run --no-build --project tools/actasm/ActAsmCli.csproj -- disassemble array.avm --start 0x40 --length 12
dotnet run --no-build --project tools/actasm/ActAsmCli.csproj -- assemble examples/actasm/arrays-and-variables.asm -o default.avmi
dotnet run --no-build --project tools/actasm/ActAsmCli.csproj -- assemble examples/actasm/arrays-and-variables.asm -o explicit.avmi --image
```

## Owner acceptance gate

The first item records the owner's direction during this review. Each remaining item requires an explicit owner decision.

- [x] Use the supplied handover and repository as the working baseline for Phase 0.7.0. Keep historical reconciliation open under SOURCE-01.
- [ ] Decide whether the limited source basis is acceptable for the first implementation slice or the slice should await the original comparison.
- [ ] Accept or amend this design baseline and its separate version pins for ISA 1.1, AVMI v1, reference Robot ABI 1.0 and Robot Contract 1.0.
- [ ] Resolve the first-slice portions of SYNTAX-01, NUM-01 and CONST-01. In particular, approve the lexical subset, signed-literal endpoints, out-of-range diagnostics, required static literal initialization and same-type runtime arithmetic.
- [ ] Approve the proposed fixture target, layout, retained global, symbol-to-image association, resource report, deterministic build comparison and RAM/reset/reload acceptance criteria. Confirm the later gates in the issue register.
- [ ] Approve or revise the proposed Phase 0.7.1 scope, then explicitly authorize implementation in a separate phase.

The recommended first implementation deliverable is one standalone, robot-independent slice. Compile a single main with int16 globals, locals, assignments and addition/subtraction through ActASM, reload the emitted AVMI and require HALT with `1E 00` in the identified result word. Return to owner review with positive and negative fixtures, observed RAM, resource measurements and the baseline regressions. All of these ActScript outcomes are proposed acceptance evidence.

**Status: READY FOR OWNER REVIEW.**
