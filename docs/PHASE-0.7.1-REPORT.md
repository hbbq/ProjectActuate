# Phase 0.7.1 · ActScript Compiler Foundation

**Owner accepted compiler milestone 0.1** on the reported implementation and verification results. On the existing AVM-16, the serialized RC-001 program entered main at `0x0006`, halted at PC `0x0026` after 9 instructions and 14 cycles, and left **`1E 00` (30)** in the two live RAM bytes for `result`. CPU reset preserved 30. Reload restored the initializer, zero. The same observation succeeded from the files published by the CLI. [Source fixture](../tests/actscript/fixtures/result.act) · [Processor fixture](../tests/actscript/fixtures/processor.json)

## Specification and implementation

Before implementation, the approved slice and preliminary reserved spellings were recorded in the specification and structured register. The parser accepts three active keywords and reserves 72 deferred spellings case-insensitively. Reservation diagnoses unsupported syntax and protects names for later review. It does not specify their eventual behavior. The handover remains the approved working basis for this slice. SOURCE-01 remains open for comparison with the original conversation. [Specification and keywords](actscript/SPEC.md) · [Feature register](actscript/contracts.json) · [Approved scope](actscript/FIRST-SLICE.md)

| Stage | What this milestone implements |
| --- | --- |
| Source → AST | One UTF-8 file. Lossless tokens preserve spelling, offsets, line endings and comment trivia. Newlines in block comments retain their separator behavior. The parser builds declarations, main, assignments, arithmetic and grouping. Expression parsing uses an explicit stack. [Lexer](../actscript/Lexer.cs) · [Parser](../actscript/Parser.cs) |
| AST → typed HIR | Bind globals before main and locals in declaration order. Distinct symbol IDs carry storage class, int16 type and source span. Check literal range, visible-name collisions and definite assignment. A global initializer contributes one literal word to the image. An executable addition remains a runtime operation even with literal operands. [Binder](../actscript/Frontend.cs) · [HIR](../actscript/Hir.cs) |
| HIR → MIR → LIR | One ordered MIR block contains int16 values, explicit loads/stores and a HALT terminator. LIR names registers, flag clobbers and symbolic storage. Left-to-right evaluation uses R0/R1 and reuses static spill words for deeper expressions. Each declared variable has a word slot in this implementation. Locals receive no hidden initialization instructions. [MIR](../actscript/Mir.cs) · [LIR](../actscript/Lir.cs) |
| LIR → ActASM → AVMI | Emit data first and a separate entry label. Check required span against installed RAM and reservations, call the existing assembler and resolve global addresses from its symbol table. Check emitted bytes through the real decoder, instruction/operand agreement, image coverage and initial global values. Encode with ProgramImageFile and check the decoded entry and payload. [Backend](../actscript/Backend.cs) · [Compiler API](../actscript/Compiler.cs) |
| Artifacts and execution | Source spans and inferred storage locations join to ActASM line and byte ranges in an external map. The compiler publishes the assembly, AVMI, map, resource report and manifest. Executable fixtures load the decoded image into AvmCpu, run with a bounded budget and inspect live state. [Provenance](../actscript/Artifacts.cs) · [CLI](../tools/actscript/Program.cs) · [Tests](../tests/actscript/Program.cs) |

The compiler library references ActAsm and uses its AVM dependency. Neither the compiler nor the CLI references Godot, the robot contract or firmware. The Godot project excludes the new standalone sources. ISA 1.1 and AVMI v1 supply the machine and image semantics. Robot ABI 1.0 and Robot Contract 1.0 remain the separate reference baselines. This fixture has no host calls or linked library routines.

## Executed primary fixture

The source assigns `10 + 20` through two locals to the retained global. The compiler named the three data words and ActASM resolved their addresses. The image and map were published as separate files. The checks verified the selected source, target, AVMI and map against the manifest before using the published global address.

```asm
.entry as_main
.align 2
binding_0: .word 0
binding_1: .space 2
binding_2: .space 2
as_main:
MOVI R0, 10
STWA R0, binding_1
MOVI R0, 20
STWA R0, binding_2
LDWA R0, binding_1
LDWA R1, binding_2
ADD R0, R1
STWA R0, binding_0
HALT
```

| PC (hex) | Machine bytes (hex) | Live decode |
| --- | --- | --- |
| 0006 | 11 00 0A 00 | MOVI R0, 0x000A |
| 000A | 19 00 02 00 | STWA R0, 0x0002 |
| 000E | 11 00 14 00 | MOVI R0, 0x0014 |
| 0012 | 19 00 04 00 | STWA R0, 0x0004 |
| 0016 | 17 00 02 00 | LDWA R0, 0x0002 |
| 001A | 17 01 04 00 | LDWA R1, 0x0004 |
| 001E | 20 00 01 | ADD R0, R1 |
| 0021 | 19 00 00 00 | STWA R0, 0x0000 |
| 0025 | 01 | HALT |

| Metric class | RC-001 result |
| --- | --- |
| Exact artifact sizes | 32 code bytes, 2 global bytes, 4 local bytes, 0 temporary bytes, 0 padding/gap bytes. Dense initial RAM span 38 bytes. AVMI header 14 bytes, total file 52 bytes. AVMI SHA-256 `56462d6cd022ff5dadfc722bda52ad5e41a0a40821f265e22b4822a120a54aa1`. |
| Exact target layout | 256 installed RAM bytes. Global `[0,2)`, locals `[2,6)`, code `[6,38)`, 216 free bytes, upper 2 bytes reserved. Stack budget 0. The emitted path uses R0 and R1, with no spills or stack operations. |
| Exact path cost | 9 decoded instructions and 14 architectural cycles on the single path from entry through HALT. |
| Measured execution | Paused at entry on load. Halted without fault. 9 instructions retired, 14 cycles charged. RAM at address 0 changed from `00 00` to `1E 00`. SP high-water use was 0 bytes on a fresh instruction-stepped run. |
| Estimates and unavailable measurements | This straight-line fixture needs no estimated path length or stack depth. Host performance, energy and physical timing were unmeasured. |

## Verification

The standalone checks passed RC-001, RC-002, RC-003 (globals) and RC-016. The fixture table supplied 12 additional executable programs including RC-016, and 23 negative programs including RC-002. Separate checks exercised every registered keyword, the compiler stages, capacity, artifact identity and publication. [Source and expected outcomes](../tests/actscript/fixtures/cases.json) · [Stage checks](../tests/actscript/CompilerStages.cs) · [CLI checks](../tests/actscript/CliChecks.cs)

| Check | Observed outcome |
| --- | --- |
| Signed bounds | Both endpoints loaded correctly. Runtime `32767 + 1` produced `00 80` and `-32768 - 1` produced `FF 7F`. Explicit out-of-range literals diagnosed. Inferring a wider integer diagnosed unsupported width. |
| Parsing and assignment | `10 - (5 - 2)` yielded 7 and `10 - 5 - 2` yielded 3. Case-insensitive references, CRLF, comments, continuation and globals following main passed. Shadowing, missing/duplicate main, unassigned reads, forward local references, invalid names and malformed syntax produced positioned diagnostics. |
| Unsupported constructs and literal globals | Wider types, loops, robot calls, multiplication and nested block comments diagnosed. A mutable global read in a global initializer and an unsupported constant expression had distinct diagnostics. All 75 active/deferred spellings were rejected as binding names. |
| IR, layout and byte order | Verified source trivia, typed symbols, ordered MIR stores, value definitions, LIR register/flag use and actual deep-expression spill/reload. The deep fixture yielded 6. The endian fixture wrote `34 12`. Retaining 126 globals plus HALT fit in 253 bytes. The next word required 255 bytes and was rejected against the 254-byte image limit. |
| Determinism and provenance | All five published files matched byte-for-byte across distinct absolute source, target, working and output directories using the same tool binaries. A library rebuild under Turkish culture matched. A comment-only edit preserved image bytes while changing the source map and manifest. Mismatched source, map, image or target failed verification. |
| Independent assembly | The ActASM library and a separate ActASM CLI process reassembled the compiler's assembly. Explicit `--image` produced identical AVMI. Loading the published file and using the published map reproduced 30 in RAM. |
| Failed builds and retry | A failed source, malformed target, invalid installed RAM and invalid UTF-8 each returned an error with no current build. A successful retry selected the same complete snapshot. A competing writer could not acquire the output lock or alter the selected snapshot. |

The CLI stages files under the output directory, publishes a complete build under the manifest SHA-256 and atomically updates `actscript.current.json`. A build is selectable only in state `success`. Earlier snapshots remain individually addressable. Input identity uses the logical filename and UTF-8 source text (an optional transport BOM is stripped), normalized effective target settings, and the versions and module identities of the compiler, assembler and processor. The report and map also have content hashes. These checks associate artifacts with a selected build. [Build and failure paths](../tools/actscript/Program.cs)

### Commands and regressions

Ran the standalone compiler checks and the repository's README build/test commands on Windows with .NET SDK 10.0.401 and Godot 4.7.2 .NET. The CLI build was also exercised directly on the checked-in source and processor target.

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
dotnet run --project tools/actscript/ActScriptCli.csproj -- build tests/actscript/fixtures/result.act --target tests/actscript/fixtures/processor.json -o .tools/actscript-output
dotnet run --project tests/actscript/ActScriptChecks.csproj
.\scripts\dev.cmd -Task Build
.\scripts\dev.cmd -Task Test
```

The CLI command leaves a successful snapshot under `.tools/actscript-output/`. Final build and test commands exited 0. The application build reported zero warnings and zero errors. All four standalone suites passed, including the 117 AVM golden vectors and ActASM's 59 instruction encodings and 14 original demo comparisons.

| Headless scene | Fixed render FPS | Result |
| --- | --- | --- |
| PhysicsSmoke | 60 | Passed |
| SensorSmoke | 30 and 120 | Both runs passed |
| FirmwareSmoke | 60 | Passed |
| ContractSmoke | 60 | Passed |
| AvmSmoke | 60 | Passed |
| ActAsmSmoke | 60 | Passed |

All seven scheduled headless invocations reached their completion markers. Godot again printed log-file open/rotation and Windows root certificate store errors during startup. No suite was skipped. No graphical or physical hardware check ran in this phase.

## Remaining issues and owner gate

The ordinary function ABI, wider integer promotions, broader constant evaluation, units, robot profiles/operations and error ownership retain their individual approval gates. The 0.1 layout keeps globals addressable for observation and assigns storage to locals. Future allocation and optimization rules have no obligation to preserve this particular layout. The single-file canonical name, processor JSON and build artifacts describe milestone 0.1. Richer profiles and cross-module identities remain deferred. [Updated issue register](actscript/OPEN-ISSUES.md) · [Roadmap](ROADMAP.md)

**Accepted baseline:** `fde97aa`. SOURCE-01 remains open for later historical reconciliation. Phase 0.7.2 is at the proposal stage. [Numeric types and expressions proposal](PHASE-0.7.2-PROPOSAL.md)
