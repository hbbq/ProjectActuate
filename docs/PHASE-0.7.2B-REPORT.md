# Phase 0.7.2B · Native Operators

**Owner accepted** the implementation and per-execution measurements before authorizing Slice C. The results below record the verified Slice B baseline.

**Verified results at submission.** N72-16 through N72-31 all passed. Eight reached HALT, four raised the expected processor fault, and four produced the expected compile diagnostic. The native-operator harness recorded 353 executions of serialized AVMI, including alternate inputs to the same image. All 15 Slice A reference cases passed again. [Per-execution measurements](actscript/PHASE-0.7.2B-MEASUREMENTS.csv) · [Reference cases](actscript/numeric-reference-cases.json)

## Accepted baselines

The owner accepted Slice A on its implementation and verification report. The following two binary controls were reproduced on the 256-byte processor target, with two reserved bytes and a zero-byte stack budget.

| Control | AVMI SHA-256 | Code / payload / AVMI bytes | Live result after HALT | Retired / cycles |
| --- | --- | --- | --- | --- |
| Original RC-001 at `fde97aa` | `56462d6cd022ff5dadfc722bda52ad5e41a0a40821f265e22b4822a120a54aa1` | 32 / 38 / 52 | Entry 0006, final PC 0026, `1E 00` at 0000 | 9 / 14 |
| Accepted Slice A mixed storage | `6f7569d96fb7fb9aa3a9415b24fa5ea040c96419512a3511e212783f3ccfdc42` | 49 / 63 / 77 | Raw bool `02`, typed copy `01`, signed result `81 FF` | 15 / 21 |

RC-001 used two global bytes, four local bytes, zero scratch and zero stack, leaving 216 free. Reset preserved 30 and reload restored zero. The mixed fixture used nine global bytes, two local bytes, three padding bytes and zero scratch or stack. Its raw bool sweep again covered 00–FF. The manifest identifies the current compiler module. Source maps and resource reports now declare schema 2. [Foundation control](PHASE-0.7.1-REPORT.md) · [Accepted Slice A report](PHASE-0.7.2A-REPORT.md)

## Operator semantics and implementation

The approved rules were recorded before implementation. During verification the owner resolved the discrepancy between the precedence example and the shift-count rule. A signed count must be a nonnegative literal or named const. The compiler rejects `1 << (2 + 1)` with ACT-TYPE, including in a required initializer. `1 << (uint16(2) + 1)`, its unparenthesized equivalent, and `1 << n` for `const n = 2 + 1` each yielded int16 8. This preserves the Slice A evaluation modes. [Specification](actscript/SPEC.md) · [Corrected precedence table](actscript/NUMERIC-OPERATORS.md) · [Issue disposition](actscript/OPEN-ISSUES.md)

| Operation | Operand, intermediate and storage behavior |
| --- | --- |
| Multiply, divide, remainder | Arithmetic computes in the common type covering both input ranges, at least 16 bits. Native MUL supplies the low word. DIV/MOD or SDIV/SMOD follows the bound signedness. Runtime int16 MIN / −1 wraps to MIN and MIN mod −1 yields zero. Required quotient overflow diagnoses. The evaluator computes products using sufficient host precision before checking the source result width. |
| Arithmetic compound updates | Convert the RHS safely to target storage type, promote both operands, compute once, then write back the target-width low bits. Two int8 values multiply, divide or take remainder in int16. Thus −128 divided by −1 yields int16 128 and an int8 `/=` stores −128. An int8 `mod=` at those inputs stores zero. A zero divisor faults before any destination store. |
| Integer and bool comparisons | Integer CMP uses the common arithmetic type. Signed order uses N/V and unsigned order uses carry/no-borrow, with Z for equality. The result is a canonical bool. Bool permits equality/inequality with bool. A native mixed operation whose common type is int32 diagnoses the required deferred width. |
| Bitwise and shifts | Binary bitwise operators, including compound forms, require the same width and signedness after direct literal adaptation. Complement preserves operand width. Shifts and their updates retain the left type. Selection compares the entire unsigned count against 8 or 16 before using a native shift. Oversized counts produce zero or arithmetic sign fill. Even a direct count of 18446744073709551615 selects the overshift result without a wide runtime value. |
| Logical expressions | Logical operands are strict bools. The binder validates both arms. Required evaluation visits only the selected arm for and/or, and charges only visited nodes to the per-initializer budget. In ordinary expressions, the AVM executes the reached path. Eager xor evaluates both operands from left to right. |

The lexer recognizes shift punctuation and adjacent case-insensitive `mod=`. The iterative parser implements the approved precedence and left associativity, including equality binding tighter than `not`. Typed HIR carries complete operator spellings, operand types, result type and source span. Ordinary execution uses the existing assembler and AVM, including when both operands of a runtime divide are literals. [Parser](../actscript/Parser.cs) · [Typing and compound updates](../actscript/BindingExpressions.cs) · [Required evaluator](../actscript/ConstantEvaluator.cs)

MIR adds private RHS and join blocks, conditional edges and a typed merge with a value from each predecessor. LIR can keep the bypass value in the result register and spills an outer live value before branching if the RHS needs that register. It checks predecessor, type and evaluation depth at each logical merge. Comparisons and shift guards use internal instruction labels. The backend resolves each label against ActASM's actual symbols and verifies the intended decoded instruction boundary. The published map records branches' source spans and private target addresses, with the type and physical register for a joined result. [MIR](../actscript/Mir.cs) · [Registers and joins](../actscript/Lir.cs) · [Native selection](../actscript/NativeOperators.cs) · [Assembler and map checks](../actscript/Backend.cs)

## One image, three measured paths

N72-20 assigns `r = gate and (7 / den == 1)`. The published AVMI has SHA-256 `adef834307e0972f29f874924e709441220c36f97bf66ce1f2bc6f88fcf5a034`. Its static layout is four global bytes, one padding byte, 51 code bytes, 56 payload bytes and a 70-byte file. It has 16 encoded instructions, 198 free RAM bytes and no scratch or stack. Each run below loaded those same bytes. Inputs for the second and third runs were changed while paused at entry.

| Gate / divisor | Terminal state | Final PC (hex) | Live `r` | Retired | Cycles |
| --- | --- | --- | --- | ---: | ---: |
| false / 0 | HALT, divide PC unvisited | 0038 | 00 | 8 | 10 |
| true / 0 | DivisionByZero | 001E | 01 (prior value) | 8 | 10 |
| true / 14 | HALT, division and comparison executed | 0038 | 00 | 16 | 21 |

Selected instructions from the published listing show both paths. At 0033 the map records the short-circuit merge and the comparison merge, each supplying bool in R0.

```text
PC    Machine bytes  Instruction
0010  38 00 00       TEST R0, R0
0013  41 33 00       JZ 0x0033
0016  11 00 07 00    MOVI R0, 7
001A  17 01 02 00    LDWA R1, 0x0002
001E  2A 00 01       SDIV R0, R1
0021  11 01 01 00    MOVI R1, 1
0025  37 00 01       CMP R0, R1
0028  11 00 01 00    MOVI R0, 1
002C  41 33 00       JZ 0x0033
002F  11 00 00 00    MOVI R0, 0
0033  18 00 04 00    STBA R0, 0x0004
0037  01             HALT
```

Schema 2 reports exact artifact sizes and `staticInstructionCount` for every build. The legacy `instructions` and `cycles` fields contain exact single-path values only where the emitted program has no branches or potentially faulting division/remainder. Otherwise they are null. The measurements CSV records the observed retired count, architectural cycles, terminal state and PC, reserved scratch, distinct scratch bytes accessed and observed stack high-water for each named B execution. All 353 runs used zero stack. The nested shift/spill fixture reserved and accessed six scratch bytes. Wall-clock performance and energy were unmeasured. [Report schema](../actscript/Emission.cs) · [Execution and resource audit](../tests/actscript/NativeOperatorChecks.cs)

## Reference results

PCs in this table are hexadecimal. Result bytes are in ascending live RAM address order. Diagnostic positions are one-based line and column.

| Case | Outcome | Terminal PC or diagnostic position | Static / retired / cycles |
| --- | --- | --- | --- |
| N72-16 | HALT. Signed quotient `FE FF`, remainders `FF FF` and `01 00` | 0038 | 13 / 13 / 26 |
| N72-17 | HALT. MIN / −1 gave `00 80`, remainder `00 00` | 0025 | 9 / 9 / 17 |
| N72-18 | ACT-CONST-RANGE on required quotient | 1, 25 | — |
| N72-19 | DivisionByZero. Destination retained `11 00`, earlier marker store retained `01 00` | 0016 | 7 / 4 / 6 |
| N72-20 | HALT. False and skipped divide, result `00` | 0038 | 16 / 8 / 10 |
| N72-21 | DivisionByZero. True and reached divide, destination retained `00` | 001E | 16 / 8 / 10 |
| N72-22 | HALT. True or skipped divide, result `01` | 0038 | 16 / 8 / 10 |
| N72-23 | DivisionByZero. Eager xor reached divide, destination retained `01` | 001F | 17 / 7 / 10 |
| N72-24 | HALT. Required short-circuit initializer supplied `00` in the image | 0002 | 1 / 1 / 1 |
| N72-25 | ACT-TYPE on non-bool in skipped arm | 2, 22 | — |
| N72-26 | HALT. Byte overshifts gave `00` and `FF` | 0050 | 22 / 22 / 26 |
| N72-27 | ACT-TYPE on dynamic signed count | 3, 17 | — |
| N72-28 | HALT. Boolean precedence gave `01` | 0037 | 16 / 12 / 13 |
| N72-29 | HALT. Byte complement and XOR gave `F3` | 001C | 8 / 8 / 11 |
| N72-30 | DivisionByZero on ordinary literal-only divide. Destination retained `11 00` | 000A | 5 / 2 / 2 |
| N72-31 | ACT-CONST-DIVZERO on reached required remainder | 1, 20 | — |

The harness stepped each executable case from the serialized entry and checked its bytes against a separately reassembled image. For faults it compared the failing PC, registers, flags, SP and RAM to their pre-instruction state and verified that the processor charged no instructions or cycles for the failed step. Additional checks covered all 16 ordered integer-type pairs, boolean truth tables, eager left-fault ordering, nested joins, raw unsigned counts, signed extension, every compound spelling and byte canaries. A successful CLI build followed by invalid B source cleared the deployable selection. A corrected retry restored it. Two different checkout paths produced identical artifacts with matching source, map and target identities. [Operator cases](../tests/actscript/NativeOperatorCases.cs) · [CLI checks](../tests/actscript/CliChecks.cs)

## Reproduction and owner gate

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
dotnet run --project tests/actscript/ActScriptChecks.csproj -- --slice-b-measurements .tools/phase072b-measurements.csv
.\scripts\dev.cmd -Task Test
```

All four standalone suites passed, including 117 AVM golden vectors. All seven scheduled headless Godot runs reached their completion markers: physics, sensors at 30 and 120 fixed FPS, firmware, robot contract, AVM and ActASM. The application build reported zero warnings and zero errors. Godot emitted startup log-file and Windows root certificate store errors. The test driver exited 0. Graphical and physical-hardware checks were outside the phase. [Regression driver](../scripts/dev.ps1)

SOURCE-01 and future protection-profile behavior remain open. The fault probes verify the observable short-circuit rule on the processor. The handover's RC-006 effectful-function example still requires ordinary functions. The compiler continues to target AVM-16 ISA 1.1 and AVMI v1 independently of Godot, robot hardware and firmware. C's wide storage and arithmetic and D's wide multiply/divide remain at their owner gates. [Feature register](actscript/contracts.json) · [Roadmap](ROADMAP.md)
