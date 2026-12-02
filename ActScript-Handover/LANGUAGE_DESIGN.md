# Language design map

This is a consolidated design index, not a replacement for the individual register. All syntax examples remain provisional until normative review.

## 1. Program structure
- **1.1 Explicit main:** Exactly one main block; no executable top-level statements; main is not an ordinary callable function; no CALL/RET entry.
- **1.2 Separate robot profile:** Robot definition is a separate compile target argument, not a program import; ordinary libraries imported explicitly; same source may target different profiles.
- **1.3 Single execution:** Main executes once and ends in HALT; no implicit loop.
- **1.4 Static initialization:** Global initializers must be constant; initial RAM image contains values, no hidden initialization code; CPU reset preserves live RAM, reload restores image.

## 2. Syntax
- **2.1 Statement separators:** Newline or optional semicolon; multiple statements per line with semicolon; multiline expressions when parenthesized or clearly incomplete; closing brace can terminate statement.
- **2.2 Mandatory braces:** All blocks require braces; indentation is nonsemantic.
- **2.3 Case insensitive language:** Identifiers and keywords case insensitive; tools restore canonical spelling; unit symbols and string contents case sensitive; external contract IDs retain exact case.
- **2.4 Comments and documentation:** Support //, /* */ and /// documentation comments; plain text documentation exposed to language services.

## 3. Types
- **3.1 Integer types:** bool occupies one byte; signed and unsigned 8/16/32/64-bit integers; multiword operations emitted only as needed.
- **3.2 Type inference:** Default integer int16, widen to int32/int64 as necessary; explicit annotations; variable type fixed at declaration.
- **3.3 Safe implicit conversion:** Implicit conversions only when range-preserving; constants adapt if representable; lossy conversion explicit. Proposed common arithmetic type holds both full operand ranges, at least 16 bits; int16+uint16→int32, uint8+uint8→uint16, int64+uint64 error; contextual literal adaptation. Exact casts and compound assignment open.
- **3.4 Fixed point:** Fixed-point arithmetic; no initial floating point support.
- **3.5 Decimal fixed point:** Decimal scaling rather than binary fractional scaling.
- **3.6 Configurable precision:** Default three decimal digits; fixed16/32/64 with optional precision e.g. fixed16<1>; smallest default width >=16 fitting literal. Valid scale bounds open.
- **3.7 Rounding:** Truncate toward zero by default; explicit Round/Floor/Ceil etc.; compile-time and runtime numeric semantics align; avoid premature precision loss before explicit rounding.

## 4. Units
- **4.1 Extensible units:** Automatically available standard dimension/unit library; custom dimensions and units; compile-time abstraction only.
- **4.2 Base units and widths:** Fixed base unit per dimension, selectable integer width e.g. Distance<int16> in mm; infer larger widths where needed; ABI narrowing rules open.
- **4.3 Declared dimension algebra:** Explicit dimensional relations, inverses when unambiguous; no automatic creation of undeclared dimensions.
- **4.4 Explicit unit conversion:** Method-like .In(cm), .Raw, constructor Distance(203, cm); no implicit conversion to dimensionless number; return type and rounding details open.
- **4.5 Standard robotics/physics/electronics units:** Standard dimensions and units; exact base units, relation list and representations to formalize. Timestamp distinct from Duration; PowerRatio distinct from physical Power.

## 5. Variables
- **5.1 Definite assignment:** Uninitialized local variables permitted with compile-time definite assignment; no hidden zeroing or runtime check; global constant initialization.
- **5.2 Lexical scope:** Block scope; no shadowing visible symbols including globals, parameters and components; independent scopes may reuse names.
- **5.3 const, let, var:** const compile-time constant; let immutable binding initialized at declaration; var mutable, may initialize later; no implied hardware protection.
- **5.4 Static locals:** static var persists across calls, constant initializer in image, block scope; reset preserves, reload resets; storage chosen according to semantics.
- **5.5 Explicit RAM addresses:** Automatic placement by default; optional fixed address for global/static; overlap and reservations checked; no ordinary register binding.

## 6. Expressions
- **6.1 Wraparound arithmetic:** Runtime integer wraparound by default; explicit Checked/Saturate forms; constant overflow normally diagnostic; ABI validation separate; optional optimizer folding must preserve runtime semantics.
- **6.2 Division by type:** Integer division truncates, fixed-point division retains specified precision; same-dimension ratio fixed dimensionless; no power operator initially, math library; constant division by zero error, actual runtime division zero processor fault.
- **6.3 Boolean logic:** Strict bool and/or/not/xor; and/or short circuit, xor evaluates both; left-to-right.
- **6.4 Bitwise operators and helpers:** & | ^ ~ << >>, GetBit/SetBit/ClearBit/FlipBit and bit property assignment; bit 0 LSB; signed right arithmetic, unsigned logical; .Raw for quantities/fixed; binary/hex separators; dynamic index and shift bounds open.
- **6.5 Compound assignment:** Compound assignment and standalone postfix ++/--; ++/-- integer only; no assignment expressions; target evaluated once; narrowing rules open.
- **6.6 Evaluation and effects:** Left-to-right arguments; preserve observable operations and ordering, no elimination/duplication; pure computations optimizable; timing not identical across profiles; argument evaluated once.
- **6.7 Operators and precedence:** % reserved for percent unit; mod and mod= remainder. Proposed precedence: grouping, member/index/call, unary +/-/~, */mod, +-, shifts, &, ^, |, relational, equality, not, and, xor, or; binary left associative.

## 7. Control flow
- **7.1 Conditional expression:** if/else if/else statements and value expressions; else mandatory for value form; compatible result types.
- **7.2 Loops:** while, loop, repeat { } until condition; no hidden waits.
- **7.3 Counted repeat:** repeat n as i, optional read-only index starts zero; n evaluated once; negative constant error, negative dynamic zero; optional unroll.
- **7.4 Range and array iteration:** Inclusive for i in 1..10 step 2; array iteration for value in values as i; read-only iteration bindings; bounds and step once; default +1 integer; fixed/dimension explicit step; zero invalid, wrong direction zero iterations; no overflow-induced infinite loop; no C-style for.
- **7.5 Named loops:** Named loops, break/continue optional label and if condition; target enclosing loop only.
- **7.6 Match:** Statement/expression match with constant cases, multiple values/ranges, no overlap/fallthrough; subject once; default required when expression not exhaustive; compiler chooses implementation.
- **7.7 Restricted goto:** Labels forward/backward, conditional goto; same function; no entering blocks or bypassing initialization; no raw-address goto.
- **7.8 Return and halt:** Return from function or main; halt entire program; conditional forms; stopping drive remains separate.

## 8. Functions
- **8.1 Functions:** Top-level function with explicit parameters and return type when needed; expression or block body; forward references, no nested functions.
- **8.2 Parameter modes:** Value, in, ref, out; exact reference types; explicit ref/out at callsite; out definitely assigned on normal return; reference lifetime call; in read-only, let only in.
- **8.3 Multiple return values:** Named tuples and destructuring with discard; no runtime metadata; registers or caller result area.
- **8.4 Named and default arguments:** Named arguments name: value, compile-time constant defaults; positional before named; evaluate in source order; no ref/out defaults.
- **8.5 Static overloads:** Type/count/dimension/parameter mode overloads if unambiguous; exact match preferred; not solely return type or parameter name; safe conversion rules and ambiguity diagnostics.
- **8.6 Generic functions:** Constraints and const parameters; monomorphize only used specializations; merge equivalent code when safe; constraint taxonomy and Numeric vs Quantity distinction open.
- **8.7 Recursion:** Optional maxdepth, checked if not provable; unknown stack warning; tail-call optimization only preserving depth contract.
- **8.8 Inlining:** Automatic inline, explicit inline required and noinline prevents expansion; constant evaluation still allowed; no infinite recursive inline.
- **8.9 Typed function references:** 16-bit code address on AVM; typed signature, no closures/anonymous functions/null/raw conversion in normal safe model; known targets may optimize; address-taken functions preserved.

## 9. Components and libraries
- **9.1 Compile-time definitions:** Typed parametrizable define constructs; no runtime component objects.
- **9.2 General intrinsics:** In/Out/Sys, Load8/16, Store8/16, AddressOf, GetSP, SetSP, Nop; raw status; unsafe for risky operations; compiler knows no robot semantics.
- **9.3 Properties:** Full get/set blocks and expression accessors, const/indexed properties; no hidden cache/backing storage; implicit value setter parameter; compound getter/setter once; no ref property.
- **9.4 Methods and static branching:** Full methods, automatic/explicit inline, const if compile-time specialization also outside defines; discarded branch syntactically valid but need not bind/typecheck for target.
- **9.5 Capability parameters:** Const/type/component/capability parameters; static capability contracts, e.g. DistanceReader property Distance.
- **9.6 Component composition:** Hierarchy, public default/private, expose aliases and shared subcomponents; no cycles, inheritance or dynamic creation.
- **9.7 Effects:** Automatic effects analysis, verified pure, volatile preserves actual memory access; unknown conservative; pure may still fault.
- **9.8 Inline assembly:** Explicit input/output/clobber registers and flags, read/clobber memory, volatile; verify contracts where possible; unsafe for raw memory/stack/code; preserve compiler assumptions.
- **9.9 Namespaces and libraries:** Namespaces/import aliases; versioned local libraries, locked dependencies; no initial package registry/dynamic loading; Core/Units automatic, specialized explicit; dead code stripped; proposed .act/.def/.robot/.asm/.avmi/.map.json and manifests.

## 10. Robot profiles
- **10.1 Programming profile:** Full robot programming profile distinct from physical model; no ground truth.
- **10.2 Robot profile formats:** Declarative .robot plus normalized structured model/API/JSON export; game profile authoritative generated read-only; physical developer-maintained.
- **10.3 Processor profile:** Processor/ISA/clock/RAM/reservations/stack budget; AVM16 only initially, extensible backend architecture.
- **10.4 Component identity:** Stable identity distinct from name/address; explicit or automatic addresses where ABI permits; preserve existing fixed ABI addresses; aliases not duplicated components.
- **10.5 Capability requirements:** Implicit requirements plus requires, optional and const if available; compile-time capability presence not current health; compileError proposed.
- **10.6 Calibration:** Distinguish nominal, calibrated, dynamically estimated and hidden ground truth; calibration profile or firmware; no truth leakage.
- **10.7 Programming policy:** Separate physical profile and programming policy; source/library/runtime policy and trusted definitions; enforcement beyond compiler; no self-changing policy.
- **10.8 Binary compatibility:** Actual dependency manifest; no dynamic binding; conservative raw access; RAM change only if actual layout/stack assumptions allow; timing may differ.
- **10.9 Build provenance:** Deterministic hashes of normalized profile, source, image, compiler, assembler, ISA/ABI, libraries, settings and policy; compare dependencies before load; .build.json/.report.json; AVMI unchanged; hashes not authentication.

## 11. Error handling
- **11.1 Default error handling:** Automatic failure abort with safe release unless explicit try result; no traditional exceptions.
- **11.2 Typed Result:** Generic Result<T,E> / Result<E>, Success/Status/Value with flow validity, explicit ValueOr, error details, no heap.
- **11.3 Sensor states:** Preserve NoReturn/Stale/Unavailable etc.; no automatic substitute; ordinary property handles failures, try inspects; IsClear only when contract supports reliable no-return semantics.
- **11.4 Motion result:** Detailed start vs terminal status, ID, progress and elapsed (optional/clipped flags); no automatic resume.
- **11.5 Error propagation:** Postfix ? or throws typed error, compatible propagation; try local; ordinary returns, no unwinding; main unhandled halt.
- **11.6 Explicit recovery:** Retry/recovery standard library; explicit maximum attempts, filters/delay optional; no implicit retry/rollback or reset of E-stop.
- **11.7 Recoverable vs terminal faults:** Detect recoverable program errors before processor fault e.g. Checked/TryGet; actual AVM faults terminal; no interrupt vectors.
- **11.8 Independent safety:** Independent safety plus optional programmable watchdogs/limits; mandatory safety cannot be weakened; no automatic E-stop reset or hidden navigation intelligence; firmware support needed.
- **11.9 Diagnostics:** External and programmable diagnostics/assertions, explicit sized logs; no cost if unused; source mapping best effort; assertions not removed unless proven safe.

## 12. Time and concurrency
- **12.1 Blocking and nonblocking operations:** Blocking default; start/await alternatives; no threads; start and final error separate.
- **12.2 Operation handles:** Copyable typed u64 IDs; no auto cancel at scope; warn lost handles; Poll snapshot; firmware release at program end; epoch validity open.
- **12.3 Concurrent operation ownership:** Exclusive resource ownership; independent operations concurrent, Busy on conflict, no implicit replacement/queue; all-or-none multi-resource admission.
- **12.4 Clocks:** Monotonic u64 ms standard; CPU cycles/frequency and optional RTC/GPS/network; separate domains/epochs; freeze stops time, suspend CPU while world clock advances.
- **12.5 Timers:** Library timers and periodic strategies Skip default, CatchUp/Drift/Fail; no background execution; polling consumes AVM cycles; no required new ISA.
- **12.6 Cooperative events:** on rising/falling/changed/while and explicit ProcessEvents checkpoints; baseline sample, declaration order, no reentry/queue/interrupt; can miss transitions; blocking wait processes only if explicit.
- **12.7 Cooperative tasks:** Static stackless state machines, shared stack; yield/sleep/await permitted suspension points; no dynamic tasks/preemption; no scheduler if unused; blocking wait may block all; nested suspension/lifetimes open.
- **12.8 Scheduling diagnostics:** Static priorities Low/Normal/High, round robin within priority; optional period/deadline/cycle budget soft realtime; report at checkpoints, no preemption; starvation rules open.
- **12.9 Recording and replay:** Seeded separate PRNG streams; deterministic AVM given same state/inputs; world replay/program replay/trace external, record physical ABI inputs/outputs/timing/start state/mutations; detect divergence; no cross-platform physics bit-identical guarantee.

## 13. Memory model
- **13.1 Arrays and views:** Fixed multidimensional arrays and slices; contiguous, first index fastest; fixed Length compile-time, Size bytes; value copies, explicit refs; bounds checks unless proven; view lifetime; address+length representation illustrative.
- **13.2 Generic structs:** Value semantics, methods/properties, const type params; implicit self, no mutation on let; nested/arrays, no direct recursive value; visibility and constant default fields; scalar replacement.
- **13.3 Enums and typed flags:** Explicit representation; flags unsigned, no implicit int, Raw and validated explicit cast; smallest enum width; helpers; no automatic bitpacking.
- **13.4 UTF-8 text:** Const strings, fixed String<N> byte capacity, StringView address+length; no implicit truncation or splitting codepoint, no dynamic growth; text library; case-sensitive contents, no normalization.
- **13.5 Memory layout:** Little endian, declaration order, standard alignment up to 2 on AVM; packed, explicit offsets/alignment; bitfields LSB first; raw unions unsafe when bypassing validity; SizeOf/AlignOf/OffsetOf; no automatic reorder/pack; bitfield overflow open.
- **13.6 Typed pointers:** Ptr<T> 2 bytes, unsafe arithmetic/raw casts etc.; nullable explicit separate representation, address zero valid; lifetime/alias analysis, readonly pointer; no address of bitfield.
- **13.7 Explicit allocation:** MemoryPool/Arena/Heap libraries with static reservations; explicit Free, typed allocation error; no implicit global heap/GC/ARC; use-after-free not always detectable.
- **13.8 Protection profiles:** Unchecked policy-gated explicit unsafe, Standard default dynamic bounds/stack/nullable checks, Hardened extra canaries/diagnostics; static checks always; eliminate proven redundant checks; no actual hardware isolation implied.
- **13.9 Symbolic code and resilience:** Unsafe self-modification, symbolic Code.RegionOf/Checksum, CRC16/32, Memory.Compare/Copy, Redundant/Verified library concepts; preserve addressable code, no merging mutable functions, conservative effects; no automatic repair or recovery from terminal faults.
