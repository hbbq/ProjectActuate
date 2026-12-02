# ActScript open issues · Phase 0.7.0 review

This register is the working disposition of the 23 issues in the [handover](../../ActScript-Handover/OPEN_ISSUES.md). The last section adds four findings from repository review. Decision numbers refer to the [accepted choices and their qualifications](../../ActScript-Handover/DESIGN_DECISIONS.md). RC numbers refer to [candidate reference cases](../../ActScript-Handover/reference-cases/README.md). Recommendations and priorities await review. A documented implementation fact can settle a compatibility question without settling the corresponding language rule.

**P0** affects source signoff, target selection, or the first compiler slice. **P1** gates the first use of a feature. **P2** gates later work. Each entry identifies the approval needed and the point where work would depend on it. “Owner” means the ProjectActuate design owner. The [first slice proposal](FIRST-SLICE.md) gives the concrete alternatives selected for that slice. Decisions outside its envelope can stay open.

## Owner disposition for compiler milestone 0.1

The owner accepted the completed 0.7.1 compiler baseline (`fde97aa`). SOURCE-01 remains open for the original conversation comparison. Its absence does not reopen the accepted int16 slice.

Phase 0.7.0 is accepted. The owner approved the limited source basis for this implementation slice as well as AVM-16 ISA 1.1, AVMI v1, reference Robot ABI 1.0 and Robot Contract 1.0. SOURCE-01 remains open for comparison with the historical dialogue. SYNTAX-01, NUM-01, CONST-01, OBS-01, ARTIFACT-01, PROFILE-01, LAYOUT-01 and COST-01 have approved dispositions within the [slice boundary](FIRST-SLICE.md). The syntax, conversions, storage policies and resource limits of later features still require the decisions identified below.

## Phase 0.7.2 numeric review

**Owner disposition for D.** The owner accepted C and authorized wide multiply, divide, remainder and their compound forms with the existing numeric contracts. NUM-01/02, CONST-01, ERROR-01 and COST-01 have approved dispositions within this scope. Bounded inline loops use zero stack. A callable helper, source-level control flow and ordinary functions retain future gates. SOURCE-01 and future protection-profile behavior remain open. [Approved scope](SPEC.md)

N72-42 through N72-46 and the additional arithmetic fixtures passed. The owner accepted the D implementation and measurements and the complete Phase 0.7.2 increment. The conservative loop bounds apply to emitted code under ISA 1.1. Tight input-feasible worst-case costs and the costs of shared callable kernels remain unmeasured. Fixed point and rounding, units, bit helpers and checked/saturating arithmetic retain their feature-specific design gates under NUM-01/02 and UNIT-01. SOURCE-01, MEM-01's future protection profiles, further optimization and callable helpers remain open. [Numeric coverage and costs](../PHASE-0.7.2D-REPORT.md)

**NUM-02 · signed computed shift counts · resolved for B.** The owner retained the literal/named-const exception for signed counts. The precedence table previously used a signed computed expression. `1 << (2 + 1)` diagnoses ACT-TYPE. `1 << (uint16(2) + 1)` gives int16 8, as does `1 << n` for `const n = 2 + 1`. The unparenthesized unsigned form checks the relative precedence of addition and shift. This clarification preserves Slice A’s distinction between ordinary expressions and mandatory constant evaluation.

**Owner disposition for B.** The owner accepted A on its verified report and authorized B's proposed native operator grammar, typing, signed division/remainder, full-count shifts, strict boolean execution, private branches and per-path cost evidence. NUM-01/02, SYNTAX-01, CONST-01, OPT-01, FLOW-01, ERROR-01 and COST-01 have approved dispositions within B only. SOURCE-01, MEM-01's future protection profiles and the later feature gates were outside B. [Approved operator rules](SPEC.md)

**Owner disposition for A.** The four-slice sequence is accepted. NUM-01, CONST-01, SYNTAX-01, LAYOUT-01, OBS-01, COST-01 and the applicable OPT-01 constraints are approved within Slice A. The 65,536 evaluated-node cap is an initial implementation limit. MEM-01 permits normalized typed bool reads and canonical writes in the current fixture, while preserving raw inspection and future Hardened corruption diagnostics as separate concerns. Mathematical numeral values, explicit low-bit casts, compound write-back, deferred-width diagnostics and postfix parsing follow the approved specification. SOURCE-01 remains open. The table below records the wider review. Subsequent owner decisions for B and C are recorded in this section. [Approved scope](SPEC.md)

| Issue | Decision needed before the affected numeric slice |
| --- | --- |
| NUM-01, CONST-01 | Choose literal context, common type, cast and write-back rules, immutable storage and the contexts in which each intermediate must be representable. Accepting int16 in 0.7.1 settled only that subset. [Type and constant proposals](NUMERIC-SEMANTICS.md) |
| NUM-02, SYNTAX-01, ERROR-01 | Set integer shift bounds, signed division/remainder edge cases, operator spellings, precedence and fault behavior. Fixed point, bit helpers and recoverable errors retain their own gates. [Operator proposals](NUMERIC-OPERATORS.md) |
| OPT-01, FLOW-01 | Preserve evaluation order and skipped faults. Verify private branches, joins and conditional cost reporting before exposing short-circuit expressions. Source control flow remains a separate decision. [Lowering plan](NUMERIC-LOWERING.md) |
| LAYOUT-01, COST-01, ABI-01 | Approve byte/word layout, typed maps, multiword sequences and scratch/cycle accounting. A callable helper would require a local calling contract and a proved stack budget. The general function ABI remains open. [Lowering plan](NUMERIC-LOWERING.md) |
| MEM-01 | Decide how a typed bool read interprets an externally edited byte such as `02`. Limit this decision to the scalar numeric fixture. Raw access, general memory validity and selectable protection modes retain their gates. [Boolean representation choices](NUMERIC-OPERATORS.md) |
| OBS-01, ARTIFACT-01, PROFILE-01, SOURCE-01 | Keep retained observable globals, paired manifest/image/map checks and the separate processor target. Wide fixtures may select additional installed RAM explicitly. The source history remains unavailable. [Owner checklist](../PHASE-0.7.2-PROPOSAL.md) |

The owner accepted B and approved C's wide storage, conversion, additive, comparison, bitwise and shift rules, including the 4,096-byte zero-stack processor fixture. NUM-01, NUM-02, CONST-01, LAYOUT-01 and COST-01 have approved dispositions within that scope. The owner accepted the implementation and all ten C reference results, then authorized D as recorded above. SOURCE-01, future protection profiles and the general function ABI remain open. [Accepted Slice A report](../PHASE-0.7.2A-REPORT.md) · [Accepted Slice B report](../PHASE-0.7.2B-REPORT.md) · [Slice C verification](../PHASE-0.7.2C-REPORT.md)

## Phase 0.7.3 control-flow review

The owner accepted Slice A and its tested implementation limit of 128 blocks including main. The owner then approved F1–F12 and authorized B through F in one assignment. Implementation and verification of the full increment are at the owner-review gate. FLOW-01 and SYNTAX-01 have approved dispositions for scalar structured flow and restricted goto in main. NUM-01 and CONST-01 cover scalar joins, captured trip operands and checked match patterns. ERROR-01 specifies a source-mapped InvalidRangeStep terminal for dynamic zero. OPT-01, COST-01, LAYOUT-01, OBS-01 and ARTIFACT-01 cover ordered effects, proof boundaries, private slots and provenance for this increment. [Control-flow report](../PHASE-0.7.3-REPORT.md)

SOURCE-01 remains open for comparison with the historical dialogue. MEM-01 retains future protection-profile decisions. General error handling and debugger presentation of language runtime errors, aggregate iteration, ordinary functions and returns, out parameters, fixed point, units, checked/saturating arithmetic, robot integration and further optimization retain their feature gates. Hardware-release behavior remains governed by the existing host contract.

## Phase 0.7.0 review questions (addressed for this slice)

1. The owner accepted the supplied handover as the working baseline for this Phase 0.7.0 technical review. For a future implementation decision, should the slice use that limited source baseline or await reconciliation with the original export? SOURCE-01 remains open for historical comparison.
2. Do you accept the current AVM-16 1.1, AVMI v1, Robot ABI 1.0 and Robot Contract 1.0 as distinct versioned baselines? See ISA-01. The first slice uses the CPU and assembler only.
3. Do you approve the exact first-slice grammar, diagnostics, signed literal range, runtime addition/subtraction and constant contexts in the proposal? See SYNTAX-01, NUM-01 and CONST-01. Record edits to those choices before implementing a parser or checker.
4. Do you approve the proposed separate target fixture, retained global observation, build inputs, canonical output comparisons and resource measurements as the slice's acceptance criteria? See OBS-01, ARTIFACT-01, PROFILE-01, COST-01 and LAYOUT-01.
5. May the remaining P1/P2 decisions be deferred to their listed feature gates? In particular, ordinary calls need an ABI decision and robot wrappers need a status, release, ownership and clock contract. Approve the baseline and slice scope explicitly, then authorize any implementation separately.

## Source and first-slice gates

### SOURCE-01 · P0 · original comparison blocked

**Decisions 1–16.** The handover README attributes steps 1–13 to retained summaries, steps 14–16 to visible exchanges, and describes normalized English option labels. No original transcript accompanies the package. Agreement between its Markdown and JSON can establish internal consistency only. Missing rationale, examples, option wording, ordering and even omitted choices cannot be recovered by inference.

**Owner disposition for 0.7.0.** The owner confirmed that the original export is currently unavailable and authorized the supplied handover as the working baseline for this technical review. The normalized choices and examples can therefore be reviewed against the repository. Full historical signoff still requires comparison with the original conversation.

**Options and future gate.** When the export becomes available, compare each choice and example against it, preserve source references, record discrepancies and seek owner adjudication. Before any implementation, the owner can require that comparison first or explicitly accept the limited source basis for the proposed slice. Slice scope, semantics and authorization to implement remain separate decisions.

### ISA-01 · P0 input · technical discrepancy resolved

**Decisions 9.2, 14.1, 14.7.** The copied ISA is headed 1.0. The live ISA, shared definition table and processor checks specify 1.1, adding GETSP (0x1A), SETSP (0x1B) and CALLR (0x54). The AVMI reader checks format v1 and both ISA version bytes exactly. Existing valid 1.0 instruction bytes retain their meaning under 1.1. A v1 envelope marked ISA 1.0 is a different compatibility question and the current reader rejects it. [Archived ISA](../../ActScript-Handover/source-baseline/AVM-16-ISA.md) · [Live ISA](../AVM-16-ISA.md) · [Shared table](../../avm/AvmInstructionSet.cs) · [Image reader](../../actasm/ProgramImageFile.cs) · [Processor checks](../../tests/avm/ProcessorChecks.cs)

**Disposition and gate.** Build against the installed 1.1 assembler/CPU. Targeting a historical table would give wrong decoder coverage. Supporting different envelopes or an alternate target would require a separately approved compatibility project. The fact of the discrepancy needs no semantic vote. Owner approval of the pinned baseline is part of the first-slice gate.

### SYNTAX-01 · P0 · subset agreement needed

**Decisions 2.1–2.4, 6.7.** Case-insensitive language names, case-sensitive units/external IDs, braced blocks, newline/semicolon boundaries and the three comment forms are accepted. “Clearly incomplete” leaves token-level continuation, newline handling inside comments, nesting, valid name characters, keyword reservation, numeral delimiters and some precedence cases open. ActASM has an ASCII global namespace, line-oriented input and semicolon comments. Reusing its lexer for source would change the program. [ActASM source language](../ACTASM.md#statements-and-operands)

**Options and gate.** Approve a closed token/production subset with golden spans, separators, signed literals and diagnostics, or complete the full grammar first. Recommend the subset, reserve unsupported forms by diagnostic, and target explicit generated ActASM names. Owner approves lexical/semantic choices before the slice. Full expression/member/unit grammar waits for the relevant feature.

### NUM-01 · P0 · int16 subset agreement needed

**Decisions 3.2, 3.3, 6.1, 6.5.** The accepted default is int16 with wider inference when required, range-preserving implicit conversion, fixed binding type and default runtime wrap. The common-type examples are proposals. AVM ADD/SUB return a 16-bit result with flags. The CPU cannot choose the ActScript type of a mixed expression or determine whether a cast is legal. The classification of a wider inferred value versus a nonrepresentable annotated initializer affects diagnostics. [Arithmetic implementation](../../avm/AvmCpu.cs)

**Options and gate.** Approve the plan's same-type int16 expressions, including a signed minimum literal and wrap at both endpoints. Defer wider inference to a supported-width phase through explicit diagnostics. Alternatively ratify the complete promotion, Checked/Saturate, casts and compound narrowing table first. Recommend the bounded subset with no implicit reinterpretation of wider values. Owner before arithmetic, again before enabling a deferred conversion.

### CONST-01 · P0 · constant contexts need agreement

**Decisions 1.4, 6.1, 14.3.** A constant global initializer supplies initial image bytes. An ordinary runtime addition can wrap even with statically known operands. ActASM evaluates its own layout/operand expressions and enforces directive ranges. Using that expression language or host overflow defaults as the source evaluator would change which ActScript programs compile. [ActASM expressions](../../actasm/AssemblyExpression.cs) · [Emission rules](../ACTASM.md)

**Options and gate.** Limit required constants to signed literal initializers for the slice, range-check against the declared type, and treat ordinary expressions as runtime contexts even when a later pass proves them constant. Alternatively define a typed bounded evaluator with every supported operator, fault and resource limit now. Recommend the literal subset. Owner before the slice, then before const expressions, pure functions or specializations. Mandatory evaluation exhaustion and optional fallback need distinct outcomes later.

## Gates for later compiler features

### NUM-02 · P1 · numeric extensions

**Decisions 3.4–3.7, 6.2, 6.4.** AVM SDIV/SMOD use signed operands, a zero divisor faults, and SDIV of −32768 by −1 yields the low word with overflow flagged. Shift counts use the low four bits even for counts of 16 or more. Fixed-point decimal scale, intermediate width, signed remainder, oversized shifts and dynamic bit-index failure affect results across widths and profiles. [Divide and Shift](../../avm/AvmCpu.cs) · [ISA arithmetic](../AVM-16-ISA.md)

**Options and gate.** Specify checked indices and width-aware shifts or make masking explicit, select intermediate precision and define narrowing/rounding points. A separate raw operation could expose hardware behavior. Recommend a per-operation, width-indexed table including boundary, signed-minimum and zero cases before lowering each operator. Owner decides before fixed point, division/remainder, shifts or bit helpers.

### UNIT-01 · P1 · quantities and conversions

**Decisions 4.1–4.5.** Raw robot quantities already cross several representations. Contract distance is in metres, ABI distance in millimetres. Sensor conversion uses nearest with ties away from zero and a saturation status, whereas ActScript fixed arithmetic defaults to truncation toward zero. Distance commands accept a signed word, distance readings an unsigned word. Sub-millimetre quantities, conversions such as degrees to milliradians, return type of `.In` and ratios can lose information. [Robot units](../ROBOT-CONTRACT.md) · [Number and SubmitMotion](../../arena/AvmRobotBus.cs)

**Options and gate.** Use explicit fixed/scaled quantities for sub-base values or reject unrepresentable values for integer storage, and choose conversion precision, rounding and command overflow behavior per boundary. Recommend a reviewed catalog of dimensions, declared relations, base units and ABI signatures with inexact, saturation and negative cases. Owner before quantity expressions or typed robot IO. Preserve the existing ABI conversions.

### FLOW-01 · P1 · control and aggregate dataflow

**Decisions 5.1, 7.3–7.7, 13.1.** AVM branch instructions transfer to in-RAM addresses. They implement neither lexical scope nor source-level definite assignment. A folded counter at its maximum can wrap an inclusive range indefinitely. Partial array writes and out parameters complicate the proof that a read is initialized. [Branch and Jump](../../avm/AvmCpu.cs) · [Control-flow decisions](../../ActScript-Handover/LANGUAGE_DESIGN.md)

**Options and gate.** Choose whole-value versus element-sensitive assignment analysis and define proof obligations at joins, goto, out and loop exit. Specify the runtime outcome for zero step and out-of-bounds index, and a termination-safe range evaluation. Recommend straight-line scalar assignment only initially. Approve and test these semantics per feature. Owner before branching/loops, arrays or out parameters as applicable.

### ABI-01 · P1 · ordinary calls

**Decisions 8.2–8.9, 14.6.** CALL/CALLR save a return PC on a descending word stack. RET restores it. There are eight registers. IN targets R0–R6 and writes R7, OUT writes R7, SYS can replace the whole register set through the bus. Bus access leaves the CPU flags unchanged on success. A private function convention cannot rely on its callee-saved registers surviving a nested SYS without saving live values. [Decode restrictions](../../avm/AvmInstructionDecode.cs) · [Stack and bus implementation](../../avm/AvmCpu.cs) · [Robot ABI](../AVM-16-ROBOT-ABI.md)

**Options and gate.** Evaluate the candidate R0–R3 arguments/results, R4–R6 callee-saved and R7 scratch against a stack-heavy alternative. Low-word-first values and caller areas for large results are target choices. Register exhaustion, 8-bit extension, stack argument order/cleanup, hidden area aliasing, tuple layout, flags, ref/out and recursion/depth failures require an explicit table and round-trip call fixtures. Recommend delaying the convention until ordinary calls, including indirect calls across public boundaries. Owner approves the new ActScript function ABI and version. Keep main a direct entry.

### ERROR-01 · P1 · IO, failure and release

**Decisions 9.3, 11.1–11.9, 12.1.** A bus status is data. A processor fault is terminal. R7 can indicate NoReturn with zero value, a valid zero with success, or saturation with a usable clipped value. Automatic execution ending or suspending releases AVM-owned drive. Frozen debugger instruction steps deliberately retain output even after HALT. A CPU fault cannot run a cleanup handler. Use no implicit E-stop for normal failure. Stop and Cancel have ownership constraints. [Status and ownership](../AVM-16-ROBOT-ABI.md) · [ReleaseDrive](../../arena/AvmRobotBus.cs) · [Tick and DebugStepInstruction](../../arena/AvmLaboratory.cs) · [Frozen HALT fixture](../../tests/AvmDebugChecks.cs)

**Options and gate.** Specify default abort and typed Result/try/propagation per status, how checked failures reach release, and which host owns terminal-fault cleanup. Document frozen debugger retention as a distinct mode. Alternatively defer actuating APIs until a different host guarantee is separately approved. Recommend explicit abort/release traces for failed submission, cancellation after takeover, and terminal faults before exposing blocking motion. Owner decides typed conversions, saturated value validity and safety behavior before robot IO, motion and checked recovery.

### GEN-01 · P2 · generic constraints and overload resolution

**Decisions 8.5–8.6, 13.2.** Generic functions/structs and only-used monomorphization are accepted. Existing assembly symbols have no type, dimension or specialization identity. A Quantity satisfying Numeric by default could silently accept an unintended overload. Merging identical bodies could collapse observable addresses. [Assembler symbol representation](../../actasm/ProgramImage.cs) · [Function and struct choices](../../ActScript-Handover/DESIGN_DECISIONS.md)

**Options and gate.** Separate Numeric and Quantity constraints or define a common hierarchy with explicit admissible operations. Set candidate ranking, tie rejection and specialization identity. Recommend proving identity/effects safe before sharing bodies. Owner before generics and overload sets spanning dimensions.

### TASK-01 · P2 · event and task lowering

**Decisions 12.6–12.8.** Arena CPU ticks budget instructions. Firmware continues on later simulation ticks. There is one program counter and a shared stack, so a yielded nested call cannot retain an ordinary transient frame without a defined transformation. Blocked waits can starve other tasks. Event handlers have explicit checkpoints and no automatic queue or reentry. [Scheduler](../../arena/AvmLaboratory.cs) · [Execution model](../AVM-16-ISA.md)

**Options and gate.** Restrict suspension across non-suspending calls/borrowed locals or lower the active chain to static state with an explicit lifetime proof. Specify fairness and starvation behavior, with blocking/nonblocking waits tested under missed events. Recommend modeling potential suspension in MIR before adding syntax, then choosing a bounded first task subset. Owner before suspension, event dispatch or promises about latency.

### TIME-01 · P1 · time, handles and admission

**Decisions 12.2–12.5.** SYS clock and epoch are separate four-word reads. RobotTime is epoch plus seconds. Adapter reset cancels any active operation, advances epoch and retains bounded records in that robot instance. Poll of an older retained ID may succeed after reset. Evicted IDs return unknown. Wait occupies the single active operation slot. No multi-resource atomic admission protocol exists here. Polling while the world is frozen cannot advance robot time. [Clock/Poll](../../arena/AvmRobotBus.cs) · [Reset, admission and 64-record limit](../../arena/VirtualRobotAdapter.cs) · [Robot contract](../ROBOT-CONTRACT.md)

**Options and gate.** Scope handles to an instance and preserve retained history across epochs, or introduce separately versioned epoch-qualified handles. Define overflow, time sampling across a reset, and timer behavior when epochs differ. Recommend describing single-slot admission as a reference-profile limit and rejecting unsupported concurrent capability promises. Owner before timer arithmetic, nonblocking handles and resource groups. Supporting more concurrency in firmware needs separate approval.

### MEM-01 · P1 · memory validity and protection

**Decisions 10.7, 13.5–13.9.** AVM RAM at zero is addressable, writable and executable. Word access uses little endian, and access faults at installed-memory boundaries. The processor does not tag pointer types, lifetimes, allocations, code ownership or union variants. A zero null sentinel would sacrifice a valid address (RC-017). [AVM memory implementation](../../avm/AvmCpu.cs) · [Memory model decisions](../../ActScript-Handover/DESIGN_DECISIONS.md)

**Options and gate.** Use explicit nullable representation with a validity discriminator or a separately proven representation per layout. Specify bitfield overflow, valid union reads, view lifetimes, allocator metadata and failure paths. Recommend compiler-inserted checks scoped by policy, with runtime trust assumptions explicit. Owner before exposing unsafe memory, packed layouts, pools or protection claims. Stronger runtime isolation would require a different approved mechanism.

### OPT-01 · P1 · observable behavior and optimization

**Decisions 9.7–9.8, 13.9, 14.4–14.8.** Code and data share writable RAM. Live decode can differ from the original map. The ISA table exposes format/size/cycles. Flags, alias sets, host effects, clobbers and fault preconditions need separate analysis against execution code. Even an unused sensor read can latch state or return an error. Reordering it across a halt/fault or CSE of volatile accesses would change observables. [Instruction table](../../avm/AvmInstructionSet.cs) · [CPU](../../avm/AvmCpu.cs) · [Encoder latch](../../arena/AvmRobotBus.cs)

**Options and gate.** Treat unknown writes, inline ASM and host calls conservatively, or allow stronger transforms with verified contracts and effect/flag liveness. Recommend preserving possible faults and addressable identity, with positive and counterexample cases per rewrite. Owner decides the observable surface of protected faults, unsafe code, and retained symbols before optimizing across these boundaries. Closed arithmetic fixtures can proceed without speculative transforms.

### LAYOUT-01 · P1 · reservations, fixed addresses and stack

**Decisions 5.5, 10.3, 14.8.** ActASM rejects overlapping emitted ranges, but an unused origin can create a zero-filled gap below a later claimed byte. The payload spans zero through its highest emitted byte. LoadImage clears all RAM before copying. The CPU initializes SP to RAM size minus two. PUSH decrements before writing. There is no processor boundary between stack and statics, or protection for supposed persistent bytes on reload. [Placement](../ACTASM.md) · [Image length](../../actasm/ProgramImage.cs) · [LoadMemory and Push](../../avm/AvmCpu.cs)

**Options and gate.** Model reservations as compile/link exclusions with explicit load semantics, or separately propose a loader for persistence/relocation. Recommend detecting overlap with both image and budgeted stack, accounting for the empty-stack sentinel and distinguishing payload length from occupied bytes. The slice can use deterministic automatic layout with zero stack demand if its emitted code proves it. Owner before fixed placement, stack budgets, or persistent regions.

### COST-01 · P1 · resource accounting starts in the first slice

**Decisions 11–14, especially 14.9.** An AVMI v1 file is 14 header bytes plus the dense payload. Static instruction costs are in the ISA definition and CPU counters accumulate retired instructions/cycles. Neither predicts wall-time motion or measures worst-case stack use. Multiword arithmetic, scheduler, polling, safety paths, spills and bounded logs can add code and RAM. [Envelope](../../actasm/ProgramImageFile.cs) · [Timing table](../../avm/AvmInstructionSet.cs) · [Execution counters](../../avm/AvmCpu.cs)

**Options and gate.** Use exact layout and per-path instruction costs, separately label estimated worst case and measured run/high-water data, or defer a metric as unknown with its reason. Recommend the plan's minimal report from the first fixture, then extend per emitted feature. Owner accepts slice report fields and proposed resource limits, and approves any later hard policy thresholds before enforcement.

### LIB-01 · P2 · versioned library and capability contracts

**Decision 16.3, also 4.1, 9.9.** Core/Units auto-availability, explicit specialized imports and local version locking are accepted. The reference ABI include supplies numeric symbols only. Proposed library/module names, signatures, accuracy, required capabilities and version ranges lack an existing implementation contract. [Reference include](../../examples/actasm/robot-abi-1.0.inc) · [Library design](../../ActScript-Handover/STANDARD_LIBRARY.md)

**Options and gate.** Freeze all module interfaces together or version minimal APIs per feature with dependency locks and reference cases. Recommend the latter, starting with representation, permitted errors, accuracy and dependency manifests. Owner before publishing APIs. Raw IO meanings remain in reviewed target definitions and libraries.

## Tooling and hardware gates

### REPLAY-01 · P2 · replay fidelity

**Decisions 12.9, 15.3.** Current freeze and tick control physics advancement. Existing debug checks compare interrupted runs, including physical measurements, with tolerances. The robot trace is bounded, and the bus trace suppresses consecutive identical messages. Neither is a complete ordered log of ABI interactions. A body pose and velocity alone do not establish restore of hidden solver state. [Debug checks](../../tests/AvmDebugChecks.cs) · [Trace](../../arena/AvmRobotBus.cs) · [World schedule](../ARCHITECTURE.md)

**Options and gate.** Record full initial processor state and ABI inputs/timing/external edits for program replay. Treat world resimulation from inputs as reconstruction unless restoration of full physics state is demonstrated. Recommend divergence tests including branch timelines, missed events and external edits. Owner approves fidelity and storage targets before reverse/world replay. Any feasibility spike requires separate approval.

### HOT-01 · P2 · patching active programs

**Decision 15.5.** Reset keeps mutable RAM. Reload restores the load image and CPU entry. The debugger can edit paused memory. A source map records original bytes only. Active return addresses, function pointers and inlined bodies may refer to a previous build. [Load/Reload](../../arena/AvmLaboratory.cs) · [Program and debug map](../../actasm/ProgramImage.cs)

**Options and gate.** Offer explicit cold reload, or allow live patch only under demonstrated safe-point, layout, provenance and live-reference checks. Recommend rejecting unverifiable changes with a reason and recording applied interventions. Owner before any hot-patch contract, frame migration or ABI extension.

### TOOL-01 · P2 · debugger, editor and automation

**Decisions 15.1–15.9.** The current lab displays ActASM source ranges, original bytes and live decode. These data do not identify an optimized variable's value or preserve invalid ActScript text during card editing. The repo has headless tests and graphical laboratory controls. Physical inspection and transport have different costs and availability. [CPU Source view](../ACTASM.md#debug-map) · [Development commands](../../README.md#build-test-and-edit) · [Tooling design](../../ActScript-Handover/TOOLING.md)

**Options and gate.** Add external source/IR span composition with explicit unavailable/optimized-out values and lossless text/trivia plus fallback cards, or defer a view that cannot meet those contracts. Recommend breakpoint inspection without hidden IO or target cycles, separate host-overhead measurement, and the same AVM for executable cards and headless tests. Owner before Studio data contracts, transport instrumentation and any separately scoped prototype.

### ENERGY-01 · P2 · measurement model

**Decision 15.7.** VirtualMotor uses a normalized power command and torque/speed dynamics. The currently exposed state does not yield electrical watt-hours, battery loss or hardware power consumption. AVM cycle counts cannot supply those quantities. [Motor model](../../hardware/VirtualMotor.cs) · [Robot ABI units](../AVM-16-ROBOT-ABI.md)

**Options and gate.** Leave electrical energy unavailable, introduce a calibrated model with assumptions, or accept a real sensor measurement with units, interval and provenance. Recommend reporting only available metrics and labeling modeled energy separately. Owner before defining a model or comparing simulator and physical energy.

### PHYSICAL-01 · P2 · physical integration

**Decisions 10.8, 11.8, 15.9.** The current IRobot binding is in-process. Transport, discovery and wire formats are open. Physical implementation, scheduling, invalid-input limits, independent E-stop and watchdog behavior are future work. Simulator freeze explicitly permits held output while time stops. It supplies no physical safety evidence. [Robot contract](../ROBOT-CONTRACT.md) · [Hardware roadmap](../ROADMAP.md)

**Options and gate.** Restrict compatibility claims to the current simulator or qualify an embedded profile with transport/capability negotiation, independent safety validation and measured timing under load. Recommend a separate hardware review, including upload/verification distinct from activation/start (RC-020). Owner before ESP32 work, transport selection, or hardware conformance claims.

## Additional findings from the repository

### ARTIFACT-01 · P0 for build evidence · image selection and map identity

**Decisions 9.9, 10.9, 14.1, 16.5.** The handover suggests an `.avmi` suffix. The current CLI automatically wraps **only** `.avm`. Requesting `.avmi` without `--image` writes raw payload. The assembler reader resolves absolute source paths that feed the external map. Two checkouts can produce identical AVMI and unequal raw maps. [CLI IsImage](../../tools/actasm/Program.cs) · [AssemblyReader](../../actasm/AssemblyReader.cs)

An image hash alone also leaves source attribution ambiguous. Moving an unchanged expression to a different source line can preserve every byte in the AVMI while changing the correct source span. The proposed build manifest binds the selected source, image and map by content.

**Options and gate.** Use ProgramImageFile.Encode/Decode or explicit `--image` and verify the header. Define deterministic ActScript-owned outputs with stable logical names and compare normalized external-map fields while preserving original provenance. An alternative is to standardize build paths. Recommend the API and checkout-independent verification. Owner approves artifact policy and comparison scope before the first slice. No extension heuristic change is needed.

### OBS-01 · P0 for acceptance · retained global and symbol address

**Decisions 1.4, 5.1, 14.4, 14.9, RC-001/003.** AVMI omits debug/symbol data. The assembler's optional map associates emitted symbols with addresses. CPU.ReadMemory returns live bytes, while ProgramImage.Memory represents initial contents. Dead-store elimination could remove the result inspected by a test, and reading the image after HALT could report the initializer. [Symbols and image](../../actasm/ProgramImage.cs) · [CPU API](../../avm/AvmCpu.cs)

**Options and gate.** Keep all globals addressable for this simple slice, or nominate observation roots in a fixture manifest passed through lowering. Recommend the plan's explicit retention and symbol lookup on the assembled build, little-endian read from live RAM after bounded HALT, then reset/reload checks. Avoid enshrining permanent observability of every future local or global. Owner approves fixture visibility and criteria before slice implementation.

### PROFILE-01 · P1 for profiles · stable capability identity

**Decisions 1.2, 9.5, 10.1–10.9.** IRobot exposes installed IDs and capability bindings with current availability. VirtualRobotAdapter reports Busy during an active operation. Disabled sensors can remain installed. ABI ports and command meanings live in the reference bus/include. If generated profiles bind to transient health, identical hardware can compile different programs depending on the moment of export. [Discovery contract](../ROBOT-CONTRACT.md) · [Runtime catalog](../../arena/VirtualRobotAdapter.cs) · [Reference ports](../../arena/AvmRobotBus.cs)

**Options and gate.** Export a reviewed stable programming projection with IDs, bindings, versions, reservations and unit mappings, or maintain a versioned declarative profile independently with consistency checks. Recommend a minimal separate processor-only fixture for slice 1, then choose the authority for reference generation, distinguish compile-time presence from runtime availability and exclude simulation-only state. Owner approves target-fixture scope now and projection/trust/load compatibility before profiles and robot IO.

### ABI-DATA-01 · P1 · information available to typed wrappers

**Decisions 9.3, 11.3–11.4, 12.2.** Poll returns an optional progress sentinel and elapsed ms clipped to 65535 on success. The word 65535 cannot distinguish an exact value from clipping. RobotOperation's richer fields are not all available in the ABI. Encoder word reads use a per-port latch, refreshed by property 0. Each read still checks sensor usability. A failed later word must not yield an invented valid composite. [ReadPort and Poll](../../arena/AvmRobotBus.cs) · [Operation and measurement types](../../contract/RobotContract.cs)

**Options and gate.** Expose ABI-observable bounds/unknown precision and preserve each read's status, or separately version a service exposing richer information. Recommend the former for ABI 1.0, with fixtures for 65534/65535/beyond, missing progress, latch order and failed later reads. Owner before defining typed motion snapshots or encoder wrappers. Any change to service words, status or hardware behavior needs separate approval.
