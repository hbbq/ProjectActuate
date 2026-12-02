# Phase 0.7.2C · Wide Values

**Owner accepted** the implementation and per-execution measurements before authorizing Slice D. Results below record the verified Slice C baseline.

**Verified results at submission.** All ten reference cases N72-32 through N72-41 met their expected outcomes. Eight halted with the specified bytes in live AVM RAM and two produced positioned compiler diagnostics. The wider suite recorded 425 executions of 213 distinct serialized AVMI images. There were 424 halts and one expected native division fault. [Per-execution measurements](actscript/PHASE-0.7.2C-MEASUREMENTS.csv) · [Reference cases and source](actscript/numeric-reference-cases.json)

## Scope and compatibility

The owner accepted the B implementation and its measurements. Before implementing C, the specification and registers recorded the four additional integer types, storage and conversion rules, supported operators, the additional target, and the gate on D. The 4,096-byte processor-only fixture reserves the top two bytes and has a zero-byte stack budget. The compiler still targets AVM-16 ISA 1.1 and AVMI v1 through the existing ActASM assembler. Robot ABI 1.0, Robot Contract 1.0, firmware and Godot retain their existing contracts. [Specification](actscript/SPEC.md) · [Feature register](actscript/contracts.json) · [Wide target](../tests/actscript/fixtures/processor-wide.json)

| Accepted control on the 256-byte target | AVMI SHA-256 | Code / payload / AVMI bytes | Live result and measured cost |
| --- | --- | --- | --- |
| Foundation RC-001 | `56462d6cd022ff5dadfc722bda52ad5e41a0a40821f265e22b4822a120a54aa1` | 32 / 38 / 52 | RAM `1E 00`, 9 retired / 14 cycles. CPU reset preserved 30 and reload restored zero. |
| A mixed storage | `6f7569d96fb7fb9aa3a9415b24fa5ea040c96419512a3511e212783f3ccfdc42` | 49 / 63 / 77 | Raw bool `02`, typed copy `01`, signed result `81 FF`, 15 retired / 21 cycles. |
| B short circuit N72-20 | `adef834307e0972f29f874924e709441220c36f97bf66ce1f2bc6f88fcf5a034` | 51 / 56 / 70 | The bypass halted at 8 / 10. The taken zero-divisor input faulted at 8 / 10. The taken nonzero input halted at 16 / 21. |

The ordinary suite compares all 353 regenerated B measurement rows with the accepted CSV, including its SHA-256. All matched. Source that previously required an unavailable wide type now binds and executes when its operators fall within C. A wide `*`, `/` or `mod` still diagnoses ACT-UNSUPPORTED-WIDTH at the operator, including in compound updates and skipped boolean operands. Manifests identify the current compiler module. Builds from different absolute paths produced identical files for this compiler version. [Accepted B measurements](actscript/PHASE-0.7.2B-MEASUREMENTS.csv) · [Publication checks](../tests/actscript/CliChecks.cs)

## Representation and code generation

The AST preserves numeral syntax. Binding keeps mathematical values through contextual typing. Required evaluation uses a host Int128 accumulator, which covers all exact intermediate sums, differences and negations in this slice. HIR and MIR carry one typed value per expression. The default signed literal ladder ends at int64, and an explicit uint64 context admits 18446744073709551615. Common-type selection uses both complete operand ranges and the 16-bit arithmetic minimum. The destination influences the final conversion. N72-34 demonstrates the consequence of an int16 addition that wraps before widening to int32. [Binding](../actscript/BindingExpressions.cs) · [Constant evaluation](../actscript/ConstantEvaluator.cs) · [MIR](../actscript/Mir.cs)

The backend lays out four- and eight-byte slots at even addresses. Static initializers use one ActASM `.word` directive containing two or four unsigned low-first words. The backend checks each assembled byte, data access width and slot offset, source-map range, branch destination and program entry. A widening conversion copies the low bits and fills high words from source signedness. Narrowing drops high words and normalizes a byte destination where applicable. [Layout and verification](../actscript/Backend.cs)

LIR retains R0/R1 for native operands. Live wide values lease contiguous scratch words from the same pool used by native spills. R2/R3 operate on limbs. Shifts also use R4 for the checked count and R5 for sign fill or the complementary shift count. `TemporaryBytes` is the high-water allocation and `SpillStores` counts native register evictions. Materializing wide operands and staging a result also generate loads and stores, which are charged in code bytes and instructions. The compiler releases scratch when the corresponding MIR value is consumed. Compound assignments snapshot the old value and complete the RHS before copying the final limbs into the destination. [LIR and allocation](../actscript/Lir.cs) · [Wide values](../actscript/WideValues.cs)

The observed N72-37 listing used one ADD followed by three ADCs. These consecutive low- and second-word operations show the flag-preserving memory traffic between arithmetic instructions.

```asm
LDWA R2, temp_0
LDWA R3, temp_4
ADD R2, R3
STWA R2, temp_0
LDWA R2, temp_1
LDWA R3, temp_5
ADC R2, R3
STWA R2, temp_1
```

Subtraction uses SUB followed by SBC, with AVM carry set for no borrow. Negation computes zero minus each limb through the same borrow chain. Equality checks the words until a difference appears. Ordering checks the most significant differing word first, using signed ordering only for the high word of a signed type. Bitwise operators process corresponding limbs. A dynamic shift tests all upper count words, then compares the low count against the left operand’s bit width. In-range shifts move whole words and combine adjacent residual bits in alias-safe order. A residual count of zero bypasses the native shifts. Oversized signed right shifts fill with the sign, and oversized logical shifts fill with zero. Direct count literals above 65535 are compared mathematically during binding and encoded using the equivalent oversized count W. [Shift selection](../actscript/WideShifts.cs)

## Reference results

Bytes are in increasing RAM address order. Code, payload and AVMI sizes are exact. Instruction and cycle pairs are the retired instructions and charged cycles observed on the named execution.

| Case | Observation | Code / payload / AVMI bytes | Static instructions | Retired / cycles |
| --- | --- | ---: | ---: | ---: |
| N72-32 | int16 −1 plus uint16 65535 produced int32 `FE FF 00 00` | 82 / 98 / 112 | 22 | 22 / 38 |
| N72-33 | ACT-TYPE at line 3, column 18 on `+`. No integer type covers int64 and uint64. | — | — | — |
| N72-34 | `32767 + 1` stored in int32 produced `00 80 FF FF` | 43 / 51 / 65 | 12 | 12 / 18 |
| N72-35 | int64 minimum `00 00 00 00 00 00 00 80` and uint64 maximum `FF FF FF FF FF FF FF FF` | 1 / 17 / 31 | 1 | 1 / 1 |
| N72-36 | ACT-CONST-RANGE at line 1, column 16 for a uint64 maximum literal without unsigned context | — | — | — |
| N72-37 | Carry through three words produced `00 00 00 00 00 00 01 00` | 157 / 181 / 195 | 41 | 41 / 73 |
| N72-38 | Borrow through three words produced `FF FF FF FF FF FF 00 00` | 157 / 181 / 195 | 41 | 41 / 73 |
| N72-39 | Signed int32 32768 > 32767 stored bool `01` | 76 / 94 / 108 | 21 | 20 / 33 |
| N72-40 | uint32 1 shifted left by 16 and by 65536 produced `00 00 01 00` and `00 00 00 00` | 296 / 320 / 334 | 82 | 48 / 75 |
| N72-41 | Slots at 0, 2 and 6 contained `A5`, `00 00 01 00` and `01` | 79 / 95 / 109 | 21 | 21 / 37 |

## Resource and path measurements

Each CSV row identifies its AVMI hash, target, entry, terminal PC, terminal state, register set, layout, static instruction count, retired instructions and CPU cycles. The harness independently reassembled the listing, reloaded serialized AVMI, decoded and stepped the actual CPU, and read RAM through the typed map. It measured touched scratch bytes and the stack high-water mark on the executed path. All 425 runs used zero stack. Within this suite the largest scratch allocation was 40 bytes for nested aliased updates. Its image occupied 949 bytes of RAM including 897 code bytes, and the measured path retired 200 instructions in 363 cycles. [Execution harness](../tests/actscript/ProcessorExecutionChecks.cs) · [Measurements](actscript/PHASE-0.7.2C-MEASUREMENTS.csv)

Wide builds also report an upper bound from entry to HALT over their forward control-flow graph. For each conditional branch the compiler takes the maximum of its successors separately for retired instructions and cycles. The proof assumes the emitted image and ISA timings, execution from the declared entry, and no external mutation of code or PC. Ignoring correlations between branch conditions can yield a conservative bound. A fault can end execution early. The test harness independently recovered the bound from decoded AVMI edges and checked actual path costs against it. The CSV supplies bounds for 413 rows, including exact straight-line costs. The 12 remaining native-only branching rows retain the accepted B report format with unavailable bounds.

| Input to the same signed int64 shift image | Static instructions | Proven upper bound, instructions / cycles | Measured retired / cycles |
| --- | ---: | ---: | ---: |
| Negative operand, count 0 | 179 | 169 / 274 | 91 / 148 |
| Negative operand, count 15 | 179 | 169 / 274 | 137 / 216 |
| Negative operand, count 16 | 179 | 169 / 274 | 107 / 178 |
| Negative operand, count 64 | 179 | 169 / 274 | 85 / 150 |
| Negative operand, count 2⁴⁸ | 179 | 169 / 274 | 87 / 152 |

The shift image performs both left and right shifts. It used 660 code bytes and 16 scratch bytes. A separate nested-expression image used 1,465 code bytes and 393 static instructions. Its 36 seeded input runs retired 213–339 instructions in 381–573 cycles, within its proven bound of 383 instructions and 641 cycles. Exact-fit wide layouts occupied 254 bytes on the 256-byte target and 4,094 bytes on the 4,096-byte target. Each build left zero free deployable bytes, and adding one byte diagnosed ACT-TARGET-FIT. N72-40’s 320-byte payload illustrates the need for the larger fixture. [Operand and capacity cases](../tests/actscript/WideOperatorChecks.cs) · [Nested expression cases](../tests/actscript/WidePathChecks.cs)

## Verification and remaining gates

- The suite checked all 64 ordered integer-type pairs in both conversion and arithmetic contexts. Explicit casts covered each direction. Implicit conversions admitted range-preserving pairs and diagnosed unsafe stored inputs. Of the 64 arithmetic pairs, 56 had a lossless common type and eight had none. Tests inspected HIR types and compared required and runtime values against independently calculated expectations. They also covered signed and unsigned endpoints, binding and assignment rules, multiword overflow and negation, all comparison operators, bitwise operations, compound writes, postfix updates, and aliasing with byte canaries. [Type matrix](../tests/actscript/WideValueChecks.cs) · [Operator checks](../tests/actscript/WideOperatorChecks.cs)
- Shift inputs included zero, each relevant 16-bit limb boundary and its neighbors, the operand width, counts with only a higher word set, and uint64 maximum. The same-image fault probe completed a prior 64-bit increment, then reached an ordinary native division by zero inside the RHS of another wide update. The processor faulted at PC 0x016A after 82 retired instructions and 147 cycles. The prior increment remained visible and all eight destination bytes retained their old value. With divisor 2 the same binary halted after 129 retired instructions and 232 cycles. [Fault probe](../tests/actscript/WidePathChecks.cs)
- The CLI produced identical ActASM, AVMI, typed map, resource report and manifest across two checkout paths. The ActASM CLI independently reproduced the image. Source, image, target and map mismatches failed identity validation. An unsupported wide multiply and an over-capacity build each cleared the current deployable selection. A corrected retry selected the original snapshot. [CLI checks](../tests/actscript/CliChecks.cs)
- All four standalone suites passed, including 117 AVM golden vectors. All seven scheduled headless Godot invocations passed at their configured rates for physics, sensors at 30 and 120 fixed FPS, firmware, robot contract, AVM and ActASM. The Godot application build and standalone compiler CLI build reported zero warnings and zero errors. Godot logged startup errors opening its user log and reading the Windows root certificate store. Each scene reached its completion marker and the driver exited 0. Graphical and physical-hardware checks were outside this phase. [Regression driver](../scripts/dev.ps1)

Reproduce the CSV and run the complete repository checks from the repository root.

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
dotnet run --project tests/actscript/ActScriptChecks.csproj -- --slice-c-measurements .tools/phase072c-measurements.csv
.\scripts\dev.cmd -Task Test
```

SOURCE-01 remains open for comparison against the original conversation. MEM-01 retains the future protection-profile decision. Slice D’s wide multiplication, division and remainder require separate owner approval. This implementation stops at the Slice C review gate. [Issue register](actscript/OPEN-ISSUES.md) · [Roadmap](ROADMAP.md)
