# Phase 0.7.3 · Control Flow

**The complete increment is ready for owner review.** The owner accepted Slice A and authorized B through F together. All 37 F73 reference families passed. The final gate ran 26 Slice A executions and 25 positioned diagnostic variants, plus 104 B–F serialized AVMI executions and 68 diagnostic variants. One additional compile-only proof covers the complete uint64 range. All 46 numeric reference cases, the binary controls and the three accepted measurement files passed at every internal gate. [Reference oracles](actscript/CONTROL-FLOW-REFERENCE-CASES.md) · [Per-execution evidence](actscript/PHASE-0.7.3-OBSERVATIONS.jsonl) · [Owner decisions](PHASE-0.7.3-PROPOSAL.md#owner-decision-checklist)

## Slice results and recovery

The checkpoint counts below are cumulative for the B–F harness at the time of each gate. A ran separately throughout. Additional cross-feature cases and trace checks joined the final gate. Each ZIP under `.tools/phase073-checkpoints` contains the repository source tree for that milestone, including uncommitted source and tests. Extract it into an empty directory to recover that version. The F snapshot includes the final observation file and precedes this report.

| Slice | Verified feature and reference families | Runs / diagnostics at gate | Source ZIP SHA-256 |
| --- | --- | ---: | --- |
| A | Accepted blocks, branches and main exits · A1–A6 | 26 / 25 | `8440ff421526355b5624c8a88ded6d9e93f9dde0433049dba9fa8d4c9305d84b` |
| B | Scalar value conditionals · B1–B5 | 12 / 5 | `0e56aaf74a18582baf71a404549c0a947a9e32a2e5b19be37e4858a0eb206fba` |
| C | General loops and named transfers · C1–C6 | 20 / 14 | `495e9760e98e7d0a9485e028be1363e72a8ec2f3dff97771c0b45964a76b4300` |
| D | Counted repeat, inclusive ranges and InvalidRangeStep · D1–D10 | 61 / 26 | `857e68accb50c608947a0ac5e47a637b78a44ce0a4aafdcc2f550cc51fc03b8c` |
| E | Statement and expression match · E1–E5 | 78 / 41 | `b1c6658ae5c5836f13df70f9136acdc2b596aa09af419e17537c68b8425d957a` |
| F | Restricted goto and full interaction suite · F1–F5 | 104 / 68 | `dfa6eb0d04f2e64ecbd3b9582cd38a8278512efb99cc038628bbdc6f6a585a31` |

## Implemented rules and compiler structure

- **A and B.** Case-insensitive lexical binding, declaration-order visibility and declaration kills extend through every new construct. Statement conditions and guards require bool. Value conditionals are primary expressions with one expression per arm and a mandatory else. Binding checks each arm, joins scalar types without a destination context and attaches any final conversion to the arm result. An unselected runtime arm performs no reads or arithmetic. Required constant evaluation checks eligibility in all arms and charges the existing evaluator budget on the selected path. [Binding](../actscript/BindingExpressions.cs) · [Constant evaluation](../actscript/ConstantEvaluator.cs) · [Slice A report](PHASE-0.7.3A-REPORT.md)
- **C.** Named transfers resolve to currently enclosing loops. Continue goes to the pre-test, body entry, post-test or advance appropriate to that loop. A repeat/until test cannot read a body-local binding. An unbounded loop can execute indefinitely. The C5 harness observed 1,000 instructions, then stepped the same processor for another 1,000. It remained paused between observations with r=7. [Loop fixtures](../tests/actscript/FlowChecks.cs)
- **D.** Counts are captured once, with negative constant counts diagnosed and nonpositive runtime counts skipping the body. The optional read-only index has the count type. Ranges capture start, end and step in order. Signed endpoints use sign-bit bias to map them to unsigned ranks for distance tests. The unsigned step magnitude and remaining distance are compared at a width covering both. The compiler emits the next index only after proving it representable. Constant trip counts use a private countdown holding N−1 for a positive N. This also accommodates 2⁶⁴ trips in a uint64 slot. The borrow fixture inspected all eight countdown bytes after subtracting one from 2³². [Binding and range arithmetic](../actscript/Iteration.cs) · [Machine countdown](../actscript/TripLowering.cs) · [Boundary fixtures](../tests/actscript/IterationChecks.cs)
- **E.** A match samples its bool or integer subject once. Binding evaluates required case endpoints, checks final representability and rejects intersecting intervals with both source locations. Summing the cardinalities of disjoint closed intervals in Int128 proves complete coverage even at uint64 maximum. The comparison chain has one no-match edge for a partial statement. Exhaustive dispatch uses its final covering arm as the remaining alternative. A redundant default still binds and type-checks. Value matches use the same scalar join as value if. [Match binding](../actscript/Match.cs) · [Case and coverage fixtures](../tests/actscript/MatchChecks.cs)
- **F.** Label definitions and uses retain the containing block, spelling, source position and declaration set. Resolution checks the main-wide label namespace, scope ancestry and the symmetric declaration barrier before final graph analysis. Guarded and backward jumps participate in assignment facts. F5 exercised a region with two entries. F4’s unreachable self-cycle contributed zero instructions to the executed image. [Label resolution](../actscript/Labels.cs) · [Transfer fixtures](../tests/actscript/LabelChecks.cs)

The pipeline remains ActScript → AST → typed HIR → MIR → LIR → ActASM → existing assembler → AVMI → AVM-16. The binder creates stable symbol and scope IDs. The MIR schedule uses independent block IDs, explicit terminators and predecessor-keyed typed values. The graph verifier checks edge coverage, dominance, operand types, private countdown ownership, initialization and advance destinations. The fixed-point worklist intersects reachable predecessor outputs, applies declaration kills and successful stores, then checks reads. Detached source continuations allow a forward goto to make text after a halt reachable. The emitter selects only reachable blocks. Binding and required evaluation still visit dead source. Sixteen malformed MIR schedules exercised verifier rejection before assembly. [MIR construction](../actscript/Mir.cs) · [Verifier and dataflow](../actscript/MirGraph.cs) · [Negative verifier fixtures](../tests/actscript/BlockChecks.cs)

General value joins use leased scratch for edge results and preserve live outer values across the split. Wide values retain their low-first 16-bit limbs. The existing short-circuit encoding and arithmetic kernels continue to serve their original callers. Persistent loop state and captured subjects have deterministic, disjoint slots. The external map records lexical IDs, source spans, private control targets, loop roles, explicit transfers and the special terminal reason. A debugger can attribute an elided edge through MIR and a shared successor address. Stack allocation and measured stack usage were zero throughout. [LIR](../actscript/Lir.cs) · [Assembler validation and layout](../actscript/Backend.cs) · [Report fields](../actscript/Emission.cs)

## Actual executions

Each observation starts from a decoded serialized AVMI. Input variants edit named mutable globals at paused entry. The harness compared every expected output byte in live RAM, reconciled instruction retirement and cycles against the decoder, and checked a constant stack pointer. It independently reassembled 74 distinct B–F listings with the ActASM CLI, including the full-domain proof image. The JSON Lines evidence includes complete source, input edits, inferred-type checks where requested, terminal PC/source, image identity, exact footprint, measured scratch, taken branch edges and visit counts, local kernel observations, proven bounds and diagnostic spans. Block visit counts in the file refer to the physical PC; empty blocks can share it. A1–A6 have their own trace and result tables. [Observations](actscript/PHASE-0.7.3-OBSERVATIONS.jsonl) · [A measurements](PHASE-0.7.3A-REPORT.md)

| Case and input | Observed outcome | Last observed PC | Static instructions | Code / data area / AVMI bytes | Retired / cycles |
| --- | --- | ---: | ---: | ---: | ---: |
| B1 g=1 h=1 | r=261, falloff | 120 | 33 | 111 / 10 / 135 | 29 / 42 |
| B3  | w=131075 r=7, falloff | 854 | 219 | 811 / 44 / 869 | 1815 / 2897 |
| B3 g=1 | w=99 r=7, fault / | 405 | 219 | 811 / 44 / 869 | 1798 / 2860 |
| C5  | r=7, prefix | 12 | 3 | 11 / 4 / 29 | 1000 / 1001 |
| C6  | a=21 gcd=21 b=0 trips=3, falloff | 412 | 103 | 383 / 30 / 427 | 2561 / 3899 |
| C6-zero b=0 | a=1071 gcd=1071 b=0 trips=0, falloff | 412 | 103 | 383 / 30 / 427 | 29 / 47 |
| D4  | r=246 lo=9 hi=0 s=-1, falloff | 425 | 113 | 404 / 22 / 440 | 226 / 317 |
| D8  | r=5, invalidrangestep | 78 | 107 | 382 / 18 / 414 | 16 / 22 |
| D8-direction s=2 | r=7, falloff | 399 | 107 | 382 / 18 / 414 | 37 / 49 |
| D10  | r=6, falloff | 337 | 88 | 318 / 20 / 352 | 249 / 326 |
| E5 u=18446744073709551614 | r=1, falloff | 417 | 102 | 378 / 40 / 432 | 83 / 136 |
| F4-dead  | r=0, halt | 4 | 1 | 1 / 4 / 19 | 1 / 1 |
| F5  | r=3, halt | 88 | 26 | 85 / 4 / 103 | 36 / 45 |
| F5 g=1 | r=4, halt | 88 | 26 | 85 / 4 / 103 | 42 / 53 |
| F-combined  | r=14 w=14, falloff | 736 | 190 | 697 / 40 / 751 | 1963 / 2998 |

The data area includes globals, locals, hidden state, alignment and scratch. D10 used 4 global bytes, 14 local bytes (10 hidden) and 2 scratch bytes. Its nested-continue fixture executed 249 instructions in 326 cycles. The independently checked conservative program bound was 597 instructions and 789 cycles. D8 used 6 global, 6 local and 6 scratch bytes, leaving 3,694 free on the 4,096-byte target with two reserved bytes. The invalid-step path accessed zero scratch bytes. Small reference images also ran on the 256-byte target with two reserved bytes.

### Euclidean GCD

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

The mathematical remainders are 147, 21 and 0. The emitted image made three visits to the remainder site and 96 visits to its 32-pass kernel header at decimal PC 169. The final gcd bytes were `15 00 00 00`. Editing b to zero on the same image skipped the entire kernel. The local upper bound was 1,033 instructions and 1,615 cycles per invocation. Both inputs have the same unavailable whole-program bound. The F-combined fixture exercised a range containing a counted repeat, a match-valued wide update, conditional values and a guarded goto to an enclosing scope. Both retained results were 14. [Combined source](../tests/actscript/LabelChecks.cs)

### Generated terminal code

D8 executed `r = 5; for i in 9..1 step s { r = 6 }; r = 7` with a stored int16 step of zero. These are the last seven instructions actually visited. Addresses and instruction bytes are hexadecimal.

```text
0036  11 01 00 00   MOVI R1, 0x0000
003A  37 00 01      CMP R0, R1
003D  11 00 01 00   MOVI R0, 0x0001
0041  41 48 00      JZ 0x0048
0048  38 00 00      TEST R0, R0
004B  41 4F 00      JZ 0x004F
004E  01            HALT
```

The external map identifies PC `004E` with reason `InvalidRangeStep` and the source step operand. The existing processor entered Halted with r=5. On the same image s=2 took zero trips and finished at falloff with r=7. The wide-step variant distinguished zero from 2³² with identical low words. B3 exercised a different outcome: a selected division fault kept its original slash attribution and the old eight-byte destination. [Terminal and fault observations](actscript/PHASE-0.7.3-OBSERVATIONS.jsonl)

## Cost proof boundaries

Static layout and instruction counts come from the assembled bytes. Forward control flow uses maxima over successors, ending the path at each HALT. Private arithmetic kernels retain their validated single-entry counter and decrement proof. Source back edges with no validated bound produce an unavailable result carrying a reason and span. A closed image with no reachable HALT or fault site reports indefinite execution.

For recognized constant counts and ranges, the verifier checks the emitted initializer limbs, complete zero test, subtract-with-borrow sequence, private storage references and permitted branch entries to the countdown and header. It checks these against instructions already decoded from the image. Every continuing header back edge must pass through the advance. The program bound conservatively sums machine costs, multiplying visits inside nested certified regions by their per-invocation limits and allowing for header/exit overhead. An uncertified backward edge suppresses that total. The proof assumes entry at the declared PC, ISA 1.1 timings, and ordinary compiler control of code, registers and private state. Dynamic counts/ranges, data-dependent while loops and arbitrary goto cycles can retain unavailable whole-program bounds. The measurement of a finite run never supplies a proof. [Local proofs](../actscript/PathCosts.cs) · [Counted-region certification](../actscript/TripCosts.cs)

The compile-only 0..uint64(MAX) fixture yielded exactly **18,446,744,073,709,551,616** as its body-entry upper bound. Its static image has 756 code bytes, an 804-byte payload and an 818-byte AVMI. The certified program upper bounds were 2,914,585,563,646,109,155,529 instructions and 4,740,813,226,943,354,765,641 cycles. The report serializes these integers as decimal strings. The fixture checks the trip count independently and reassembles the image. Feasible two-trip executions at both endpoints complement that proof. [Range fixtures](../tests/actscript/IterationChecks.cs)

## Compatibility and regression results

Every B–F checkpoint passed the standalone compiler CLI build, Godot .NET build, standalone contract, AVM (117 golden vectors), ActASM and ActScript suites, and seven scheduled headless Godot runs. Physics, firmware, contract, AVM and ActASM ran at 60 fixed FPS. Sensors ran at 30 and 120. The driver returned 0 at each gate. The Godot invocations logged failures opening their per-user log and reading the Windows root certificate store. All seven success markers were present at every checkpoint. Verification was headless and processor-based. Graphical and physical-hardware checks were outside this assignment. [Regression driver](../scripts/dev.ps1)

The publication checks compared five artifacts in separate working directories, reassembled through the standalone ActASM CLI, resolved live RAM and terminal PCs, rejected mismatched source/image/map/target identities and checked exact-fit versus one-byte-short targets. Failed publications selected a failed status and recovered the original identity on retry. The six flow publication controls exercised exact-fit payloads of 59, 97, 59, 110, 130 and 62 bytes for A through F respectively. During E verification the reserved-name fixture caught a misplaced parser keyword check. It was corrected and the complete E gate rerun before F. [Publication checks](../tests/actscript/CliChecks.cs)

RC-001 retained its 52-byte AVMI, 30 in live RAM, and 9 retired instructions in 14 cycles. All N72-01–46 expectations and accepted binary controls passed. The harness compared independently generated measurement bytes at each gate. Separate final exports matched the accepted files byte for byte.

| Numeric baseline | Measurement rows | SHA-256 |
| --- | ---: | --- |
| [B](actscript/PHASE-0.7.2B-MEASUREMENTS.csv) | 353 | `93ba3f15ac729467e5cbc220e2e546092617da04fd1213a0988d08434f61ed32` |
| [C](actscript/PHASE-0.7.2C-MEASUREMENTS.csv) | 425 | `72214ea44e733f13c34081b6de61ee460f316afd542f28a30b3bf73017b31a49` |
| [D](actscript/PHASE-0.7.2D-MEASUREMENTS.csv) | 287 | `631d705ce9797c5ed357a17e83b1b2492dc04fa51e0ed796bd3c9299c68c5e9e` |

### Reproduction

```powershell
dotnet build tools/actscript/ActScriptCli.csproj --nologo
.\scripts\dev.cmd -Task Test
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --flow-evidence .tools/flow-observations.jsonl
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --slice-b-measurements .tools/verify-073-b.csv
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --slice-c-measurements .tools/verify-073-c.csv
dotnet run --no-build --project tests/actscript/ActScriptChecks.csproj -- --slice-d-measurements .tools/verify-073-d.csv
```

The local gate logs are `.tools/phase073B-gate.log`, `phase073C-gate.log`, `phase073D-gate.log`, `phase073E-verified-gate.log` and `phase073F-verification-gate.log` in the same directory.

## Limits and owner gate

The owner accepted the tested 128-block nesting depth including main as a current compiler implementation limit. The required-expression evaluator retains its 65,536 evaluated-node budget. Static slots remain distinct and hidden state contributes to RAM fit. Constant trip recognition currently covers checked counts and literal/conversion endpoint chains with a known step. Branch sums and nested-region bounds can exceed the most expensive feasible execution.

The full Phase 0.7.3 implementation awaits owner acceptance. SOURCE-01, future protection profiles, deferred numeric features, aggregate iteration, ordinary functions and their ABI, generalized error handling/debugger presentation, further optimization and robot integration retain their existing gates. AVM-16 ISA 1.1, AVMI v1, Robot ABI 1.0, Robot Contract 1.0 and host release behavior retain their accepted semantics. Phase 0.7.4 requires a new assignment. [Specification](actscript/SPEC.md) · [Feature registry](actscript/contracts.json) · [Open issues](actscript/OPEN-ISSUES.md) · [Roadmap](ROADMAP.md)
