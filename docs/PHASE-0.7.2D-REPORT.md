# Phase 0.7.2D · Wide Arithmetic

**Owner accepted Phase 0.7.2D and the complete Phase 0.7.2 numeric increment** on the implementation and verification reports. Compiler revision `2d07b24` is the accepted numeric baseline. All five D reference cases passed on the actual AVM. The D harness recorded 287 executions of 133 distinct serialized AVMI images. It observed 263 halts and 24 expected division-by-zero faults. All used zero stack. The owner accepted C before authorizing D. Every accepted B and C measurement row reproduced byte for byte. [Per-execution measurements](actscript/PHASE-0.7.2D-MEASUREMENTS.csv) · [Reference cases and source](actscript/numeric-reference-cases.json)

## What executes

The approved D rules were entered in the specification and registers before implementation. The binder now admits wide `*`, `/`, `mod` and their compound forms through the existing common-type and conversion rules. Ordinary runtime expressions, including literal-only expressions, reach the AST → typed HIR → MIR → LIR → ActASM → assembler → AVMI → AVM-16 pipeline. Global initializers and `const` declarations use checked required evaluation. An int64 product fits a signed 128-bit intermediate. For uint64 multiplication the evaluator uses a full unsigned 128-bit product, checks against uint64 maximum and only then converts the result back to its value representation. Thus `uint64(MAX) * MAX` yields 1 at runtime and diagnoses overflow when required. [Specification](actscript/SPEC.md) · [Binding](../actscript/BindingExpressions.cs) · [Constant evaluation](../actscript/ConstantEvaluator.cs)

| Runtime operation | Emitted algorithm |
| --- | --- |
| Multiply | Scan W multiplier bits from the most significant end. Double the accumulator across the low-first limbs, shift out the next multiplier bit and add the multiplicand when that bit is set. After each pass the accumulator contains the low W bits of the multiplicand times the prefix consumed. Signed and unsigned low-W products use the same loop. |
| Divide or take remainder | OR every divisor limb and branch past the native fault instruction if the full divisor is nonzero. For each of W dividend bits, shift the bit into the trial remainder, retain its extra carry bit, compare the trial against the divisor and subtract when needed. The quotient form writes the resulting quotient bit into the vacated low bit of the dividend. Both operators use the same restoring-division generator. |
| Signed quotient or remainder | Convert staged operands to unsigned magnitudes at their original width. Apply the XOR of operand signs to the quotient or the dividend sign to the remainder. This yields truncation toward zero, including signed MIN / −1 wrapping to MIN at runtime with remainder zero. Required evaluation diagnoses that quotient and accepts the remainder. |

R2 and R3 operate on limbs, R4 counts 32 or 64 passes, and R5 retains the result sign for signed division or remainder. Operands and the accumulator occupy disjoint leased scratch words throughout the operation. The result remains staged until its enclosing RHS succeeds, including when a compound assignment reads its own destination. Arithmetic uses inline processor instructions and no calls, stack, SYS services or host callbacks. The assembler, AVMI v1, AVM-16 ISA 1.1, Robot ABI 1.0 and Robot Contract 1.0 retain their existing semantics. [Kernel generation](../actscript/WideArithmetic.cs) · [Scratch lifetimes](../actscript/WideValues.cs)

N72-46 emitted the following zero test before loop initialization. Its first word alone would be insufficient to distinguish zero from 65536. The mapped `MOD R2, R2` at PC 0x0084 raised the existing processor fault. It retired zero instructions and charged zero cycles for the failing step.

```asm
LDWA R2, temp_4
LDWA R3, temp_5
OR R2, R3
LDWA R3, temp_6
OR R2, R3
LDWA R3, temp_7
OR R2, R3
JNZ operator_0
MOD R2, R2
operator_0:
```

## Reference results

The byte strings below came from live RAM after HALT or fault. Code, initial payload and serialized AVMI sizes are exact bytes. Retired instructions and cycles are measured totals from the declared entry and include operand staging and successful stores.

| Case | Observed result | Code / payload / AVMI | Static instructions | Observed loop passes | Retired / cycles |
| --- | --- | ---: | ---: | --- | ---: |
| N72-42 | uint32 65535 × 65535 produced `01 00 FE FF` | 147 / 171 / 185 | 40 | 32 | 625 / 991 |
| N72-43 | uint64 maximum divided by 2 produced `FF FF FF FF FF FF FF 7F` and remainder `01 00 00 00 00 00 00 00` | 755 / 803 / 817 | 206 | 64, 64 | 8,170 / 12,936 |
| N72-44 | Divisor 65536 and dividend 2³² produced quotient `00 00 01 00 00 00 00 00` | 383 / 431 / 445 | 105 | 64 | 2,687 / 4,143 |
| N72-45 | int64 MIN / −1 produced `00 00 00 00 00 00 00 80` and an all-zero remainder | 1,178 / 1,226 / 1,240 | 321 | 64, 64 | 6,099 / 9,299 |
| N72-46 | Full-width zero divisor faulted before the first pass. Destination retained `FF FF FF FF FF FF 00 00`. | 373 / 413 / 427 | 102 | 0 | 24 / 44 |

## Resource evidence

Arithmetic images have resource-report schema 3. Each site has a source span, a half-open code range, header and latch PCs, exact encoded bytes and static instructions, distinct referenced scratch bytes, a counted iteration limit and conservative upper bounds. The build reports reserved scratch, and the execution CSV adds the distinct bytes actually accessed in the program and at each site. Multiple sites in one CSV field appear in emitted order, separated by a vertical bar. Prior images without wide arithmetic retain schema 2. [Report fields](../actscript/Emission.cs) · [Execution harness](../tests/actscript/ProcessorExecutionChecks.cs)

**Proof.** The compiler checks the assembled instructions against LIR, verifies each branch target and limits stores to their mapped data slots. It validates each loop’s immediate count initializer, unique backward JNZ after DEC, unchanged counter through the body and legal entry and exit edges. Every invocation that reaches its loop header executes W passes. A skipped site or an early zero-divisor fault executes zero. The analyzer calculates the maximum forward-path instruction count and cycle cost per pass, multiplies each by W and attaches the continuation once. It then accounts for enclosing branches and other sites. This proof assumes the generated image and ISA timings, execution from its entry and no external modification of running code, PC or counters. [Cost analysis](../actscript/PathCosts.cs)

The harness independently decoded serialized AVMI, expanded each counted loop and checked the reported per-pass, per-site and program bounds. Each measurement was also checked against its bound. Branch correlations and the modeled possibility of continuing past a fault instruction make some bounds conservative. The tightest attainable maximum across all inputs is unknown. The CSV leaves unavailable legacy bounds blank for 12 native-only branching rows. No estimated execution cost is presented as an observation. [Decoded proof and traces](../tests/actscript/KernelTraceChecks.cs)

**Single and repeated sites.** In the table, site bytes cover the operator itself. Program code includes operand loads, staging, destination copies and HALT. The two-site program performs the same compound update twice in sequence. Inputs are signed minimum + 199 with divisor or multiplier −33, or unsigned maximum − 17 with operand 33. Scratch is the whole program’s high-water allocation and was identical for one and two sites. Absolute costs depend on those inputs. [Fixture source](../tests/actscript/WideArithmeticPaths.cs)

| Type and operation | Bytes per site | Program code bytes, one / two sites | Scratch bytes | Measured program cycles, one / two sites |
| --- | ---: | ---: | ---: | ---: |
| int32 multiply | 98 | 147 / 293 | 12 | 1,201 / 2,401 |
| uint32 multiply | 98 | 147 / 293 | 12 | 795 / 1,589 |
| int32 divide | 279 | 328 / 655 | 12 | 1,473 / 2,888 |
| uint32 divide | 156 | 205 / 409 | 12 | 1,493 / 2,890 |
| int32 remainder | 266 | 315 / 629 | 12 | 1,419 / 2,655 |
| uint32 remainder | 146 | 195 / 389 | 12 | 1,413 / 2,601 |
| int64 multiply | 180 | 277 / 553 | 24 | 4,575 / 9,149 |
| uint64 multiply | 180 | 277 / 553 | 24 | 2,867 / 5,733 |
| int64 divide | 499 | 596 / 1,191 | 24 | 5,602 / 10,972 |
| uint64 divide | 286 | 383 / 765 | 24 | 5,640 / 10,982 |
| int64 remainder | 486 | 583 / 1,165 | 24 | 5,475 / 10,109 |
| uint64 remainder | 276 | 373 / 745 | 24 | 5,475 / 10,025 |

Two signed int64 division sites duplicate 499 bytes of operator code while reusing the 24 scratch bytes. The two-site fixture retired 7,056 instructions in 10,972 cycles against a proven bound of 8,515 instructions and 13,501 cycles. A shared callable implementation would need a separate stack and calling contract. Its size, cost and break-even point remain unmeasured.

The largest scratch allocation in the D suite was 40 bytes for nested operations with an outer value live. That execution retired 8,334 instructions in 12,948 cycles. The highest measured D execution was 9,979 instructions and 15,843 cycles for a three-site uint64 program. Exact-fit multiplication programs occupied 254 and 4,094 RAM bytes on the respective 256- and 4,096-byte targets, reserving two bytes at the top and using zero stack. Reducing the available span by one byte produced ACT-TARGET-FIT. [Per-fixture measurements](actscript/PHASE-0.7.2D-MEASUREMENTS.csv)

## Verification and compatibility

- The D suite tested all 64 ordered integer-type pairs. Fifty-six admit a full-range common type and eight diagnose. It compared live products, quotients and remainders against independent BigInteger arithmetic. For representable quotients it also reconstructed `a = q*b + r` from live RAM and checked remainder magnitude and sign. Inputs covered both signed endpoints, zero, one, −1, dense and sparse bit patterns, high partial products, cross-word carries and divisors whose low word is zero. [Pair and operand fixtures](../tests/actscript/WideArithmeticChecks.cs)
- Required-evaluation tests checked operator-position diagnostics for unrepresentable products and quotients and reached zero divisors. They included two uint64 maxima multiplied together, signed MIN / −1 and its representable remainder, checked intermediates inside a cast, and skipped required operands. Constant-only images needed just HALT. Literal-only runtime expressions emitted all three kernels and reproduced the wrapping endpoint results in RAM. [Constant cases](../tests/actscript/RequiredArithmeticChecks.cs)
- Both branches of short-circuit and/or were exercised on identical images. One false gate skipped a zero divide and halted after 8 instructions and 10 cycles, touching zero scratch bytes. Changing the gate at paused entry reached the fault after 30 instructions and 47 cycles. The tests verified all destination bytes, neighboring canaries, prior committed updates, left-to-right fault attribution and the processor’s unretired fault step. [Alias and fault fixtures](../tests/actscript/WideArithmeticPaths.cs)
- Across two absolute checkout paths the CLI emitted identical ActASM, AVMI, map, resource report and manifest. Independent CLI reassembly reproduced the wide image. The harness rejected mismatched source, image, target and map identities. A checked-product overflow and an over-capacity build each cleared the deployable selection, and a valid retry restored the original snapshot. A published `/=` fault mapped to its source operator and preserved the preceding 64-bit product. [Publication checks](../tests/actscript/CliChecks.cs)
- The standalone compiler CLI build and Godot application build both reported zero warnings and zero errors. All four standalone suites passed, including 117 AVM golden vectors. All seven scheduled headless Godot runs reached their markers for physics, sensors at 30 and 120 fixed FPS, firmware, robot contract, AVM and ActASM. Godot logged startup errors opening its user log and reading the Windows root certificate store. The regression driver exited 0. Graphical and physical-hardware checks were outside this phase. [Regression driver](../scripts/dev.ps1)

## Consolidated Phase 0.7.2 coverage

| Slice | Verified behavior | Evidence and owner status |
| --- | --- | --- |
| A · Storage and additive expressions | One-byte bool and byte integers, word integers, deterministic alignment, var/let/const, definite assignment, literal inference and contextual typing, safe conversions and explicit casts, wrapping addition/subtraction, compound and postfix write-back, checked required intermediates. All 256 raw bool bytes were exercised. | N72-01–15. Owner accepted. [A report](PHASE-0.7.2A-REPORT.md) |
| B · Native operators | Promoted native multiply/divide/remainder, comparison, strict bool logic, private short-circuit branches, bitwise operations, width-aware shifts and fault behavior. | N72-16–31. Owner accepted. All 353 measurement rows reproduced. [B report](PHASE-0.7.2B-REPORT.md) |
| C · Wide values | All eight integer types, full-range promotion and casts, 32/64-bit storage and literals, carry/borrow, negation, signed high-word ordering, full shift counts, checked constants and wrapping updates. | N72-32–41. Owner accepted. All 425 measurement rows, including AVMI hashes, reproduced. [C report](PHASE-0.7.2C-REPORT.md) |
| D · Wide arithmetic | Signed and unsigned 32/64-bit multiplication, division, remainder and compound updates. Checked constants, native faults and zero-stack bounded runtime kernels. | N72-42–46. Owner accepted, including all 287 measurement rows. [D measurements](actscript/PHASE-0.7.2D-MEASUREMENTS.csv) |

The foundation RC-001 binary still writes `1E 00` in live RAM and retires 9 instructions in 14 cycles. It retains 32 code bytes, 38 payload bytes, 52 serialized bytes and its accepted SHA-256. CPU reset preserved 30 and reload restored zero. The Slice A mixed-storage and Slice B short-circuit binary controls also retained their hashes. The intentional compatibility changes are acceptance of the formerly deferred wide operations and schema 3 for reports containing their kernels. Manifests identify the compiler module that generated them. [Foundation control](PHASE-0.7.1-REPORT.md)

Fixed point and its rounding rules, physical units, bit helpers, source-selectable checked/saturating arithmetic, additional protection profiles, advanced optimization and callable helpers remain deferred. The historical conversation comparison remains open under SOURCE-01. Source-level control flow and ordinary functions retain separate approval gates. [Issue register](actscript/OPEN-ISSUES.md) · [Control-flow proposal](PHASE-0.7.3-PROPOSAL.md)

### Reproduction

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
dotnet run --project tests/actscript/ActScriptChecks.csproj -- --slice-d-measurements .tools/phase072d-measurements.csv
.\scripts\dev.cmd -Task Test
```
