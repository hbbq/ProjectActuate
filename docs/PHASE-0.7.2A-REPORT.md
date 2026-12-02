# Phase 0.7.2A · Storage & Additive Expressions

**Implemented, verified and owner-accepted.** All fifteen Slice A reference cases passed, seven through HALT on the existing AVM-16 and eight with the expected positioned compiler diagnostic. The accepted RC-001 AVMI is byte-for-byte identical to the `fde97aa` baseline. The new mixed-storage fixture preserved a raw bool byte of `02`, stored `01` through a typed copy, and produced int16 −127 in live RAM. [Reference catalog](actscript/numeric-reference-cases.json) · [Executable checks](../tests/actscript/SliceAChecks.cs)

## What changed

The owner approved A before implementation, including its initial evaluator budget and the clarifications on literal radix, bool representation, compound write-back, deferred widths and postfix parsing. The specification, structured registry and issue register record those decisions. The accepted four-slice strategy leaves B, C and D at separate gates. [Specification](actscript/SPEC.md) · [Feature register](actscript/contracts.json) · [Open issues](actscript/OPEN-ISSUES.md)

| Boundary | Implemented behavior |
| --- | --- |
| Source → AST | Retains UTF-8 source spelling, positioned tokens and trivia, with binary/hex/decimal digits and validated separators. The iterative expression parser handles grouping, casts, signs, additive associativity and incomplete-expression continuations. Only a statement target can consume a postfix suffix. `8--2` remains 10. |
| AST → typed HIR | Bind symbols to var/let/const and their fixed scalar types. Check scope, earlier constant dependencies, initialization and mutability. Select operand types before the destination conversion. Represent promotions, unary arithmetic and conversions explicitly. Byte arithmetic promotes to at least 16 bits. A mixed signed/unsigned operation requiring int32 diagnoses the required width. |
| Mandatory evaluation | Evaluate typed HIR with an explicit work stack. Check each arithmetic intermediate and any required fitting conversion. Cache const values with their type and allocate no RAM for them. The 65,536 evaluated-node allowance resets per required initializer. File-scope stored initializers become initial image bytes. Ordinary assignments and local let/var initializers use runtime arithmetic. |
| HIR → MIR → LIR | Ordered typed loads, operations, conversions and stores keep the source evaluation order. Select byte or word access at the declared storage width. Use R0/R1 for expression values, R2 as needed for byte conversion, and aligned word spills for live intermediates. Typed loads normalize bool and sign-extend int8. Generated ISA shifts, masks and carry arithmetic implement representation conversions internally. |
| LIR → ActASM → AVMI → AVM | Allocate typed slots in declaration order, then spill storage. Align two-byte objects to even addresses and charge padding separately. Instruction entry immediately follows data and can be odd. Assemble through ActASM, verify byte ranges, symbols, instructions and initial data, serialize and reload with the existing AVMI reader. The library and CLI retain the independent processor target. |

[Parser](../actscript/Parser.cs) · [Bindings](../actscript/Frontend.cs) · [Expression typing](../actscript/BindingExpressions.cs) · [Required evaluator](../actscript/ConstantEvaluator.cs) · [MIR](../actscript/Mir.cs) · [Instruction selection](../actscript/Lir.cs) · [Assembler integration](../actscript/Backend.cs)

## Results on the processor fixture

The target has 256 installed RAM bytes, two reserved at the top and a zero-byte stack budget. The table gives exact assembled and serialized sizes, then measured retirement and cycle counters from entry through HALT. Addresses and live bytes are hexadecimal. Final PC is the processor PC after retiring HALT.

| Case | Observed live RAM | Entry → final PC | Code / initial image / AVMI bytes | Retired / cycles |
| --- | --- | --- | --- | --- |
| RC-001 · accepted control | `result@0000 = 1E 00` | 0006 → 0026 | 32 / 38 / 52 | 9 / 14 |
| N72-02 · byte operands promote | `r@0002 = 04 01` (uint16 260) | 0004 → 0014 | 16 / 20 / 34 | 5 / 8 |
| N72-03 · compound and postfix write-back | `x@0000 = 01`, `y@0001 = FF` | 0002 → 0045 | 67 / 69 / 83 | 19 / 25 |
| N72-06 · explicit low bits | `u@0000 = FF` (255), `s@0001 = FF` (−1) | 0002 → 0013 | 17 / 19 / 33 | 5 / 7 |
| N72-07 · required vs runtime | `r@0000 = 03 00` initially, `00 80` after HALT | 0004 → 001C | 24 / 28 / 42 | 7 / 10 |
| N72-11 · subtraction of signed numeral | `r@0000 = 0A 00` | 0002 → 0012 | 16 / 18 / 32 | 5 / 6 |
| N72-12 / RC-005 runtime case · unsigned wrap | `r@0000 = 00 00` (initially 65535) | 0002 → 0012 | 16 / 18 / 32 | 5 / 7 |
| N72-15 · sign extension | `r@0002 = 80 FF` (int16 −128) | 0004 → 0017 | 19 / 23 / 37 | 6 / 8 |
| Mixed storage · raw bool 02 | `raw@0004 = 02`, `copied@0005 = 01`, `result@0008 = 81 FF` | 000E → 003F | 49 / 63 / 77 | 15 / 21 |

| Rejected case | Actual diagnostic | Line, column |
| --- | --- | --- |
| N72-01 · uint8 initializer 256 | ACT-CONST-RANGE | 1, 16 |
| N72-04 · storing the uint16 sum in uint8 | ACT-TYPE | 2, 12 |
| N72-05 · compound RHS has unsafe int16 range | ACT-TYPE | 3, 13 |
| N72-08 · overflowing required intermediate | ACT-CONST-RANGE | 1, 25 |
| N72-09 · immutable assignment | ACT-IMMUTABLE | 1, 19 |
| N72-10 · required initializer reads let | ACT-NONCONST-INIT | 2, 16 |
| N72-13 · read-modify-write before assignment | ACT-UNASSIGNED | 1, 22 |
| N72-14 · integer assigned to bool | ACT-TYPE | 2, 12 |

The negative cases returned diagnostics and no compiled artifact. Independent expectations came from the catalog's fixed bytes, an explicit promotion matrix and host integer arithmetic for bit extraction. Executable cases loaded a decoded AVMI and inspected the CPU's live memory through the matching symbol map. [Type and value oracles](../tests/actscript/NumericTypeChecks.cs) · [Loading and baseline assertions](../tests/actscript/Program.cs)

## Mixed-storage listing and accounting

The fixture places byte canaries at 0000 and 000A, a uint16 word at 0002, two bools at 0004/0005, int8 −128 at 0006, an int16 result at 0008 and a local int16 at 000C. It assigns `let t: int16 = s`, computes `result = t + bias` with const bias 1, and performs `copied = raw`. The external probe writes the test byte while paused at entry. These are the machine bytes and instructions observed during the `02` run. [Full source and step checks](../tests/actscript/SliceAChecks.cs)

```text
PC    Machine bytes  Decoded instruction
000E  16 00 06 00    LDBA R0, 0x0006
0012  11 02 08 00    MOVI R2, 0x0008
0016  33 00 02       SHL R0, R2
0019  35 00 02       SAR R0, R2
001C  19 00 0C 00    STWA R0, 0x000C
0020  17 00 0C 00    LDWA R0, 0x000C
0024  11 01 01 00    MOVI R1, 0x0001
0028  20 00 01       ADD R0, R1
002B  19 00 08 00    STWA R0, 0x0008
002F  16 00 04 00    LDBA R0, 0x0004
0033  29 00          NEG R0
0035  23 00 00       SBC R0, R0
0038  29 00          NEG R0
003A  18 00 05 00    STBA R0, 0x0005
003E  01             HALT
```

The processor's first NEG sets carry for zero. SBC of a register with itself yields 0000 or FFFF from that carry, and the final NEG produces 0000 or 0001. The source byte stays untouched. The sweep checked all 256 raw byte values and the adjacent canaries. Reset preserved the injected 02 and copied 01. Reload restored both initial zeros. The unsupported Hardened target received ACT-TARGET. That profile's treatment of raw corruption remains an owner decision.

| Metric class | Evidence |
| --- | --- |
| Exact artifact and layout | Mixed fixture used 9 global bytes, 2 local bytes, 3 padding bytes, 0 temporary bytes and 49 code bytes. Dense image 63, header 14, AVMI file 77, free RAM 191. AVMI SHA-256 `6f7569d96fb7fb9aa3a9415b24fa5ea040c96419512a3511e212783f3ccfdc42`. |
| Measured execution | Mixed fixture retired 15 instructions, charged 21 architectural cycles and used 0 stack bytes. Register use from the decoded instruction sequence was R0/R1/R2. Exact straight-line ISA cost matched execution. |
| Accepted control | RC-001 used 2 global bytes, 4 local bytes, 0 temporary/padding bytes and 216 free RAM bytes. SHA-256 `56462d6cd022ff5dadfc722bda52ad5e41a0a40821f265e22b4822a120a54aa1`. Result was 30 after HALT, 30 after reset and 0 after reload. |
| Fit boundary | 253 individual byte globals plus HALT filled all 254 usable bytes. Entry 253 executed successfully. One further byte diagnosed ACT-TARGET-FIT. The earlier word-only fit/rejection cases also passed. |
| Estimates and unavailable metrics | These programs have a single execution path. Their reported instruction counts, cycles and byte sizes require no estimate. Host elapsed compilation time, physical timing and energy were unmeasured. |

## Regressions and compatibility

- Exercised all 16 ordered pairs of Slice A integer types for implicit assignment, explicit conversion, addition and subtraction. HIR checks inspect converted operands and result type. Examples requiring int32 were rejected explicitly. Boundary literals in three radices, signed minima, width-preserving unary operations, an explicitly narrowed intermediate and runtime wrap at both signed word endpoints passed.
- Two separate initializers of exactly 65,536 evaluated HIR nodes passed in one compilation. The next evaluated node in an oversized initializer produced ACT-CONST-LIMIT. Required expressions diagnosed overflowing intermediates even inside a final cast. Local let captured runtime results and rejected subsequent mutation. Const values supplied initial bytes without receiving RAM slots.
- The standalone suite ran 20 additional live numeric cases, 20 binding diagnostics and 23 malformed or deferred source cases. It also checked the 75 reserved spellings and the foundation fixtures. The catalog and additional checks distinguish `int16(0xFFFF)` from an implicit int16 initializer, and distinguish uint8 compound write-back from an ordinary assignment. An explicit cast can consume a directly signed mathematical numeral. A binary expression that needs a wide type still diagnoses before an enclosing cast.
- Two absolute checkout paths produced identical assembly, AVMI, source map, report and manifest with the same tool binaries. An independent ActASM CLI process reassembled the numeric source output using `--image`, and the AVM ran the resulting bytes. Source/image/map/target mismatches failed identity checks. An invalid narrowing after a successful CLI build cleared the current selection, preserved the historical snapshot and produced no selectable executable. A corrected retry restored the successful selection. [CLI checks](../tests/actscript/CliChecks.cs)
- Two 0.1 negative programs intentionally became executable: uint16 storage and a constant expression in a global initializer. Inferred 32768 now identifies the required int32 with ACT-UNSUPPORTED-WIDTH. No RC-001 machine instruction, byte or cycle changed. New builds carry their own compiler module identity and resource/map metadata.

Ran the standalone CLI build, ActScript suite and README regression driver on Windows with .NET SDK 10.0.401 and Godot 4.7.2 .NET.

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
dotnet run --project tests/actscript/ActScriptChecks.csproj
.\scripts\dev.cmd -Task Test
```

The application build reported zero warnings and zero errors. All four standalone suites passed, including 117 AVM golden vectors. All seven scheduled headless runs passed: physics, sensors at both 30 and 120 fixed FPS, firmware, robot contract, AVM and ActASM. Godot reported log-file access and Windows root certificate store errors during startup. The driver exited 0 with all completion markers. Graphical and physical-hardware checks were outside this phase. [Regression driver](../scripts/dev.ps1)

## Owner review and remaining issues

SOURCE-01 remains open for later historical reconciliation. This slice uses the Standard processor fixture's bool policy and the initial per-initializer evaluation limit. Wider execution, comparisons, other operators, source control flow, checked/saturating forms, protection profiles and callable helpers retain their feature-specific gates. The implementation uses the existing ActASM assembler, AVMI v1 and AVM-16 ISA 1.1. Robot ABI 1.0, Robot Contract 1.0 and firmware are outside the compiler path. The owner subsequently accepted this report and authorized Slice B. [Slice B report](PHASE-0.7.2B-REPORT.md) [Roadmap](ROADMAP.md) · [Issue register](actscript/OPEN-ISSUES.md)
