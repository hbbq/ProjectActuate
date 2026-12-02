# Phase 0.7.2 proposal · integer types, bindings and evaluation

The owner approved these rules for integer types, bindings, expressions and required evaluation across slices A through D. The alternatives below record the original design review. [Approved specification](SPEC.md)

**For owner decision.** N1–N7 are review questions. The examples below give expected results *if the recommendations are adopted*. A declaration described as local goes inside `main`. Cast spelling `T(e)` is provisional. The companion proposals cover operators and machine execution. [Operators and syntax](NUMERIC-OPERATORS.md) · [AVM lowering](NUMERIC-LOWERING.md)

The handover selects signed and unsigned 8/16/32/64-bit integers, a one-byte bool, signed int16-first literal inference, range-preserving implicit conversion, adaptable constants, fixed binding types, and separate const/let/var bindings. Runtime integer overflow wraps by default. Constant overflow normally diagnoses. The minimum-16-bit arithmetic promotion table, precise cast behavior, compound narrowing and constant contexts are open. [Decisions 3.1–3.3, 5.1–5.3, 6.1–6.7 and 14.3](../../ActScript-Handover/DESIGN_DECISIONS.md) · [Draft numeric rules](SPEC.md) · [Issue dispositions](OPEN-ISSUES.md)

Milestone 0.1 parses signed decimal literals, gives each HIR symbol and expression int16 type, distinguishes an explicit int16 destination from an unavailable inferred wider type, and checks definite assignment before each read. A global accepts a literal initializer. A main-body expression containing only literals still executes with runtime wrap. All current symbol slots are words. Extending these behaviors needs source-level types through binding and lowering, plus explicit conversion nodes before emission. [Current binder](../../actscript/Frontend.cs) · [Typed HIR](../../actscript/Hir.cs) · [Current layout](../../actscript/Backend.cs) · [Accepted fixtures](../../tests/actscript/fixtures/cases.json)

## N1 · Bindings, visibility and storage

**Recommend** the declaration forms below. Leaf types are `int8/16/32/64`, `uint8/16/32/64` and `bool`. An integer of width W occupies W/8 bytes. Its range is 0 through 2^W−1 for unsigned, or −2^(W−1) through 2^(W−1)−1 for signed. Store words little-endian, low word first, with natural alignment capped at two bytes. For example, consecutive declarations of `uint8`, `uint32` start at 0 and 2 in a data-first layout. The padding byte counts toward the initial image. Keep bool separate from integers throughout binding. [Memory layout decision 13.5](../../ActScript-Handover/DESIGN_DECISIONS.md)

| Declaration | Scope, initializer and update | Example and expected observation |
| --- | --- | --- |
| `var name[: T] = expr` | Mutable. Main-body initialization executes at runtime. An uninitialized local requires a type, and a first assignment before any read. Keep file-scope var explicitly typed with a required constant initializer in this increment. | Local `var x = 1` has type int16. `x = 40000` diagnoses a range error. The type stays int16. `var x: uint8` followed by `x++` diagnoses a read before assignment. |
| `let name[: T] = expr` | Immutable after declaration, initializer required. Allow runtime initialization in main. File-scope let uses an explicitly typed mandatory constant initializer and contributes data to the initial image. | Given a local mutable int16 `x = 3`, `let y = x + 1` captures int16 4 at that statement. A later update to x leaves y at 4. Assignment, compound assignment, and increment of y diagnose immutability. |
| `const name[: T] = expr` | Required compile-time value at either scope. Substitute the typed value at use. Record its name, type, value and source span in a constants table if exposed in symbols. A const has no RAM observation address. | `const n = 2 + 3` denotes int16 5. `var r: uint8 = n` can put 5 directly in global storage. A read of var or let in a required constant initializer diagnoses even if its initializer was a literal. |

Keep visible-name collision rules and declaration order for locals. Collect all file-scope names before binding main, as 0.1 does today. For file-scope initializers, recommend allowing references only to earlier const declarations in the same file. `const a = b + 1` before `const b = 2` diagnoses a forward reference. The same declarations in reverse order yield int16 3. An alternative is to resolve forward const references with dependency sorting and diagnose cycles. That admits the first ordering and requires cycle reporting at declaration sites. Another choice is to infer file-scope var/let types immediately. That newly admits `var g = 1` at file scope. Keeping their annotation explicit preserves the published storage type of observed globals. Retain all var/let globals for this slice's RAM observations. Source immutability carries no hardware write protection.

## N2 · Literal inference and contextual typing

**Recommend** reading literal magnitude mathematically before choosing a storage type. A directly signed numeral, including a signed minimum, takes its sign before range selection. Parentheses around the complete signed numeral preserve its value. Use the same typing algorithm for each supported radix. Radix and digit-separator spelling belongs to SYNTAX-01.

1. A direct literal in a slot of explicit integer type T can take T if it fits. A value outside T diagnoses for implicit assignment. Grouping a literal preserves this adaptation. Unsuffixed literals in an inferred initializer select the first signed type in int16, int32, int64 that fits. Beyond signed int64, require a fitting explicit uint64 context. Magnitudes outside the full supported mathematical domain −2^63 through 2^64−1 diagnose before conversion. Widths awaiting implementation produce an unsupported-type diagnostic for an otherwise valid target program.
2. At an arithmetic or integer comparison node with one bare literal and one typed value, adapt the literal to the peer's type when representable. If it does not fit, type the literal by the signed default ladder and then apply N3. An explicit uint64 peer can directly accommodate the upper unsigned range. With two bare literals, default each independently, then apply N3. Typed expressions, including named const operands, contribute their bound types in binary arithmetic. An explicit typed constant can therefore anchor an expression's width.
3. Determine expression types bottom-up. A destination can adapt a directly assigned constant and convert the completed expression. Its type does not flow through a binary node to resize intermediate operations. Unary signs on bound expressions use the operator's rule. Keep the 0.1 distinction between binary subtraction and a following signed literal.

| Input | Recommended type and result |
| --- | --- |
| Local `var n = 32768`, `var m = -32768`, `var k = -32769` | int32 32768, int16 −32768, int32 −32769. `-9223372036854775808` infers int64 minimum. |
| `var u: uint64 = 18446744073709551615` | uint64 maximum. The same literal in an unannotated local diagnoses lack of a signed default type. `18446744073709551616` exceeds all supported literal ranges. |
| `u: uint16 = 65535` at runtime, then `u + 1` | The literal adapts to uint16. Both input ranges fit uint16. Runtime result is uint16 0. If every literal acquired signed int16 before considering its peer, the result would be int32 65536. |
| `u: uint8 = 250`, then `u + 300` | 300 cannot take uint8, so it takes int16. The common type is int16 and the result is 550. |
| Local `var r: int32 = 32767 + 1` | int16 addition wraps to −32768, then the store widens to int32 −32768. To produce int32 32768, write `int32(32767) + 1`. |

Alternative destination-driven inference could produce 32768 in the last example without the cast, but extracting the expression into an inferred local would change its value. An automatic unsigned fallback would admit a bare uint64 maximum and extend the accepted signed default ladder. Recommend keeping both decisions explicit at the source use.

## N3 · Common arithmetic and comparison type

For general binary `+`, `-`, `*`, `/`, `mod` and integer comparisons, **recommend** the common integer type from decision 3.3's *proposed* examples. Type literals by N2 first. If both operands are unsigned, choose the smallest unsigned type of at least 16 bits that contains both full ranges. If either operand is signed, choose the smallest signed type of at least 16 bits that contains both full ranges. Diagnose when no such type exists. Always perform the arithmetic at that type. Comparison produces bool. Its comparison domain is the same common type. Shifts, bitwise operations and unary operations have their own width rules in the operator proposal.

| Runtime operands | Common type | Result |
| --- | --- | --- |
| int8(127) + int8(1) | int16 | 128 |
| uint8(255) + uint8(1) | uint16 | 256 |
| int8(−2) + uint8(255) | int16 | 253 |
| int16(−1) + uint16(65535) | int32 | 65534 |
| uint16(65535) + uint16(1) | uint16 | 0 |
| int32(−1) < uint32(4294967295) | int64 | bool true |
| int64(−1) < uint64(0) | No common type | Diagnostic even though these particular values compare mathematically. An explicit source conversion chooses the interpretation. |

These are illustrative typed operands. The future diagnostics depend on their *types* even if an optimizer can prove narrower values. Alternatives include preserving narrow equal-width arithmetic (uint8 255+1 would become uint8 0), using unsigned modular reinterpretation for mixed operands (−1 could compare as a large positive), or mathematical cross-signed comparison even without a common arithmetic type. Each changes the types or outcomes above. The recommended single rule preserves the verified int16/int16 results, permits safe numeric comparison, and gives developers a way to predict multiword cost. A native-width slice must diagnose a valid operation requiring an unavailable int32/int64 result until the wide slice is verified.

The result type contains the *operand* ranges. Intermediate arithmetic need not fit the mathematically exact result at runtime. For example, two uint32 variables with value 65536 multiply to uint32 0, even when assigned to uint64. Widening one operand to uint64 first yields 4294967296. A mandatory constant multiplication in the uint32 domain diagnoses overflow. An alternative that always widens multiplication (or every operation) changes results, code size and upper-width failure cases. Keep full precision inside the host evaluator for detecting overflow, then apply the specified semantics at each source operation boundary.

## N4 · Implicit conversion and explicit casts

**Recommend** accepting a runtime implicit conversion S→T exactly when the mathematical range of S is contained in the range of T. Thus uint16→int32 is valid, int16→uint16 and uint16→int16 both require explicit conversion, and int8→uint64 still requires explicit conversion. A mutable variable of known current value 5 keeps the complete range of its type for this test.

At an assignment or declaration boundary, allow an exact value exception for a bare literal, a named const, or the evaluated result of a *required* constant initializer. Value must be representable. A runtime expression otherwise uses its result type, even if it is pure or can be folded. For example, local `const a: int16 = 7` can initialize `var b: uint8 = a`. Local `let a: int16 = 7` cannot do so implicitly. File-scope `var b: uint8 = 2 + 3` can use its mandatory constant result 5. In main, an annotated uint8 initializer with `2 + 3` has a runtime int16 result and requires a cast or a named const. Alternatively classify all expressions consisting entirely of constant leaves as eligible for value-sensitive narrowing in ordinary code. That would admit the latter local, but would need additional exact rules for faults and wrapped intermediates while determining assignment legality. Optimizer settings must never decide acceptance.

For explicit casts, **recommend** the already-reserved integer type followed by a parenthesized expression, for example `uint8(n)`. First type its source expression. A directly supplied literal can use the target context if representable. Otherwise infer the literal by the signed ladder in N2, then explicitly convert. For example, `uint8(18446744073709551615)` lacks a source type, while `uint8(uint64(18446744073709551615))` yields uint8 255 in the wide slice. Compute the low W bits of the mathematical source value for a W-bit destination. Interpret that bit pattern according to the destination's signedness. Apply the same conversion at runtime and in mandatory constant contexts. This explicit operation authorizes precisely this narrowing. It cannot retroactively repair overflow in a child expression.

| Example | Recommended value |
| --- | --- |
| `uint8(300)` | uint8 44 |
| `int8(uint16(255))` | int8 −1 |
| `uint16(int8(-1))` | uint16 65535 |
| `int32(uint16(65535))` | int32 65535 |
| `const k: uint8 = 256` versus `const k = uint8(256)` | Range diagnostic for the implicit initialization, uint8 0 for explicit conversion. |
| `bool(2)` or `int16(true)` | Type diagnostic. The boolean rules define only logical operands/results. |

An alternative checked cast could reject `uint8(300)` at compile time and need a runtime failure contract for dynamic 300. A saturating cast would produce 255. An infix `as` form could express the same modular conversion, at the cost of a new precedence decision. Recommend one spelling and one default explicit integer conversion. General `Checked` and `Saturate` remain accepted target directions for later approval of their signatures and runtime errors.

## N5 · Required constant evaluation and runtime evaluation

Use the same bound operator, operand types, conversion nodes and grouping in both modes. **Recommend** requiring constant evaluation for const declarations and all file-scope stored initializers. Main-body var assignments and let initializers execute in runtime mode. Only literals, const reads, supported integer/bool operations, grouping and explicit scalar casts belong in the required subset. Require type correctness, visibility and const eligibility throughout a required expression. Once bound, evaluate operands in language order and skip the value evaluation of a short-circuited boolean branch.

In required mode, compute the exact mathematical value of each evaluated arithmetic node and diagnose overflow at that node if it cannot be represented in its chosen result type. A later widening, cast or cancellation of terms cannot erase that error. Bit-pattern operations and explicit truncating casts use their specified bit semantics. Division by zero and exceptional cases follow the proposed operator table. An invalid expression identifies its operator/initializer source span and contributes no image. A compile-time const may be the source of a runtime operand later.

In ordinary code, truncate integer arithmetic modulo 2^W and interpret its bits according to the result type. At each arithmetic node the default remains wrap, including operations on literals. Any future optional folding has exactly this behavior and preserves faults. A failed fold can leave the operation in the emitted program. Avoid enabling optional folding in the initial numeric slices.

| Context | Expression | Expected |
| --- | --- | --- |
| Local runtime int16 assignment | `32767 + 1` | int16 −32768, same as the verified 0.1 fixture. |
| File-scope `var x: int16 = ...` or local `const x = ...` | `32767 + 1` | Diagnostic at addition. Both default operands are int16. |
| File-scope int32 initializer | `(32767 + 1) - 1` | Diagnostic at the inner addition despite the mathematical final value 32767. `(int32(32767) + 1) - 1` yields int32 32767. |
| Main-body `let x = ...` | `32767 + 1` | int16 −32768, captured exactly once. Immutable binding still uses runtime arithmetic. |

An alternative exact-until-final-store constant language would accept the third example unmodified, giving constant-only code a different intermediate type/overflow model. Automatically rejecting overflow in all expressions a compiler happens to fold would invalidate accepted runtime programs. The recommended distinction keeps required evaluation deterministic without creating an alternate execution engine.

## N6 · Compound update and increment

**Recommend** arithmetic `+= -= *= /= mod=` on an assigned mutable integer variable as a storage-width update. Resolve the place once, read the old value once, evaluate the right operand once in source order, and require it to convert implicitly to the left storage type under N4. Compute the ordinary binary operation on the two converted operands using N3. Explicitly wrap its result back to the left type on store. A fault before the store leaves the variable's old value in RAM. The update produces no expression value. Standalone postfix `x++` and `x--` follow the same rule with a representable one. Expose a compound operator only when its base operator works in that slice.

| Local update | Expected result |
| --- | --- |
| uint16 65535 followed by `x += 1` | uint16 0 (RC-005). |
| uint8 255 followed by `x += 1` | Operands uint8, sum uint16 256, stored uint8 0. Ordinary `x = x + 1` requires explicit narrowing since its runtime result type is uint16. |
| int8 −128 followed by `x--` | Stored int8 127. |
| uint8 `x` followed by `x += 256` or `x += wide`, where wide is runtime uint16 1 | Incompatible RHS diagnostic. The explicitly converted `x += uint8(wide)` is permitted. |
| Immutable `let x = 1`, then `x++`; or `var y = x++` with mutable x | Immutable-target or invalid-expression diagnostic respectively. |

An alternative exact expansion to `x = x + rhs` would reject even `uint8 x += 1`. Allowing any promoted RHS followed by implicit truncation would accept `uint8 x += 256` as a silent no-op. The recommended storage-typed update permits common counter idioms while requiring explicit intent for a wide RHS. Bitwise compound operators inherit the separate operand compatibility rule. Compound shifts use the independent shift-count rules. General properties and indexes await their own single-evaluation/side-effect fixtures.

## N7 · Evaluation resources and diagnostics

**Recommend** an iterative host evaluator for approved constant HIR nodes only. Cache each declaration's value once. Avoid allocation proportional to an input literal's *magnitude*. A fixed-width accumulator with checked digit admission or host mathematical arithmetic bounded to the supported operands and the largest immediate product suffices. Distinguish invalid digits, unsupported operator/width, implicit conversion/range error, constant overflow, invalid const dependency and evaluator resource exhaustion. Existing valid milestone 0.1 programs retain their observable values and effects.

For owner review, one concrete bound is 65,536 evaluated HIR nodes per required initializer, allowing 65,536 and diagnosing exhaustion before the 65,537th. Count a cached const read as one node. For a reached binary expression, count the operator and its evaluated operands. Logical short-circuit skips the unselected subtree's evaluation count. Exclude source trivia and parentheses removed by binding. Report the failing span, configured limit and context. This value is an engineering proposal with no current measurements. An alternative is a single shared per-compilation budget that also charges referenced declarations; one unrelated global could then change another's success. Pure functions, recursive evaluation, arbitrary-width result types and optional-fold budgets remain separate gates. Tests should include the limit boundary and a deeply nested input using an explicit worklist, alongside actual AVM execution for every supported runtime operator. [Compile-time programming decision 14.3](../../ActScript-Handover/DESIGN_DECISIONS.md)
