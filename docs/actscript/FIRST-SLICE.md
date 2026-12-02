# First compiler increment · approved Phase 0.7.1 scope

The owner accepted this proposal for milestone 0.1 after Phase 0.7.0. The sections below preserve the reviewed proposal and its acceptance fixtures. The approved preliminary keyword inventory is in the [specification](SPEC.md). Current execution evidence is in the [Phase 0.7.1 report](../PHASE-0.7.1-REPORT.md).

**Proposed project phase 0.7.1, compiler milestone 0.1.** The deliverable would be a standalone compiler for a small integer program. Its acceptance test would load the emitted AVMI into the existing AVM, run to HALT and read the value 30 from the global's two RAM bytes. All fixture outcomes and file names below are proposals. Phase 0.7.0 supplies no compiler, emitted image or ActScript execution measurements.

The accepted target establishes one explicit main, static global initialization, mutable locals with definite assignment, runtime integer wrap, the multi-stage compiler and an existing assembler backend. The owner selects the syntax and arithmetic subset before development. The proposed slice uses only operations with an int16 result and no robot access. See decisions 1.1–1.4, 2.1–2.4, 3.1–3.3, 5.1–5.3, 6.1, 13.5, 14.1, 14.8–14.9 and 16.1–16.5. [Draft specification](SPEC.md) · [Open issues](OPEN-ISSUES.md)

## Proposed source boundary

| Area | Include in milestone 0.1 | Defer |
| --- | --- | --- |
| Compilation unit | One UTF-8 source file. Exactly one braced `main` and zero or more file-scope globals. Collect global declarations before binding main. Only declarations at file scope. Main is a non-callable entry that falls through to emitted HALT. | Multiple files, libraries, namespaces, explicit return/halt syntax and nested blocks |
| Storage | Global `var name: int16 = literal`. Body statements are local `var name: int16`, optionally initialized, local `var name = expr`, and `name = expr`. Locals enter scope at declaration. Bind the initializer before marking its destination assigned. Names cannot duplicate or shadow visible names. | General constant initializer expressions, static locals, let/const declarations, explicit addresses, pointers and explicit allocator libraries |
| Expressions | Literal, visible assigned name, parentheses, left-associative binary `+` and `-`. Only int16 operands/results. Evaluate operands in source order. Runtime word addition and subtraction wrap. | Unary operations on expressions, compound assignments, casts, Checked/Saturate, promotions, wide numbers, multiplication/division, comparisons, boolean, fixed and unit arithmetic |
| Execution | Straight-line code, one thread of execution, one implicit HALT, retained observable globals. No calls, host access, stack use or runtime initialization routine required. | Control flow, functions, error propagation, operations, scheduler, robot definitions and IO, inline assembly, cards, Studio and deployment |
| Target input | Supply a separate processor-only test target to the compiler API, selecting AVM-16 1.1, even RAM size, explicit stack reservation and effective settings. Use 256 bytes installed, reserve the final two bytes for this fixture, zero usable stack budget, no devices or robot ABI dependencies. | Public profile DSL, generated virtual robot profiles, clock/cycle scheduling, device discovery, standard-library APIs and policy enforcement |

Anything outside this positive list stays unavailable in this compiler version. Recognizable target constructs receive a feature-unavailable diagnostic. Ill-formed or unknown text receives a lexical, syntax or name diagnostic as applicable. Never translate an unsupported construct by erasing it or guessing its meaning.

The target names Balanced as its default optimization profile (14.2) and Standard as its default protection level (13.8). Propose those defaults for the fixture, recording the actual passes and checks used. Straight-line int16 code can use conservative lowering with static range, assignment and layout checks. Other profile selections can receive an unsupported-setting diagnostic until their behavior is defined. Core and Units are automatically available in the full design (9.9, 16.3). The fixture uses only language primitives and links no library routines.

### Proposed parser productions for the slice

The following EBNF is a review proposal for SYNTAX-01. Braces outside quotes denote repetition and brackets denote an optional element. A separator is a significant newline or a semicolon. Blank lines are permitted. A completed declaration or statement immediately before end of file or a closing brace needs no trailing separator. The lexer choices below determine which newlines are significant.

```ebnf
file       = { sep }, [ item, { seps, item }, { sep } ], EOF ;
item       = global | main ;
global     = "var", name, ":", "int16", "=", literal ;
main       = "main", "{", { sep }, [ stmt, { seps, stmt }, { sep } ], "}" ;
stmt       = "var", name, ( ":", "int16", [ "=", expr ] | "=", expr )
           | name, "=", expr ;
expr       = atom, { ( "+" | "-" ), atom } ;
atom       = literal | name | "(", expr, ")" ;
literal    = [ "-" ], digits ;
seps       = sep, { sep } ;
```

Parsing a file with zero or two main blocks permits a positioned entry-count diagnostic during binding. An annotated local may omit its initializer. The first read must follow definite assignment. The signed literal form only admits a minus before digits. General negation such as `-(a + b)` and casts wait for their own syntax and numeric rules.

### Decisions needed to freeze these fixtures

1. **SYNTAX-01.** Proposed lexing uses ASCII identifiers matching `[A-Za-z_][A-Za-z0-9_]*` with ordinal case-insensitive lookup, while retaining original spelling and trivia. For these fixtures reserve `var`, `main` and `int16`. Agree the reserved/deferred keyword list before freezing identifier compatibility. Use decimal digits, spaces/tabs, LF or CRLF, and the accepted `//`, `///` and `/* … */` comment forms. Support a single block-comment level in this slice and diagnose nesting as unsupported. Keep newline boundaries in comments. Terminate completed statements at a newline, semicolon, closing brace or end of file. Ignore newlines within expression parentheses, after a binary operator or after an assignment operator awaiting a value. Require the opening main brace on the header line in these fixtures. Treat unsupported source spellings as subset limitations. For example, a reserved wider type should produce an unsupported-type diagnostic.
2. **NUM-01.** Propose signed decimal literals (optional leading minus only in operand position), with magnitude parsed before range checking so `-32768` is expressible. Binary subtraction takes precedence over interpreting a subsequent operand as signed when a left operand is complete. A representable literal in an int16 context becomes an int16. Inferred initializers of the supported types produce int16. For an explicit int16 destination, an out-of-range literal is an error. For an inferred `var x = 32768`, report that inferred int32 is unsupported. Do not truncate or redefine the target's widening rule. Restrict binary operands to representable int16 here and diagnose a wider expression as unsupported pending promotion rules.
3. **CONST-01.** Restrict global initialization to one signed decimal literal, encoded in the initial image. Diagnose other legal constant forms as unavailable here and reads of mutable data as invalid for required constants. Perform exact literal conversion. Ordinary local expressions remain runtime arithmetic even with known operands. Omit optional constant folding from milestone 0.1. This closes the fixtures without choosing a global language-wide constant evaluator limit.
4. **Artifact and observation contracts.** Approve explicit AVMI format, external source-to-symbol mappings and retained file-scope variables for this compiler version. Use deterministic internal labels for variables, with a binding table back to source names. The RAM witness must survive emission. Do not introduce a source-language export modifier or public retention contract to make one test pass.

Implementation additionally requires explicit source-coverage acceptance, baseline acceptance including ISA-01, disposition of the first-slice gates and approval of its scope. The fuller grammar, identifier policy, conversions, layout controls and observability contracts remain open for their affected increments. Record the approved subset in the specification and feature register before coding. [Issue register](OPEN-ISSUES.md)

## Changes to propose after approval

| Prospective path | Responsibility and dependencies |
| --- | --- |
| `actscript/ActScript.csproj` | One standalone .NET 10 library, referencing `actasm/ActAsm.csproj` and consuming shared AVM instruction metadata. Frontend and IR stay in this project. Inputs are source text, target descriptor and settings. Return diagnostics and optional successful artifacts. |
| `tools/actscript/ActScriptCli.csproj` | Thin file/argument adapter referencing the library. One build command, explicit target input and output directory, nonzero exit on failure. Stage outputs together and publish only a complete successful build. |
| `tests/actscript/ActScriptChecks.csproj` | Standalone executable checks, following the existing ActASM harness. Reference the compiler, assembler and AVM, compile text fixtures, reload the serialized bytes and inspect real CPU state. |
| `tests/actscript/fixtures/` | Version source inputs, target fixture and expected observable values or diagnostics. Include an independent expected address relationship/type-width check when asserting RAM. |
| `ProjectActuate.csproj`, `scripts/dev.ps1` | Exclude `actscript/**/*.cs` and `tests/actscript/**/*.cs` from the Godot project's existing recursive Compile glob. The `tools` tree is already excluded. Add the standalone compiler checks to Test alongside the existing checks. |

This boundary follows the existing ActASM library, CLI and checks. The Godot application needs no compiler project reference for this headless increment. A future host could consume the same compiler API. Component names, ports, robot services, firmware state and ground truth belong outside the library. [Godot project](../../ProjectActuate.csproj) · [ActASM project](../../actasm/ActAsm.csproj) · [Existing checks](../../tests/actasm/Program.cs)

### Work sequence and invariants

1. **Frontend.** Preserve source IDs, offsets, spans, tokens and trivia for diagnostics and later language services. Build an AST for compilation unit, global declaration, main, local declaration, assignment, name, literal, grouping and binary operator. Retain the operation token and statement span on expressions. Reject executable top-level content, unbalanced delimiters, and missing or duplicate main.
2. **Typed HIR.** Bind names to distinct symbol IDs, attach types and storage classes and check definite assignment before each read. Split exact static values from runtime expressions. Preserve spans and distinguish unsupported feature/type from ill-typed input. This slice needs only global and straight-line local scopes. Model type explicitly so later quantities and multiword values do not require changing name binding.
3. **MIR.** Represent main as one basic block with explicit loads, int16 immediates, word add/subtract, stores and a Halt terminator. Keep operand/result identities, source origins, global writes and ordering of memory operations. Verify defined-before-use and widths. Leave room for branches, joins and effectful instructions without adding a scheduler, optimizer or HIR/MIR evaluator.
4. **LIR and layout.** Select concrete machine operations with symbolic addresses and explicit use/def registers and flags, e.g. MOVI, LDWA, ADD/SUB, STWA and HALT. Start with two scratch registers and reusable statically assigned word slots for live locals/temporaries as required. Retire/reuse a slot only when its value is dead. Named globals each receive aligned word storage. Keep global/static storage separate from execution temporaries in the map. Validate byte spans, configured RAM and reservations, including scratch and alignment. The fixture reserves `[254,256)` as a target input. The AVM initializes SP to 254 and enforces no code/data partition; protection of reservations belongs to this layout check. Avoid a frame ABI or allocation framework for a body without calls.
5. **Assembler integration.** Emit deterministic ActASM text using labels, `.word`, `.space`, `.align`, `.entry` and real instructions. A data-first layout demonstrates that entry can differ from zero. Keep the source span and symbolic owner of each emitted line. Call `Assembler.Assemble(path, text, readInclude: null, includeDebug: true)`. Stop on diagnostics or missing `Image` and translate backend locations to originating ActScript spans where available. Resolve retained label addresses from `Image.Debug.Symbols` (`IsLabel`), map instruction/data byte spans through `Debug.Entries`, and check that entry covers the first machine instruction of main. Unattributed layout bytes stay explicitly unattributed. Use `AvmInstructionSet.Definitions` and the real decoder to check emitted coverage and length. No second encoder.
6. **AVMI and symbol sidecar.** Serialize with `ProgramImageFile.Encode`, then decode the stored artifact using `ProgramImageFile.Decode`. Check entry, ISA and dense initial RAM. Save the symbol/address/source map with type widths externally. In the build manifest, associate the source and target identities with hashes of both the encoded image and its canonical map. Check both against the selected build before inspecting a named variable. The existing ActASM CLI selects AVMI by default for `.avm`. CLI comparisons using `.avmi` require explicit `--image`. [Assembler API](../../actasm/Assembler.cs) · [Map types](../../actasm/ProgramImage.cs) · [AVMI format](../../actasm/ProgramImageFile.cs) · [CLI](../../tools/actasm/Program.cs)

## Acceptance fixtures

These are complete proposed source inputs where shown, never reports of completed tests. For RC-001 compile the handover example verbatim.

```text
var result: int16 = 0
main {
    var a = 10
    var b = 20
    result = a + b
}
```

Resolve the binding for global `result`, require a unique two-byte word in a data region at an even address `p`, and check that it lies entirely in RAM outside code/reservations. Create `AvmCpu(256)`, load `decoded.Memory.Span` and `decoded.Entry` through `LoadImage`, then verify Paused, the mapped entry PC and initial word zero. Call `Run()`, then `Execute(4096, 4096)` for this small fixture. Require Halted, a null fault and positive instruction/cycle counters. A unit that runs out of budget fails this fixture. Read `ReadMemory(p)` and `ReadMemory(p+1)` from the CPU and require `1E 00`. Record the resolved address and both observed bytes. The expected value comes from the fixture, independent of compiler IR and machine registers. Also inspect the generated entry path for the requested runtime add/store and absence of an entry CALL or register-only result. [AVM public API](../../avm/AvmCpu.cs) · [Existing assembly-to-RAM precedent](../../tests/actasm/Program.cs)

| Additional first-slice input or action | Acceptance observation |
| --- | --- |
| RC-002, `main {} main {}` on separate lines | Main-count error at the second main, first declaration location available. Also try a file with only `var x: int16 = 0` and expect a missing-main error. |
| RC-003 global portion, following RC-001 | After HALT, call `Reset()` and read the same two bytes before running again. Expect 30, entry PC and fresh counters. Reload the decoded image into that CPU and read zero before running. A separate static-local case belongs with callable functions. |
| RC-016, `var word: int16 = 0` then `main { word = 4660 }` | Live RAM holds `34 12` after HALT. Use decimal source until hex literals are supported. |
| `var sum: int16 = 32767` then `main { sum = sum + 1 }` | Live global is `00 80` on HALT. In the converse fixture initialize to `-32768` and subtract 1, expecting `FF 7F`. RC-005 separately requires unsigned and compound assignment. |
| `var r: int16 = 0` then `main { var t: int16; t = 10 - (5 - 2); R = t }` | One final word 7, case-insensitive global reference, parenthesized subtraction, local first assigned before read. Repeat without parentheses and expect 3. |
| `var x: int16 = 0` then `main { var t: int16; x = t }` | Unassigned-read error at `t`. Change `t` in the declaration to `X` for the no-shadowing diagnostic against the global. |
| `var x: int16 = 32768` then `main {}` | Required literal range error. Separately, `main { var x = 32768 }` reports the unavailable inferred width. |
| `var x: int16 = 0` then `var y: int16 = x` then `main {}` | Required-constant error at the mutable global read. `var y: int16 = 1 + 1` instead gets an unsupported constant-expression diagnostic in this subset. |
| Top-level `x = 1`, missing brace, undeclared destination, `repeat` statement, use of `Drive.Forward(2m)` | Separate files each have a positioned error for top-level execution, syntax, unknown name or unsupported language feature. No executable image is produced. |
| Valid source whose declared globals plus code exceed the fixture target | Target-fit error with required span and limit. |
| Rebuild after a comment-only source change, then supply the previous source map with the new manifest | Identical AVMI bytes are possible. Require the selected build's source and map identity before attributing a RAM value or an instruction to source. Reject the swapped map. |

The diagnostic contract should identify condition, severity, stable code once approved, source span and related declaration/backend location when present. Candidate keys for main count, top-level code, unassigned read, constant range and unsupported feature are recorded with the draft. Distinguish invalid source, unsupported subset, target resource exhaustion and backend/compiler failure. A compile error must produce no deployable output for that build. Check the CLI exit status and diagnostics on these invalid files, and verify that a prior successful output cannot be mistaken for this failed build. [Specification](SPEC.md)

## Reproducibility, costs and regression gate

Build the same checked-in source and processor target twice, including from different absolute checkout paths. Compare normalized ActASM text, exact AVMI bytes, entry and image hash, symbol values, source-relative sidecars and deterministic portions of the report. Record compiler, assembler and ISA versions/identities, source and target content hashes, effective settings, protection and dependencies. For this fixture list no robot services or library dependencies. Normalize compiler-owned path fields to project-relative paths and serialize in a fixed order/encoding. ActASM source maps contain full native paths; retain them locally if needed and omit host-specific path prefixes from canonical output. Do not use wall-clock time, temporary paths or hash-map iteration order to allocate labels. Keep run metadata separate from reproducible build content. [ActASM source path handling](../../actasm/AssemblyReader.cs)

| Metric class | Evidence required in the slice report |
| --- | --- |
| Exact artifact properties | Sum emitted instruction lengths, initialized global bytes, static local/temp storage, alignment/padding/holes, `RequiredSpan`, AVMI file length (14 + span), entry address and target reservations separately. Dense span includes holes. Report used registers and spill/temporary slots. |
| Exact static results for this subset | Inspect emitted LIR/decoded instructions for stack operations and control flow. A straight-line body with no stack instructions has provable zero dynamic stack use. Sum instruction costs on its single successful path from ISA metadata. Keep instruction byte length distinct from cycle count. |
| Measured fixture results | Record initial/final PC, terminal status, live result bytes, retired Instructions/Cycles from the actual AVM. Optionally step a fresh run and sample SP after each retired instruction to report observed high-water (`initial SP − minimum SP`). A final SP alone does not measure maximum use. Fingerprint source, image, target and inputs alongside observations. |
| Estimates and unknowns | Label any bounds that depend on assumed paths, stack depth or input. Record unavailable energy, physical timing and world behavior as unmeasured. Keep host build/run time separate from AVM cycles. |

Run the new standalone checks (proposed command `dotnet run --project tests/actscript/ActScriptChecks.csproj`) and the README commands `.\scripts\dev.cmd -Task Build` and `.\scripts\dev.cmd -Task Test`. Require the existing contract, AVM and ActASM suites plus every scheduled headless simulator invocation. Report commands, versions, suite and fixture counts, failures and skips. Record any graphical check separately. Compare the compiler's library path to a fresh CLI reassembly of its generated ActASM with `--image`, requiring identical encoded bytes. Exercise IR invariants and error paths independently of that byte comparison. A language feature advances to verified only against its approved rules and passing fixtures. Owner review of this evidence closes the proposed increment. [Regression driver](../../scripts/dev.ps1) · [Development commands](../../README.md#build-test-and-edit)

## Conformance backlog and sequencing

Each RC below retains the meaning and expected outcome of the handover. The milestone numbers are candidate **compiler** milestones. A case becomes executable when its syntax, semantics, prerequisites and external oracle have been approved. The source version, target, settings and rule links belong with each fixture. For later optimizations compare real AVM executions under controlled inputs, including ordered IO/status effects, terminal faults, live retained state and explicitly stated timing assumptions. Selected examples alone cannot establish equivalence for all inputs. [Original cases](../../ActScript-Handover/reference-cases/README.md) · [Candidate roadmap](../../ActScript-Handover/IMPLEMENTATION_ROADMAP.md)

| Cases | First useful gate | External oracle or required evidence |
| --- | --- | --- |
| RC-001, RC-002, RC-003, RC-016 | 0.1 | Live word 30, duplicate-main diagnostic, preserved/restored global bytes, little-endian word. Extend RC-003 to static-local persistence with 0.2 or later. |
| RC-004, RC-005 | Typed integer widening increment | Diagnose uint8 = 256 before emission. Mutable uint16 wraps to zero on += 1 in both unoptimized and optimizing builds. Approve narrow conversion/compound-assignment semantics first. |
| RC-006, RC-009, RC-010 | 0.2 control flow/functions | Count zero effectful RHS calls when the left operand is false. Observe repeat indices 0..3 and a single evaluation of count. Reject return with unassigned out parameter. |
| RC-007, RC-008 | 0.3 units/profiles | Observe 2300 base mm for 2m + 30cm under approved representation. Reject PowerRatio to Distance. |
| RC-011, RC-012, RC-013 | 0.3 robot reads/errors | Capture actual bus read count, ordering and checked failure on discard. Build against profiles with/without required gyro. Compare status and payload for NoReturn and valid zero using controlled ABI responses. |
| RC-014 | First operation ownership milestone | Two starts on an exclusive resource produce Busy without replacing the first operation. Observe its ID and terminal result through the actual adapter. |
| RC-015 | 0.4 data layout | Inspect RAM at independent offsets `(x + 12*y) * elementBytes`, using distinct element values and explicit bounds. |
| RC-017 | 0.6 pointers | Test a valid safely arranged address-zero object, independently testing the approved nullable encoding. |
| RC-018 | First slice with SYS and a live value | Execute via the real CPU with a controlled IAvmBus that overwrites all ABI scratch registers. Observe the source value post-SYS in RAM and assert the returned status is handled. |
| RC-019 | 0.8 debugging | Break before the selected PC, compare original image and live code bytes and retired counters, verify safe inspection. |
| RC-020 | Later physical deployment | Observe the transport and hardware with independent limits and separate activation/start. Upload alone must not trigger motion. |

After 0.1, consider (0.2) bool, control flow, call ABI, stack and initial allocation; (0.3) approved units, profiles, typed definitions and robot access; (0.4) aggregates, refs, generics and libraries; (0.5) richer Result, protection, timers and operations; (0.6) cooperative tasks/events, unsafe memory, explicit allocation and inline ASM; (0.7) measured optimizing backends and layout; (0.8) shared language services, symbols, tests and tooling; (0.9) remaining language coverage and stabilization. Each is a separate proposal. Introduce status checks and release semantics with the first exposed robot operation. Blocking motion requires real polling and distinct start/terminal errors. A missing firmware guarantee returns to owner review before exposure. Consider 1.0 only after owner-approved conformance coverage; Studio integration and physical execution have separate project gates.
