# Phase 0.7.3 control-flow reference cases

[Verified results](../PHASE-0.7.3-REPORT.md) · [Measured paths and positioned diagnostics](PHASE-0.7.3-OBSERVATIONS.jsonl)

**Reference oracles.** The owner approved A1–A6 for Slice A. B–F expectations are frozen by the owner authorization. Diagnostic spans identify the invalid operand, conflicting pattern, transfer target, or missing delimiter. Related spans identify prior declarations, patterns or labels where applicable. Each row or variant represents a separate source file or a declared input change at paused entry to the *same* serialized image. [Slice A results](../PHASE-0.7.3A-REPORT.md) · [Semantics and verification gate](../PHASE-0.7.3-PROPOSAL.md)

Unless a row supplies a complete program, put its statements in `main { ... }`. Use only the referenced globals from this fixture convention: mutable `r: int16 = 0`, `g: bool = false`, `h: bool = false`, `den: int16 = 0`. Other typed inputs and retained outputs are specified per row. All successful finite runs expect Halted at the named source exit or falloff, zero stack, and little-endian live RAM. For example, r=11 means `0B 00`. “Reject” means a compilation diagnostic, matching primary/related spans and no selected deployable image. Existing ACT keys retain their meanings. The descriptive triggers below correspond to the final diagnostic keys in the feature registry and observations.

Use the 256-byte target for small cases and the accepted 4,096-byte target when code plus data requires it, both with two top bytes reserved. Record the chosen target. Arithmetic in the expected results below uses mathematical integers followed by the declared type's accepted conversion. Collect actual instruction counts, cycles and branch/loop visits from the AVM trace. No numeric cost for new machine code is assumed.

## A · Blocks, if statements and main exits

| Case | Source and input | Independent expectations |
| --- | --- | --- |
| F73-A1 | `var x: int16; if g { if h { x = 11 } else { x = 12 } } else if h { x = 13 } else { x = 14 }; r = x` | Both condition operands are bool. For (g,h) = TT, TF, FT, FF expect r=11,12,13,14. Exactly one arm store. Each executed condition has one evaluation per visit. |
| F73-A2 | `var x: int16; if g { x = 7 }; r = x`. Repeat with literal true. Then add `else { return }` to the g version. | First two reject ACT-UNASSIGNED at the final x, related to its declaration. With return, g=true gives 7, false halts at return with r=0. Only the assigned predecessor reaches the read. |
| F73-A3 | `{ let t = 2; r += t }; { let T = 3; r += T }`. Append `r = t` in a separate build. Another variant declares local `R` in a nested block. | Independent int16 bindings yield 5. The appended read rejects ACT-NAME. Nested R rejects ACT-SHADOW against global r, with both spans. Test a duplicate in one scope as well. |
| F73-A4 | `r = 3; halt if g; r = 4; return if h; r = 5` | True g gives 3 at explicit halt. False g / true h gives 4 at return. Both false give 5 at falloff. Conditional exits retire the observed guard path only. No SYS, RET or later store on a taken exit. |
| F73-A5 | `var x: int16; halt; r = x`. Replace x at the read with `missing`, then with `true`. Separately try `if 1 {}` and `return 1`. | Original halts with r=0, no reachable read. Dead unknown name and bool assignment reject ACT-NAME and ACT-TYPE respectively. Integer guard rejects ACT-TYPE. Valued main return rejects at its operand. |
| F73-A6 | Put newline between closing brace and `else` in A1, then a semicolon there instead. Remove the braces around one arm in another variant. | Newline preserves the chosen arm. Semicolon before else and missing braces diagnose at the unattached keyword or missing opening brace. Verify token spans after multiline comment trivia. |

## B · Value conditionals

| Case | Source and input | Independent expectations |
| --- | --- | --- |
| F73-B1 | `let x = if g { uint8(255) } else { 1 }; r = 2 * if h { 3 } else { 4 } + int16(x)` | HIR x is uint8. Product, sum and r are int16. For TT, TF, FT, FF expect r=261,263,7,9. Two joins in distinct expression positions. |
| F73-B2 | With int32 output w, `w = if g { int16(-1) } else { uint16(65535) }`. Use typed int64 and uint64 arms in another build, and bool versus integer in a third. Omit else in a fourth. | Mixed word arms join as int32. True gives `FF FF FF FF`, false `FF FF 00 00`. Both incompatible pairs reject ACT-TYPE, missing else diagnoses at the incomplete value conditional. |
| F73-B3 | Global `w: uint64 = 99`. `r = 7; w = uint64(65536) * 2 + if g { uint64(7) / uint64(0) } else { uint64(3) }` | Join and outer sum uint64. False gives 131075 (`03 00 02 00 00 00 00 00`), r=7. True faults DivisionByZero at inner slash with w still 99 and r=7. In both paths multiplication completes once. Fault path runs zero division passes. Inspect neighboring bytes and the outer value live across the split. |
| F73-B4 | `const k = if true { 4 } else { 1 / 0 }`, then `r = k`. Replace false arm with den. Separately switch guard to false with the original divide. | Original k is int16, r=4, no runtime divide. Stored den rejects ACT-NONCONST-INIT even if skipped. Selected required zero divide rejects ACT-CONST-DIVZERO at slash. Unknown names, invalid operand types and mandatory overflow on a reached expression produce their own positioned diagnostics. |
| F73-B5 | `r = if g and (den != 0) { 12 / den } else if h { 6 } else { 3 }` | With g=true, h=true, den=0 expect 6. With g=true, den=3 expect 4 and no read of h. Both guards false give 3. Check skipped operator PCs, not just output. Compare exact trace totals for each input. |

## C · Loops and transfers

| Case | Source and input | Independent expectations |
| --- | --- | --- |
| F73-C1 | `var x: int16; while g { x = 7; break }; r = x`. Replace while with `repeat { x = 7 } until true`. Then insert `break if g` before its store. | While version rejects ACT-UNASSIGNED on zero-trip edge. Post-test gives 7 and enters once. Early break variant rejects on the path directly to the exit. A while loop incrementing initialized r with g=false takes zero trips and preserves 0. |
| F73-C2 | `loop { var x: int16; if g { x = 3; continue }; r = x; break }`. Positive variant `repeat { var x = 1; x++; r += x } until r >= 6`. | The first rejects at x in `r = x`, even if the reused physical slot held 3. Positive variant gives r=6 in three trips, with x reinitialized to 1 each time. |
| F73-C3 | `outer: repeat { r++; loop { continue outer if r < 3; break }; r += 10 } until r >= 2` | r=2. First and second inner visits continue to the **outer test**. No `+= 10` store. A continue directly to the outer body would produce 13. A variant using `break outer` instead exits with r=1 and zero post-tests. |
| F73-C4 | `while g { break }; continue`. Try `break absent` in a loop, `break outer` after outer ends, two nested active loops named `outer`/`OUTER`, and `repeat { let b = true } until b`. | First three reject at the transfer/target. Duplicate name diagnoses with both spans. Post-test b rejects ACT-NAME. A guard such as `break if 1` rejects ACT-TYPE even with a legal target. |
| F73-C5 | `r = 7; loop {}; r = 99` | Compile successfully. From entry step at most 1,000 successful instructions, then stop in the harness. Expect r=7, no HALT or fault, trace repeatedly in the loop, exactly 1,000 retired, actual cycles recorded. A second observation window advances the same loop. No program completion cost, no injected HALT. |
| F73-C6 | Euclidean algorithm below, also run with initial b=0 on the same image. | First input visits the while body three times. With b=0 it skips all mod sites. Per-invocation bounded numeric work and an unavailable whole-program bound can coexist. |

**F73-C6 · Euclidean greatest common divisor**

```text
var a: uint32 = 1071
var b: uint32 = 462
var gcd: uint32 = 0
var trips: uint16 = 0
main {
    while b != 0 {
        let next = a mod b
        a = b
        b = next
        trips++
    }
    gcd = a
}
```

By Euclid's identity, the remainders are 147, 21 and 0. Expect the inferred local type uint32. At HALT a=gcd=21 (`15 00 00 00`), b=0 and trips=`03 00`. The current restoring remainder kernel takes 32 passes per nonzero-divisor invocation, giving 96 observed passes for this lowering. With b edited to zero at entry, gcd=1071 (`2F 04 00 00`), b=0, trips=0 and the site is skipped. Record both measured path totals. A compiler claiming a whole-program bound needs its own proof.

## D · Counted repeat and inclusive integer range

| Case | Source and input | Independent expectations |
| --- | --- | --- |
| F73-D1 / RC-009 | Global `n: int16 = 4`. `repeat n as i { r = r * 10 + i; n = 0 }`. Repeat with input n=0 or −2. | Count read once. Positive run exposes int16 indices 0,1,2,3 and gives r=123 (`7B 00`), n=0. Other two take zero trips, r=0, n unchanged. With no index and `r++` in the body, n=4 gives r=4. |
| F73-D2 | `const n = 1 - 2`, then `repeat n {}`. Try bare −1 and computed `repeat (1 - 2) {}`. Try `repeat uint64(4294967296) as i { r = int16(i); break }`. | Negative required count diagnoses ACT-CONST-RANGE at the count. Wide positive count executes once before break, i is uint64 zero, r=0. Inspect one body entry and absence of truncated word-count gating. |
| F73-D3 | `repeat 2 as i { i++ }`; `for j in 1..2 { j = 0 }`; `for j in 1..2 { j += 1 }`. Alternatively read i or j after its loop. | Reject ACT-IMMUTABLE at each target with related iteration declaration. Post-loop read rejects ACT-NAME. Reusing an enclosing binding name rejects ACT-SHADOW. Bool count, endpoint or step rejects ACT-TYPE. |
| F73-D4 | Globals `lo: int16 = 2`, `hi: int16 = 7`, `s: int16 = 2`. `for i in lo..hi step s { r = r * 10 + i; lo = 9; hi = 0; s = -1 }` | Exactly one source read each, in lo,hi,s order. Index i int16 visits 2,4,6. At HALT r=246 (`F6 00`), lo=9, hi=0, s=−1. No overshoot store. With default step and original bounds, expect six visits 2 through 7 (use a trip counter). |
| F73-D5 | With typed mutable endpoints and a count output, exercise 5..2 step +1, 2..5 step −1, 4..4 step −3, 5..1 step −3. | Trip counts 0,0,1,2. Index sequences empty, empty, [4], [5,2]. A one-point range takes one trip in either direction. Check both header and final advance/exit PC. |
| F73-D6 | For each W=8,16,32,64 use same-typed signed endpoints MAX−1..MAX step +1 and MIN+1..MIN step −1. Repeat unsigned UMAX−1..UMAX and 1..0 step −1. Write each i to a retained output of type T and increment int16 r. | T is the endpoint type, including byte types. Each takes exactly two trips, r=2. Last is MAX, MIN, UMAX or zero respectively. For W=64 unsigned ascent the last bytes are eight FF. Signed descending last is `00 00 00 00 00 00 00 80`. A bounded harness catches unintended wrap. |
| F73-D7 | At W=64 run unsigned (UMAX−1)..UMAX step 2, signed MAX..MIN step int64(MIN), and unsigned 1..0 step int64(MIN). Also uint8 0..255 step uint64(4294967296). | Sequences [UMAX−1], [MAX,−1], [1], [0]. Full-width magnitude checks handle overshoot and the unrepresentable signed absolute value of MIN. In a separate proof test, mathematical 0..UMAX step +1 has 2⁶⁴ values. Check bound representation independently without attempting that many trips. |
| F73-D8 | `r = 5; for i in 9..1 step s { r = 6 }; r = 7`, with stored int16 s=0. Separately use `step (2 - 2)` and s=+2. | Under F8, dynamic zero halts at the mapped invalid-step site with r=5, zero body visits, no CPU fault. Constant zero rejects ACT-CONST-RANGE. Positive wrong direction skips to continuation, r=7. |
| F73-D9 | `for i in (1 / den)..(2 / den) step (3 / den) { r++ }` with zero den. Vary only the zero divisor position across three images, using separate stored divisors at the three slashes. | First reached zero faults at its own slash. Earlier operands complete once, later operands and all body/continuation stores have zero visits. r=0 throughout. Four distinct dynamic inputs to one such image can cover all three fault sites plus success. |
| F73-D10 | `outer: for j in 1..3 { repeat 2 as i { continue outer if i == 1; r += j } }`. Substitute `break outer` in a second build. | Continue uses outer range advance exactly once, r=6 for three outer entries. Break gives r=1 with one outer entry. Distinct hidden slots for live j and i. Test a same-target counted continue on its last index to cover its advance/exit edge. |

For D6–D7 instantiate MAX, MIN and UMAX as correctly typed endpoints and step values in each complete source. Generate independent short expected sequences with mathematical integers. Include mixed int16/uint16 endpoints joining as int32 and an int64/uint64 pair rejected at the range header. Trace body entry as well as final RAM so an accidental extra endpoint visit cannot pass.

## E · Match

| Case | Source and input | Independent expectations |
| --- | --- | --- |
| F73-E1 | Global `b: uint8 = 0`. `match b { case 0, 3..5 { r = 1; b = 8 } case 8 { r = 2 } }`. Inputs b=0,4,8,7. | r=1,1,2,0 respectively. One subject read, at most one arm. The mutation to 8 in the first arm never selects the next. With `var x: int16` assigned only in the listed arms, a following read rejects ACT-UNASSIGNED on the no-match path. |
| F73-E2 | `let v = match b { case 0..254 { uint8(4) } case 255 { 5 } }; r = v` with uint8 b=254 or 255. Remove 254 from the covered domain. Separately match bool g with false and true singletons. | Exhaustive uint8 expression has uint8 type and gives 4 or 5. A one-value hole diagnoses nonexhaustive match. Two bool cases suffice. Include a final redundant default with a well-typed faulting runtime expression and confirm it is never executed. |
| F73-E3 | Match uint8 with `case 1..4` and `case 4, 9`. Try `case 7, 7`, `case 4..1`, `case 256`, `case true`, `case den`, and duplicate or non-final defaults, independently. | Diagnose overlap at the second 4 with the first interval's span, duplicate item with both spans, reversed interval, out-of-range value, incompatible case type, nonconstant case, or invalid default placement respectively. Explicit `uint8(256)` and 0 also overlap. |
| F73-E4 | `r = match den { case 0 { 4 } default { 12 / den } }` with den=0 or 3. Change denominator in the default arm to zero in a separate fixture with r initially 99. | Both original inputs give 4 and HALT. Only den=3 executes division. For changed default and den=3 expect DivisionByZero at its slash with r=99. Check both skipped arm name/type errors and required-evaluation variants as for B4. |
| F73-E5 | Partition uint64 at its top endpoint, using `case 0..18446744073709551614` and `case 18446744073709551615`, yielding 1 and 2. | Complete coverage by subject-context numerals with no endpoint+1 wrap. With max−1/max get r=1/2, result type int16. Removing the last singleton diagnoses a gap. |

## F · Restricted goto

In the abbreviated source below a semicolon after `name:` ends a standalone label statement. Also exercise the same label on a line of its own.

| Case | Source and input | Independent expectations |
| --- | --- | --- |
| F73-F1 | `again:; r++; goto again if r < 3; goto done; r = 77; done:; r += 2` | HALT with r=5. Back edge taken twice, guard false once, skipped assignment has zero visits. Report an unavailable bound unless independent analysis proves the cycle bound. |
| F73-F2 | `var x: int16; goto use if g; x = 2; halt if h; use:; r = x`. In another version assign x before the guarded jump. | Original rejects at x, including the predecessor that jumps over its assignment. With x initially assigned 1, g=true gives r=1, false g / true h gives 0 at halt, both false give 2. |
| F73-F3 | Jump into child/sibling blocks, to a loop name, an unknown label or a raw address. Cross `let k = 1`, `const k = 1` or `var k: int16` in the retained scope, forwards and backwards. Try two general labels differing only in case. | Reject each at the target, barrier or duplicate name with related spans when available. `{ let k = 1; r = k; goto done }; r = 77; done:; r++` legally exits to ancestor, drops k and yields 2. |
| F73-F4 | `goto live; halt; live:; r = 9`. Separate fixture `halt; dead:; goto dead`. | First gives 9 and halts at falloff, second halts immediately with r=0. The dead cycle has no effect on a reachable finite cost proof. |
| F73-F5 | `goto second if g; first:; r++; goto end if r >= 3; second:; r++; goto first; end:; halt` | Two entries to the cyclic region. False g visits first, second, first and halts with r=3. True g visits second, first, second, first and halts with r=4. A single observed finite path cannot establish a maximum. Exercise worklist convergence and deterministic label layout. |

Before accepting each slice, add its concrete complete programs, expected spans/types, mapped live bytes, observed terminal PCs, instruction/cycle totals and decoded branch traces to its evidence. Independently validate any claimed upper bound, including entry/exit cost and nested kernel composition. Compare each new result against the expectations above and document any owner-approved change. Preserve the accepted numeric fixtures and CSVs. [Per-slice verification gate](../PHASE-0.7.3-PROPOSAL.md#common-verification-gate-for-each-slice)
