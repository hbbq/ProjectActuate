# Accepted design register

117 reconstructed individual decisions. Status is accepted design, not normative or implemented. Steps 1–13 derive from detailed conversation summaries; 14–16 from visible exchanges. Labels are normalized English descriptions, not verbatim option labels. Details marked proposed/open are not independently ratified. Source completeness requires original transcript reconciliation.


## 1. Program structure

### 1.1 — B: Explicit main
Exactly one main block; no executable top-level statements; main is not an ordinary callable function; no CALL/RET entry.

### 1.2 — B: Separate robot profile
Robot definition is a separate compile target argument, not a program import; ordinary libraries imported explicitly; same source may target different profiles.

### 1.3 — A: Single execution
Main executes once and ends in HALT; no implicit loop.

### 1.4 — A: Static initialization
Global initializers must be constant; initial RAM image contains values, no hidden initialization code; CPU reset preserves live RAM, reload restores image.

## 2. Syntax

### 2.1 — C: Statement separators
Newline or optional semicolon; multiple statements per line with semicolon; multiline expressions when parenthesized or clearly incomplete; closing brace can terminate statement.

### 2.2 — A: Mandatory braces
All blocks require braces; indentation is nonsemantic.

### 2.3 — C: Case insensitive language
Identifiers and keywords case insensitive; tools restore canonical spelling; unit symbols and string contents case sensitive; external contract IDs retain exact case.

### 2.4 — C: Comments and documentation
Support //, /* */ and /// documentation comments; plain text documentation exposed to language services.

## 3. Types

### 3.1 — C: Integer types
bool occupies one byte; signed and unsigned 8/16/32/64-bit integers; multiword operations emitted only as needed.

### 3.2 — B: Type inference
Default integer int16, widen to int32/int64 as necessary; explicit annotations; variable type fixed at declaration.

### 3.3 — B: Safe implicit conversion
Implicit conversions only when range-preserving; constants adapt if representable; lossy conversion explicit. Proposed common arithmetic type holds both full operand ranges, at least 16 bits; int16+uint16→int32, uint8+uint8→uint16, int64+uint64 error; contextual literal adaptation. Exact casts and compound assignment open.

### 3.4 — B: Fixed point
Fixed-point arithmetic; no initial floating point support.

### 3.5 — A: Decimal fixed point
Decimal scaling rather than binary fractional scaling.

### 3.6 — C: Configurable precision
Default three decimal digits; fixed16/32/64 with optional precision e.g. fixed16<1>; smallest default width >=16 fitting literal. Valid scale bounds open.

### 3.7 — C: Rounding
Truncate toward zero by default; explicit Round/Floor/Ceil etc.; compile-time and runtime numeric semantics align; avoid premature precision loss before explicit rounding.

## 4. Units

### 4.1 — C: Extensible units
Automatically available standard dimension/unit library; custom dimensions and units; compile-time abstraction only.

### 4.2 — C: Base units and widths
Fixed base unit per dimension, selectable integer width e.g. Distance<int16> in mm; infer larger widths where needed; ABI narrowing rules open.

### 4.3 — B: Declared dimension algebra
Explicit dimensional relations, inverses when unambiguous; no automatic creation of undeclared dimensions.

### 4.4 — B: Explicit unit conversion
Method-like .In(cm), .Raw, constructor Distance(203, cm); no implicit conversion to dimensionless number; return type and rounding details open.

### 4.5 — B: Standard robotics/physics/electronics units
Standard dimensions and units; exact base units, relation list and representations to formalize. Timestamp distinct from Duration; PowerRatio distinct from physical Power.

## 5. Variables

### 5.1 — C: Definite assignment
Uninitialized local variables permitted with compile-time definite assignment; no hidden zeroing or runtime check; global constant initialization.

### 5.2 — B: Lexical scope
Block scope; no shadowing visible symbols including globals, parameters and components; independent scopes may reuse names.

### 5.3 — C: const, let, var
const compile-time constant; let immutable binding initialized at declaration; var mutable, may initialize later; no implied hardware protection.

### 5.4 — B: Static locals
static var persists across calls, constant initializer in image, block scope; reset preserves, reload resets; storage chosen according to semantics.

### 5.5 — B: Explicit RAM addresses
Automatic placement by default; optional fixed address for global/static; overlap and reservations checked; no ordinary register binding.

## 6. Expressions

### 6.1 — D: Wraparound arithmetic
Runtime integer wraparound by default; explicit Checked/Saturate forms; constant overflow normally diagnostic; ABI validation separate; optional optimizer folding must preserve runtime semantics.

### 6.2 — A: Division by type
Integer division truncates, fixed-point division retains specified precision; same-dimension ratio fixed dimensionless; no power operator initially, math library; constant division by zero error, actual runtime division zero processor fault.

### 6.3 — B: Boolean logic
Strict bool and/or/not/xor; and/or short circuit, xor evaluates both; left-to-right.

### 6.4 — C: Bitwise operators and helpers
& | ^ ~ << >>, GetBit/SetBit/ClearBit/FlipBit and bit property assignment; bit 0 LSB; signed right arithmetic, unsigned logical; .Raw for quantities/fixed; binary/hex separators; dynamic index and shift bounds open.

### 6.5 — C: Compound assignment
Compound assignment and standalone postfix ++/--; ++/-- integer only; no assignment expressions; target evaluated once; narrowing rules open.

### 6.6 — B: Evaluation and effects
Left-to-right arguments; preserve observable operations and ordering, no elimination/duplication; pure computations optimizable; timing not identical across profiles; argument evaluated once.

### 6.7 — B: Operators and precedence
% reserved for percent unit; mod and mod= remainder. Proposed precedence: grouping, member/index/call, unary +/-/~, */mod, +-, shifts, &, ^, |, relational, equality, not, and, xor, or; binary left associative.

## 7. Control flow

### 7.1 — C: Conditional expression
if/else if/else statements and value expressions; else mandatory for value form; compatible result types.

### 7.2 — C: Loops
while, loop, repeat { } until condition; no hidden waits.

### 7.3 — B: Counted repeat
repeat n as i, optional read-only index starts zero; n evaluated once; negative constant error, negative dynamic zero; optional unroll.

### 7.4 — B: Range and array iteration
Inclusive for i in 1..10 step 2; array iteration for value in values as i; read-only iteration bindings; bounds and step once; default +1 integer; fixed/dimension explicit step; zero invalid, wrong direction zero iterations; no overflow-induced infinite loop; no C-style for.

### 7.5 — C: Named loops
Named loops, break/continue optional label and if condition; target enclosing loop only.

### 7.6 — C: Match
Statement/expression match with constant cases, multiple values/ranges, no overlap/fallthrough; subject once; default required when expression not exhaustive; compiler chooses implementation.

### 7.7 — B: Restricted goto
Labels forward/backward, conditional goto; same function; no entering blocks or bypassing initialization; no raw-address goto.

### 7.8 — C: Return and halt
Return from function or main; halt entire program; conditional forms; stopping drive remains separate.

## 8. Functions

### 8.1 — C: Functions
Top-level function with explicit parameters and return type when needed; expression or block body; forward references, no nested functions.

### 8.2 — C: Parameter modes
Value, in, ref, out; exact reference types; explicit ref/out at callsite; out definitely assigned on normal return; reference lifetime call; in read-only, let only in.

### 8.3 — C: Multiple return values
Named tuples and destructuring with discard; no runtime metadata; registers or caller result area.

### 8.4 — C: Named and default arguments
Named arguments name: value, compile-time constant defaults; positional before named; evaluate in source order; no ref/out defaults.

### 8.5 — C: Static overloads
Type/count/dimension/parameter mode overloads if unambiguous; exact match preferred; not solely return type or parameter name; safe conversion rules and ambiguity diagnostics.

### 8.6 — C: Generic functions
Constraints and const parameters; monomorphize only used specializations; merge equivalent code when safe; constraint taxonomy and Numeric vs Quantity distinction open.

### 8.7 — C: Recursion
Optional maxdepth, checked if not provable; unknown stack warning; tail-call optimization only preserving depth contract.

### 8.8 — C: Inlining
Automatic inline, explicit inline required and noinline prevents expansion; constant evaluation still allowed; no infinite recursive inline.

### 8.9 — B: Typed function references
16-bit code address on AVM; typed signature, no closures/anonymous functions/null/raw conversion in normal safe model; known targets may optimize; address-taken functions preserved.

## 9. Components and libraries

### 9.1 — C: Compile-time definitions
Typed parametrizable define constructs; no runtime component objects.

### 9.2 — C: General intrinsics
In/Out/Sys, Load8/16, Store8/16, AddressOf, GetSP, SetSP, Nop; raw status; unsafe for risky operations; compiler knows no robot semantics.

### 9.3 — C: Properties
Full get/set blocks and expression accessors, const/indexed properties; no hidden cache/backing storage; implicit value setter parameter; compound getter/setter once; no ref property.

### 9.4 — C: Methods and static branching
Full methods, automatic/explicit inline, const if compile-time specialization also outside defines; discarded branch syntactically valid but need not bind/typecheck for target.

### 9.5 — C: Capability parameters
Const/type/component/capability parameters; static capability contracts, e.g. DistanceReader property Distance.

### 9.6 — C: Component composition
Hierarchy, public default/private, expose aliases and shared subcomponents; no cycles, inheritance or dynamic creation.

### 9.7 — C: Effects
Automatic effects analysis, verified pure, volatile preserves actual memory access; unknown conservative; pure may still fault.

### 9.8 — C: Inline assembly
Explicit input/output/clobber registers and flags, read/clobber memory, volatile; verify contracts where possible; unsafe for raw memory/stack/code; preserve compiler assumptions.

### 9.9 — C: Namespaces and libraries
Namespaces/import aliases; versioned local libraries, locked dependencies; no initial package registry/dynamic loading; Core/Units automatic, specialized explicit; dead code stripped; proposed .act/.def/.robot/.asm/.avmi/.map.json and manifests.

## 10. Robot profiles

### 10.1 — B: Programming profile
Full robot programming profile distinct from physical model; no ground truth.

### 10.2 — C: Robot profile formats
Declarative .robot plus normalized structured model/API/JSON export; game profile authoritative generated read-only; physical developer-maintained.

### 10.3 — B: Processor profile
Processor/ISA/clock/RAM/reservations/stack budget; AVM16 only initially, extensible backend architecture.

### 10.4 — C: Component identity
Stable identity distinct from name/address; explicit or automatic addresses where ABI permits; preserve existing fixed ABI addresses; aliases not duplicated components.

### 10.5 — C: Capability requirements
Implicit requirements plus requires, optional and const if available; compile-time capability presence not current health; compileError proposed.

### 10.6 — C: Calibration
Distinguish nominal, calibrated, dynamically estimated and hidden ground truth; calibration profile or firmware; no truth leakage.

### 10.7 — C: Programming policy
Separate physical profile and programming policy; source/library/runtime policy and trusted definitions; enforcement beyond compiler; no self-changing policy.

### 10.8 — B: Binary compatibility
Actual dependency manifest; no dynamic binding; conservative raw access; RAM change only if actual layout/stack assumptions allow; timing may differ.

### 10.9 — C: Build provenance
Deterministic hashes of normalized profile, source, image, compiler, assembler, ISA/ABI, libraries, settings and policy; compare dependencies before load; .build.json/.report.json; AVMI unchanged; hashes not authentication.

## 11. Error handling

### 11.1 — C: Default error handling
Automatic failure abort with safe release unless explicit try result; no traditional exceptions.

### 11.2 — C: Typed Result
Generic Result<T,E> / Result<E>, Success/Status/Value with flow validity, explicit ValueOr, error details, no heap.

### 11.3 — C: Sensor states
Preserve NoReturn/Stale/Unavailable etc.; no automatic substitute; ordinary property handles failures, try inspects; IsClear only when contract supports reliable no-return semantics.

### 11.4 — B: Motion result
Detailed start vs terminal status, ID, progress and elapsed (optional/clipped flags); no automatic resume.

### 11.5 — C: Error propagation
Postfix ? or throws typed error, compatible propagation; try local; ordinary returns, no unwinding; main unhandled halt.

### 11.6 — B: Explicit recovery
Retry/recovery standard library; explicit maximum attempts, filters/delay optional; no implicit retry/rollback or reset of E-stop.

### 11.7 — B: Recoverable vs terminal faults
Detect recoverable program errors before processor fault e.g. Checked/TryGet; actual AVM faults terminal; no interrupt vectors.

### 11.8 — C: Independent safety
Independent safety plus optional programmable watchdogs/limits; mandatory safety cannot be weakened; no automatic E-stop reset or hidden navigation intelligence; firmware support needed.

### 11.9 — C: Diagnostics
External and programmable diagnostics/assertions, explicit sized logs; no cost if unused; source mapping best effort; assertions not removed unless proven safe.

## 12. Time and concurrency

### 12.1 — C: Blocking and nonblocking operations
Blocking default; start/await alternatives; no threads; start and final error separate.

### 12.2 — A: Operation handles
Copyable typed u64 IDs; no auto cancel at scope; warn lost handles; Poll snapshot; firmware release at program end; epoch validity open.

### 12.3 — B: Concurrent operation ownership
Exclusive resource ownership; independent operations concurrent, Busy on conflict, no implicit replacement/queue; all-or-none multi-resource admission.

### 12.4 — C: Clocks
Monotonic u64 ms standard; CPU cycles/frequency and optional RTC/GPS/network; separate domains/epochs; freeze stops time, suspend CPU while world clock advances.

### 12.5 — C: Timers
Library timers and periodic strategies Skip default, CatchUp/Drift/Fail; no background execution; polling consumes AVM cycles; no required new ISA.

### 12.6 — B: Cooperative events
on rising/falling/changed/while and explicit ProcessEvents checkpoints; baseline sample, declaration order, no reentry/queue/interrupt; can miss transitions; blocking wait processes only if explicit.

### 12.7 — B: Cooperative tasks
Static stackless state machines, shared stack; yield/sleep/await permitted suspension points; no dynamic tasks/preemption; no scheduler if unused; blocking wait may block all; nested suspension/lifetimes open.

### 12.8 — C: Scheduling diagnostics
Static priorities Low/Normal/High, round robin within priority; optional period/deadline/cycle budget soft realtime; report at checkpoints, no preemption; starvation rules open.

### 12.9 — C: Recording and replay
Seeded separate PRNG streams; deterministic AVM given same state/inputs; world replay/program replay/trace external, record physical ABI inputs/outputs/timing/start state/mutations; detect divergence; no cross-platform physics bit-identical guarantee.

## 13. Memory model

### 13.1 — C: Arrays and views
Fixed multidimensional arrays and slices; contiguous, first index fastest; fixed Length compile-time, Size bytes; value copies, explicit refs; bounds checks unless proven; view lifetime; address+length representation illustrative.

### 13.2 — C: Generic structs
Value semantics, methods/properties, const type params; implicit self, no mutation on let; nested/arrays, no direct recursive value; visibility and constant default fields; scalar replacement.

### 13.3 — C: Enums and typed flags
Explicit representation; flags unsigned, no implicit int, Raw and validated explicit cast; smallest enum width; helpers; no automatic bitpacking.

### 13.4 — C: UTF-8 text
Const strings, fixed String<N> byte capacity, StringView address+length; no implicit truncation or splitting codepoint, no dynamic growth; text library; case-sensitive contents, no normalization.

### 13.5 — C: Memory layout
Little endian, declaration order, standard alignment up to 2 on AVM; packed, explicit offsets/alignment; bitfields LSB first; raw unions unsafe when bypassing validity; SizeOf/AlignOf/OffsetOf; no automatic reorder/pack; bitfield overflow open.

### 13.6 — C: Typed pointers
Ptr<T> 2 bytes, unsafe arithmetic/raw casts etc.; nullable explicit separate representation, address zero valid; lifetime/alias analysis, readonly pointer; no address of bitfield.

### 13.7 — B: Explicit allocation
MemoryPool/Arena/Heap libraries with static reservations; explicit Free, typed allocation error; no implicit global heap/GC/ARC; use-after-free not always detectable.

### 13.8 — C: Protection profiles
Unchecked policy-gated explicit unsafe, Standard default dynamic bounds/stack/nullable checks, Hardened extra canaries/diagnostics; static checks always; eliminate proven redundant checks; no actual hardware isolation implied.

### 13.9 — C: Symbolic code and resilience
Unsafe self-modification, symbolic Code.RegionOf/Checksum, CRC16/32, Memory.Compare/Copy, Redundant/Verified library concepts; preserve addressable code, no merging mutable functions, conservative effects; no automatic repair or recovery from terminal faults.

## 14. Compiler

### 14.1 — C: Multiple IR levels
AST→typed HIR→MIR control/data/effects→LIR machine/register/stack→ActASM→existing assembler→AVMI; inspectable IR; no alternative runtime.

### 14.2 — C: Optimization profiles and settings
Debug, Balanced default, Size, Speed, Memory; individual optimization settings and soft resource targets; hard limits in profile/policy; protection independent; no semantic change or guaranteed global optimum; record settings.

### 14.3 — C: Compile-time programming
Pure function evaluation, explicit const function compile-time only, const arguments, precomputed data and specialization; deterministic bounded steps/recursion/temp memory/specializations; mandatory failure diagnostic, optional fallback runtime; no IO/clock/volatile; seeded pure random possible; numeric semantics preserved.

### 14.4 — C: Global and interprocedural analysis
Whole program dataflow, SSA or equivalent, constant/copy propagation, DCE/DSE/CSE, reachability, scalar replacement, escape/alias analysis; preserve faults, effects, fixed locations, code references and unsafe contracts; unused libraries stripped.

### 14.5 — C: Cost-based register allocation
Liveness, reuse, spilling, multiword, rematerialization, call-aware allocation, profile-specific costs; R7 status role at host calls not permanent reservation; no ordinary register bindings; linear scan initial proposal, advanced strategies later.

### 14.6 — C: Function ABI and specialized calls
Versioned stable standard for indirect/external calls; optimized private conventions when all callers known; firmware ABI unchanged; register args preferred, stack overflow args, low word first, caller result area for large values; no mandatory frame pointer. Proposed R0–R3 args/returns, R4–R6 callee-saved, R7 caller-saved; exact ABI pending verification; SYS may clobber all.

### 14.7 — C: Cost-based instruction selection
Verified peephole rules, alternative instruction sequences, bounded superoptimization (may be offline), shared ISA machine-readable metadata for encoding/cycles/registers/flags/effects/faults; preserve semantics; tests not proof by themselves.

### 14.8 — C: Memory layout control
Automatic deterministic placement and reuse, named regions, explicit data/code addresses, constant merging only if identity safe, block layout, reserved regions and mutable code contracts; reject overlaps; full memory map; no runtime relocation; dense AVMI holes affect image length.

### 14.9 — C: Reports and verification
Exact vs estimated vs measured metrics; per-function size/cycles, stack/spills, optimization explanations, dependencies; semantic/IR/optimization/machine/execution verification, differential testing with controlled inputs, performance regression; reports .report/.memory/.verify.json and IR dumps proposed; no claim of general correctness or identical physical timing.

## 15. Tooling

### 15.1 — C: Multi-level debugging
ActScript/HIR/MIR/LIR/ActASM/AVM/hardware views of one actual execution; no interpreter; source mapping best effort; optimized out vs reconstructed; original image vs live RAM; external symbols; physical capability dependent.

### 15.2 — C: System breakpoints
Source/instruction/conditional, memory read/write/change, register, hit count, one-shot, tracepoint, sensor/status/operation/timing/task/fault/world events; no patching or AVM cycles in simulator; side-effect-free inspection, no hidden sensor calls; source of memory change where known; ground truth external.

### 15.3 — C: Reverse debugging
Instruction/source/over/out/operation/task stepping, independent physics/time/CPU control; Freeze preserves state, Suspend releases drive, E-stop independent; reverse steps/continue, checkpoints, instruction/program/world history, branch timelines, external changes recorded; off/ring/checkpoints/full/adaptive proposed; exact world restore dependent on physics internals; physical world cannot rewind.

### 15.4 — C: Memory history and references
Typed and raw views, units/hex/decimal/binary, structs/arrays/pointers/slices, custom typed views, alias analysis when known, history and last writer within trace, snapshot diff, allocator views if available; distinguish unavailable/reconstructed/optimized out/out of scope/invalid/stale/unknown; no invented values or implicit IO.

### 15.5 — C: Experiment and fault injection
Typed/raw edits, CPU/register/flags/PC/SP/RAM/code patches, controlled hot reload with compatibility checks; reproducible external experiments and seed/schedule, sensor/motor/firmware/comms/power/physics faults; record interventions and branch histories; policy-gated; independent physical safety not bypassable; no auto runtime or AVMI changes for reload.

### 15.6 — C: Custom visualizers
Standard list/tree plus grid/heatmap/chart/scatter/vector/path/state/graph/bitfield/queue/gauge; declarative type/generic-bound reusable library visualizers, multiple views, snapshot/timeline comparison/export; external truth comparison, no robot function execution or mandatory metadata; .vis proposed, robust to bad data; physical instrumentation may cost resources.

### 15.7 — C: System profiling
Exact simulator cycle/instruction counts, self/inclusive function metrics, source mapping/inlined attribution, flame graphs/coverage, stack high-water/memory access/pools, tasks/deadlines, firmware/sensor/motor/resource/physics metrics, energy only measured or modeled; compare builds/runs/hardware, regression/export; configurable counters/sampling/detail/trace; host overhead distinct from AVM cycles.

### 15.8 — C: Shared language services and cards
Authoritative ActScript text, two-way non-destructive card/text editing where representable, generic code cards, preserve comments/format and invalid code, shared undo; robot-aware completion, signatures, hover, references, rename/refactor, diagnostics/quick fixes/format; common frontend independent of Godot, LSP and proposed DAP, CLI/AI; library .card metadata not new semantics or runtime.

### 15.9 — C: Automated development platform
Unit/processor/integration/simulation/robustness/performance/hardware tests using actual compiled AVM for executable code; headless, test matrices, parallel independent runs, seed/provenance, failure replay, external ground truth assertions, CLI/CI, structured reports; deployment discover/inspect/validate/upload/verify/activate/start/rollback where supported; no motion after upload, physical safety; formats and CLI proposed.

## 16. Specification and delivery

### 16.1 — C: Full target specification incremental implementation
Keep all design choices as target; small vertical working compiler increments; unsupported feature diagnostics, no temporary incompatible semantics; independent versioning of language/compiler/libraries/Studio/simulation/hardware; feature registry and conformance gates.

### 16.2 — C: Normative and machine-readable specification
Formal grammar, stable rule IDs, MUST/MUST NOT/SHOULD/MAY, contracts, positive/negative reference cases, diagnostics and traceability; English proposed; distinguish specified/implementation-defined/unspecified/invalid; no silent semantics changes; accepted not necessarily specified/implemented/verified.

### 16.3 — C: Layered versioned libraries
Language→intrinsics→Core/Units automatic→explicit standard libraries→hardware→robotics→application; no robot knowledge in compiler; source libraries preferred, low-level allowed; lock versions/capabilities; no implicit precision degradation; advanced robotics optional for language 1.0; tooling external.

### 16.4 — C: Technical review and owner decisions
Codex consolidates and reviews actual repository before implementation; editorial and already implied clarifications with rationale allowed, technical options documented; new semantics/conflicts/architecture changes require owner approval; investigate uncertainties, defer nonblocking issues without foreclosing architecture.

### 16.5 — C: Versioned handover and gates
Complete decision register, spec/architecture/open issues/examples/conformance/roadmap/Codex brief; phase 0.7.0 review only; then 0.7.x vertical compiler increments; each gate spec→implementation→verification→regression→report→owner acceptance; adapt existing repo structure; no automatic ISA/firmware changes.
