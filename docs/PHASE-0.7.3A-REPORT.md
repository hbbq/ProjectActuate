# Phase 0.7.3A · Blocks, Branches & Exits

**Owner accepted the implementation and verification results.** F73-A1 through A6 and their variants passed. The Slice A execution harness ran 26 cases on serialized AVMI and checked 25 positioned source diagnostics. Thirteen malformed MIR graphs were rejected before emission. All 46 numeric reference cases and all three accepted measurement files reproduced. The later authorization covers B through F as one increment. [Approved specification](actscript/SPEC.md) · [Executable cases](../tests/actscript/BlockChecks.cs) · [Roadmap](ROADMAP.md)

## What executes

The parser recognizes lexical blocks, braced if/else if/else statements and optionally guarded return/halt in main. It looks across newlines and comment trivia for an attached else and restores the statement boundary if there is none. A semicolon ends the statement. Binding checks every arm and every statement following an exit. HIR retains the block tree, conditions, declarations, assignments, scope IDs and exit kinds. The compiler assigns symbol IDs in declaration order. It removes names at scope exit, so siblings can reuse spelling while retaining distinct symbols and slots. Each stored local has a deterministic slot. A declaration without an initializer emits no machine store. [Parser](../actscript/Parser.cs) · [Binding](../actscript/Frontend.cs) · [HIR](../actscript/Hir.cs)

MIR now has an entry block, stable block IDs, predecessor lists and explicit jump, test or terminal instructions. Typed block parameters associate each incoming value with its predecessor. Existing short-circuit expressions use this representation, including an explicit RHS-to-join edge that falls through in machine layout. LIR still uses the accepted numeric instruction sequences. A statement test consumes a complete bool expression, tests its value and branches to the selected arm. Return, explicit halt and falloff carry their own exit kind through MIR, LIR and the external map. All three execute the existing HALT opcode. [MIR construction](../actscript/Mir.cs) · [Graph and verifier](../actscript/MirGraph.cs) · [Machine lowering](../actscript/Lir.cs)

**Definite assignment.** Only structurally reachable source proceeds from typed HIR to executable MIR. Both outcomes of every conditional survive, including a literal test. An unguarded exit ends its path. A conditional ends all paths only when every arm and the else do so. The graph analysis seeds initialized globals at entry, intersects reachable predecessors, kills local facts at declaration/scope exit and adds a fact after a successful store. A worklist converges before reads are checked. A fault has no continuation through the store. Straight-line numeric input also retains the original earliest-read diagnostic during binding. The same verified graph serves the public frontend and the compiler CLI.

Dead source still undergoes lexical, name, type, mutability and required-constant checks. For example, an explicitly typed local can be mentioned after an unconditional exit without an assignment diagnostic. An inferred self-initializer there still lacks a type. The parser accepts 128 nested blocks including main and reports ACT-SYNTAX-LIMIT at the 129th opening brace. This is a tested compiler capacity limit. [Reference oracles](actscript/CONTROL-FLOW-REFERENCE-CASES.md) · [Frontend checks](../tests/actscript/BlockChecks.cs)

## Reference results

The table gives live int16 r bytes in increasing address order. Each set of guard inputs reused one serialized image. Terminal addresses are the addresses of the executed HALT instructions, captured from the matching map. The processor advances PC past HALT. Counts are retired instructions / AVM cycles from entry. All listed runs used zero stack.

| Case and input | Live r | Terminal site | Measured instructions / cycles |
| --- | --- | --- | --- |
| A1 nested if, (g,h) = TT / TF / FT / FF | `0B 00` / `0C 00` / `0D 00` / `0E 00` | Falloff 006A | 19/24, 18/23, 18/23, 17/22 |
| A2 assigned arm or terminal else, g = T / F | `07 00` / `00 00` | Falloff 002B / return 0022 | 12/16, 7/8 |
| A3 sibling int16 locals t and T | `05 00` | Falloff 0034 | 13/21 |
| A4 guarded exits, (g,h) = TT / TF / FT / FF | `03 00` / `03 00` / `04 00` / `05 00` | Halt 001D twice / return 0037 / falloff 0040 | 9/11, 9/11, 17/21, 19/24 |
| A5 unconditional halt before an unassigned read | `00 00` | Halt 0004 | 1/1 |
| A6 A1 with multiline comments and newlines before each else | Same four values as A1 | Falloff 006A | 19/24, 18/23, 18/23, 17/22 |

A1 and A6 traces read g once, then the h belonging to the selected test, and executed exactly one arm assignment and one result write. A2 rejected both the missing-else version and its literal-true variant with ACT-UNASSIGNED at the final x, related to its declaration. A3 rejected the escaped sibling name and a forward local reference with ACT-NAME. Global R/r shadowing and a same-scope t/T collision produced ACT-SHADOW with both source locations.

A5 rejected the dead unknown name and invalid bool assignment, an integer condition, a valued return and non-bool exit guards. A dead required zero division still reported ACT-CONST-DIVZERO, and an update to a dead let reported ACT-IMMUTABLE. A healthy return guard that evaluates false continues to the next statement. A divide-by-zero in a return guard instead faulted at the source slash and preserved the preceding r=2. A6 rejected an intervening semicolon at the unattached else on line 5, column 1, and rejected missing braces in either arm. A build with only an uninitialized local in a nested block emitted a single HALT. [Fixtures and diagnostics](../tests/actscript/BlockChecks.cs)

## Generated code and resource evidence

The following contiguous excerpt is from the CLI's A4 ActASM. The bool load and normalization use the accepted numeric sequence. At 001D the HALT maps to the `halt` keyword. The analogous second guard maps its HALT to `return` at 0037. The final HALT maps to main's closing brace at 0040.

```asm
LDBA R0, binding_1
NEG R0
SBC R0, R0
NEG R0
TEST R0, R0
JZ block_1
block_2:
HALT
block_1:
MOVI R0, 4
STWA R0, binding_0
```

| Image | Global / local / padding / scratch bytes | Code / payload / AVMI bytes | Static instructions | Proven upper bound, instructions / cycles |
| --- | --- | --- | ---: | ---: |
| A1 and A6 | 4 / 2 / 0 / 0 | 101 / 107 / 121 | 32 | 19/24 |
| A2 | 3 / 2 / 1 / 0 | 38 / 44 / 58 | 13 | 12/16 |
| A3 | 2 / 4 / 0 / 0 | 47 / 53 / 67 | 13 | 13/21 |
| A4 | 4 / 0 / 0 / 0 | 61 / 65 / 79 | 21 | 19/24 |
| A5 | 2 / 2 / 0 / 0 | 1 / 5 / 19 | 1 | 1/1 |
| Wide arithmetic in alternative arms | 9 / 0 / 1 / 12 | 446 / 468 / 482 | 124 | 1,169/1,838 |

The small target has 256 bytes with two reserved at the top. A4 leaves 189 free bytes. The wide target has 4,096 bytes with two reserved and leaves 3,626 free in this fixture. Both have a zero-byte stack budget. The backend checks assembled instruction boundaries, targets, operands, slot widths, entry and dense layout. Source-flow map schema 3 adds stored locals with symbol/scope IDs, addresses, widths and source spans. Resource schema 4 distinguishes exact footprint, straight-line costs where applicable, and proven bounds. Legacy inputs retain their resource schemas 2 and 3. [Backend](../actscript/Backend.cs) · [External report fields](../actscript/Emission.cs)

**Bound calculation.** At every HALT the remaining cost is zero. At a conditional branch take the greater successor cost separately for instructions and cycles. An unconditional jump takes the target cost. Add the current instruction once. A potentially faulting instruction can terminate earlier. Private arithmetic kernels retain their checked initializer, latch, counter integrity and per-pass proof. Bounds assume entry at the image entry point, ISA 1.1 timings and no external mutation of executing code, PC or working registers. The test harness independently decoded the serialized bytes, accumulated costs forward to every terminal and expanded the private counted loops. [Compiler analysis](../actscript/PathCosts.cs) · [Independent path checks](../tests/actscript/ProcessorExecutionChecks.cs) · [Kernel checks](../tests/actscript/KernelTraceChecks.cs)

The wide fixture put uint32 multiplication and division in different arms following a short-circuit condition. Multiplication occupied 98 code bytes with a single-site bound of 740 instructions / 1,190 cycles. Division occupied 156 bytes with a bound of 1,129 / 1,775. Each kernel that entered its body ran 32 passes. On the same image, the multiply path stored 4,294,836,225 and returned after 651 / 1,026. The successful division path preserved 65,535 and halted after 973 / 1,502. A zero divisor faulted at the mapped `/=` before any division pass or destination write, after 20 / 31. These are whole-run measurements. [Wide branch fixture](../tests/actscript/BlockChecks.cs)

## Verifier and publication checks

- Thirteen invalid schedules exercised missing/interior terminators, unknown targets, duplicate block IDs, a non-bool branch, a non-dominating definition, a wrong edge type, a missing predecessor argument, forward value use, a detached block, a malformed short-circuit bypass, mismatched arithmetic operands and an out-of-range constant. Each failed in the graph verifier before LIR or ActASM emission. [Verifier cases](../tests/actscript/BlockChecks.cs)
- Two absolute directories produced identical ActASM, AVMI, source map, report and manifest. Independent ActASM CLI reassembly with `--image` reproduced the complete branch image. Loading that file and using the published map produced r=4 at halt and r=9 at return on alternate inputs. Mismatched source, target, image and map failed identity checks. The recorded assembly and report hashes matched their files.
- The publication fixture had an exact-fit span of 59 bytes. One additional reserved byte produced ACT-TARGET-FIT. A structurally unassigned read also failed publication. Each failure cleared the deployable selection, and restoring valid inputs recovered the original snapshot. [CLI publication tests](../tests/actscript/CliChecks.cs)

## Compatibility and regression results

RC-001 retained its 52-byte image, `1E 00` result and 9/14 execution. The mixed-storage and native short-circuit binary controls retained their accepted SHA-256 values and path observations. N72-01–46 passed. Each B/C/D run formatted its measured rows and compared their UTF-8 bytes against the accepted file. Separate CSV exports gave the following hashes. [Accepted binary controls](PHASE-0.7.2C-REPORT.md) · [Numeric reference cases](actscript/numeric-reference-cases.json)

| Accepted file | Reproduced rows | SHA-256 |
| --- | ---: | --- |
| [Native operators](actscript/PHASE-0.7.2B-MEASUREMENTS.csv) | 353 | `93ba3f15ac729467e5cbc220e2e546092617da04fd1213a0988d08434f61ed32` |
| [Wide values](actscript/PHASE-0.7.2C-MEASUREMENTS.csv) | 425 | `72214ea44e733f13c34081b6de61ee460f316afd542f28a30b3bf73017b31a49` |
| [Wide arithmetic](actscript/PHASE-0.7.2D-MEASUREMENTS.csv) | 287 | `631d705ce9797c5ed357a17e83b1b2492dc04fa51e0ed796bd3c9299c68c5e9e` |

The standalone compiler CLI build and Godot application build both completed with zero warnings and zero errors. The driver exited 0 after the standalone contract, AVM (117 golden vectors), ActASM and ActScript suites and all seven scheduled **headless** runs. Physics, firmware, contract, AVM and ActASM passed at 60 fixed FPS. Sensors passed at 30 and 120. Godot logged startup errors opening its user log and reading the Windows root certificate store. All success markers were present. Graphical and physical-hardware checks were outside this slice. [Development commands](../README.md#build-test-and-edit) · [Regression driver](../scripts/dev.ps1)

### Reproduction

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
.\scripts\dev.cmd -Task Test
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --slice-b-measurements .tools/verify-073a-b.csv
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --slice-c-measurements .tools/verify-073a-c.csv
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --slice-d-measurements .tools/verify-073a-d.csv
```

## Owner review and remaining issues

The owner accepted Slice A and its tested 128-block implementation limit. Subsequent authorization covers B through F in one assignment. The compiler emits through ActASM, the existing assembler and AVMI v1 to AVM-16 ISA 1.1. Firmware, Robot ABI 1.0, Robot Contract 1.0 and host release behavior retain their existing contracts. F8 uses a mapped InvalidRangeStep HALT. SOURCE-01, future protection profiles, deferred numeric features, aggregate iteration and ordinary functions remain open. [Issue register](actscript/OPEN-ISSUES.md) · [Phase decisions](PHASE-0.7.3-PROPOSAL.md)
