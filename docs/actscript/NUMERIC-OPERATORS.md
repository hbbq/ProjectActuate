# Phase 0.7.2 proposal · expression syntax and operator behavior

The owner approved the integer and boolean operator rules across slices A through D, including reached-only faults, full-count shifts and operator-specific compound updates. The signed shift-count clarification is recorded in the [approved specification](SPEC.md).

**For owner decision.** The handover selects left-to-right evaluation, strict booleans, short-circuit `and`/`or`, eager `xor`, truncating integer division, default runtime wraparound and distinct signed and unsigned right shifts. It reserves `%` for percent. It proposes a precedence table and leaves integer promotion, shift bounds and signed remainder details open. The choices and expected fixture results below apply to the proposed numeric increment. [Decisions 3.1–3.3 and 6.1–6.7](../../ActScript-Handover/DESIGN_DECISIONS.md) · [Issue register](OPEN-ISSUES.md) · [Types, conversions and required constants](NUMERIC-SEMANTICS.md)

Compiler 0.1 parses signed decimal literals, parentheses and left-associative binary int16 addition/subtraction. Its straight-line MIR can evaluate both operands of these operations. The existing AVM already provides word comparisons, branches, shifts and division faults. The source and machine need different rules for several new operators. [Lexer](../../actscript/Lexer.cs) · [Parser](../../actscript/Parser.cs) · [MIR](../../actscript/Mir.cs) · [AVM implementation](../../avm/AvmCpu.cs)

## Spelling, precedence and statement boundaries

**Recommend** retaining ASCII case-insensitive names, comments, statement separators and 0.1 continuation after an unfinished assignment or binary operator and inside parentheses. Extend that continuation to all numeric binary operators and prefix operators awaiting an operand. A newline after a complete expression outside parentheses ends the statement. A new line beginning with `+` does not continue it. Recognize reserved word operators at identifier boundaries, so `model` remains a name. Recognize `//`, `///` and `/*` before division. [First-slice lexical rules](FIRST-SLICE.md)

- Use decimal, `0x`/ `0X` hexadecimal and `0b`/ `0B` binary magnitudes. Allow one underscore between successive digits in the chosen radix, including decimal. Thus `0xFF_FF` alone yields int32 65535, `0B1010_0101` in a uint8 initializer yields 165, and `09` is decimal 9. Diagnose empty prefixes, `0x_FF`, `0b102`, `1__2`, `42_` and attached suffixes such as `1u8`. A leading underscore still starts an identifier under the accepted grammar. A radix spelling gives a magnitude regardless of its digit count. Interpreting hex as a signed bit pattern could assign −1 to `0xFFFF` at word width and change the type of an inferred variable.
- Use `== != < <= > >=` for comparisons and `=` only in declarations and assignment statements. Use `mod` and `mod=` for remainder, reserving `%` for the future unit. Recognize the adjacent spellings `+= -= *= /= mod= &= |= ^= <<= >>=` as statement updates, including case variants of `mod=`. Keep ambiguous or out-of-slice spellings such as `%=`, `&&`, `and=` and `**` diagnostic. An alternative permitting separated compound punctuation would make whitespace inside an operator significant for parser recovery and tooling.
- Admit postfix `name++` and `name--` as complete statements on assigned mutable integers. Permit horizontal space between name and suffix, and require the two suffix characters to touch. Preserve separate infix and prefix signs inside expressions. Existing `8--2` means `8 - (-2)`, yielding int16 10. Blind longest-match tokenization of `--` everywhere would break a valid 0.1 expression. Reject `r = x++`, prefix update statements and an update followed by another operand. [Update typing and single evaluation](NUMERIC-SEMANTICS.md)

From tightest to loosest, adopt these levels. Each binary level groups left. Prefix operators nest from the right. Every bound binary node visits its left operand first. A numeric type name with parentheses denotes an explicit conversion in this proposal.

| Level | Operators | Example and expected grouping/value |
| --- | --- | --- |
| 1 | Parentheses, integer conversion | `int32(32767) + 1` → int32 32768. |
| 2 | Prefix `+`, `-`, `~` | `-int16(2) * 3` → int16 −6. |
| 3 | `*`, `/`, `mod` | `20 / 3 mod 4` → int16 2. |
| 4 | `+`, `-` | `10 - 5 - 2` → int16 3. `10 - (5 - 2)` → 7. |
| 5 | `<<`, `>>` | `1 << uint16(2) + 1` groups as `1 << (uint16(2) + 1)` → int16 8. |
| 6, 7, 8 | `&`, then `^`, then `\|` | `1 \| 2 ^ 3 & 1` → int16 3. |
| 9, 10 | Relational, then equality | `1 < 2 == true` → bool true. `1 < 2 < 3` diagnoses the second comparison on bool and int16. |
| 11 | Prefix `not` | `not 1 == 2` → `not (1 == 2)` → bool true. `(not 1) == 2` diagnoses the integer logical operand. |
| 12, 13, 14 | `and`, then `xor`, then `or` | `true xor true and false` → bool true. |

Giving `not` the same priority as numeric negation would reject the first `not` example. Treating comparison chains as mathematical conjunction would accept `1 < 2 < 3` with a different syntax tree and would require a single-evaluation rule for the middle operand. Prefer the handover order with ordinary binary grouping. [Decision 6.7](../../ActScript-Handover/DESIGN_DECISIONS.md)

## Numeric unary, bitwise and comparison domains

**Recommend** bound unary `+`, `-` and `~` preserve the operand's exact integer type. Negation in runtime mode wraps to that width. In required constants a mathematical negation outside the type's range diagnoses. A direct signed numeral takes its sign before range selection. Thus `-32768` infers int16 in either context, while `-uint8(1)` yields uint8 255 at runtime and diagnoses as a required constant. Widening every unary operand to a word would instead negate a narrow signed minimum to positive 128 and would give byte masks extra high bits.

For `&`, `|` and `^`, adapt a bare literal to a typed peer when it fits. With two bare literals, default each using the normal literal rules. Require identical resultant integer types, including signedness. Compute the bit pattern at that width in both modes. `~uint8(0)` yields uint8 255. `uint8(5) & 3` yields uint8 1. `int8(-1) & uint8(1)` needs an explicit conversion. Compound bitwise updates use the same test. Arithmetic promotion here would admit that mixed pair and return int16 1, introducing a widening step into a mask expression. Reserve boolean `xor` for bool values.

Integer equality and ordering compare in the common arithmetic domain, then yield bool. Thus `int16(-1) < uint16(1)` compares in int32 and yields true. Comparing int64 with uint64 diagnoses the missing common type even for equality. A sign-aware special comparison could order every integer pair, at the price of diverging from arithmetic typing. Bool admits only equality/inequality with bool. Diagnose `true < false`, `true == 1` and `not 0`. Verify signed `int16(-32768) < int16(32767)` and unsigned `uint16(65535) > uint16(0)` both yield true. Signed machine comparison uses N xor V after CMP, unsigned ordering uses carry/no-borrow, and equality uses Z. A sign-bit-only subtraction test fails at the signed endpoints. [ISA conditions](../AVM-16-ISA.md)

## Shift counts and width

**Recommend** `<<`/ `>>` and their compound forms retain the left integer's type and width W. Count accepts an unsigned integer of any supported width or a representable nonnegative integer literal or named const up to uint64 maximum. Reject a negative count constant or a signed dynamic count, including a signed let. An explicit uint conversion selects its normal modular value. Counts are read in full before selecting the result.

| Count | Left shift | Unsigned right | Signed right |
| --- | --- | --- | --- |
| 0 | Preserve value | Preserve value | Preserve value |
| 1 through W−1 | Discard high bits and zero-fill | Zero-fill | Sign-fill, including negative odd operands |
| W or larger | Zero | Zero | All sign bits, giving −1 or 0 |

Shifts are bit-pattern operations in both runtime and required evaluation. `uint8(128) << 1` yields uint8 0, `int8(-3) >> 1` yields int8 −2, and `uint8(253) >> 1` yields uint8 126. `uint16(1) << 16` yields uint16 0 while `uint32(1) << 16` yields uint32 65536. With `int32(-2) >> uint64(4294967296)`, the full count selects int32 −1. Compound shifts use that same independent count domain. Modulo-W counts would turn the first 16-bit overshift into 1. A checked out-of-bounds rule would need an approved runtime failure mechanism. AVM shifts mask a register count to its low nibble, so guard or dispatch before executing them. Keep dynamic bit indexes and named bit helpers gated separately under NUM-02. [AVM shifts](../AVM-16-ISA.md) · [Wide lowering](NUMERIC-LOWERING.md)

## Division, remainder and evaluation failure

**Recommend** integer `/` truncate the mathematical quotient toward zero after arithmetic promotion. For a nonzero divisor b, compute remainder as a − trunc(a/b) × b in mathematical precision. This gives it the dividend's sign or zero. For int16 operands the quotient/remainder pairs for −7/3, 7/−3 and −7/−3 are respectively (−2, −1), (−2, 1) and (2, −1). For uint16 65535 and 2, the pair is (32767, 1). Euclidean remainder would produce 2 for −7 mod 3 and require additional machine operations beyond SMOD.

At the minimum of the **promoted signed result type**, division by −1 yields that minimum at runtime through wrap. The required quotient diagnoses overflow. The remainder is representable zero in both modes. In particular `int8(-128) / -1` computes in int16 and yields 128 in either mode, whereas `int16(-32768) / -1` reaches the word endpoint. A trapped or saturated quotient would diverge from the existing word SDIV result and default wrapping. A wide lowering or host evaluator must handle the minimum explicitly when its own signed division can overflow.

Decisions 6.2 and 6.3 leave an important boundary for owner review. **Recommend** interpreting “constant division by zero” as a reached divide or remainder in a mandatory constant evaluation. Bind/type-check both arms and require constant-eligible syntax throughout a required initializer. Evaluate only the selected logical path. In ordinary runtime code, preserve the AVM fault at a reached zero divisor even if both operands are literals. This makes the following choices independent of whether a future optimizer folds the expression.

| Context | Expression | Expected |
| --- | --- | --- |
| Required constant | `false and (1 / 0 == 0)` | bool false |
| Required constant | `true and (1 / 0 == 0)` | Diagnostic at the divide |
| Required constant | `false and unknown` | Binding diagnostic at the name |
| Main, int16 destination initially 17 | `r = 1 / 0` | AVM DivisionByZero, live word still 17 |
| Main, mutable int16 `z` initially zero | `r = 7 mod z` | AVM DivisionByZero, live destination unchanged |

A stricter alternative rejects a syntactically constant zero divisor during binding in any context. It would reject both the first and fourth examples regardless of execution. A path-sensitive runtime-source diagnostic could accept the first yet still reject the fourth. Select the timing explicitly before implementing division. A fault belongs to the source divide/remainder and the faulting AVM instruction does not retire. Earlier completed statements remain observable. Commit the destination only after successful RHS evaluation, including all limbs of a wide result. [Constant modes](NUMERIC-SEMANTICS.md) · [Processor fault contract](../AVM-16-ISA.md)

## Boolean execution and raw byte observations

**Recommend** storing `false` as byte 00 and `true` as 01. On a typed bool read normalize any nonzero byte to true for this processor-only slice. A debugger-injected 02 read and copied to another bool should write 01 there. Keep integer-to-bool conversions unavailable. An alternative restricts valid bool byte representations to 00/01 and leaves other values unspecified pending MEM-01. Trapping on a noncanonical byte would need an approved failure contract. This decision covers compiler-owned bool slots. External layout, unsafe aliases and firmware semantics remain separate.

For `and`, evaluate the right operand only when the left is true. For `or`, only when the left is false. For `xor`, evaluate both exactly once in order. With mutable `z: int16 = 0` and RHS `(7 / z == 1)`, `false and RHS` and `true or RHS` should halt with bytes 00 and 01. `true and RHS`, `false or RHS` and `false xor RHS` should fault before overwriting a sentinel result. With faults in both operands of an eager expression, assert that the mapped fault PC identifies the left operator. Diagnose incompatible operands even behind a bypass, e.g. `false and 3`.

Implement private MIR branches, deterministic LIR labels and a typed merge result before exposing logical short circuit. Eagerly evaluating both operands and applying machine AND/OR would execute a skipped division. Test both outcomes on serialized AVMI and the actual AVM, using mutable gates and a mutable divisor. Inspect retired PCs, final bytes, earlier committed writes and the fault record. These processor-only cases exercise the evaluation rule now proposed for slice B. The exact RC-006 effectful-function call remains gated on source-level calls. Source-level conditional statements and loops have their own later scope. [Reference fixtures](numeric-reference-cases.json) · [Lowering and cost evidence](NUMERIC-LOWERING.md)
