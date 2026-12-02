# Open issues register

P0 = blocker for baseline/first slice, P1 = resolve before affected feature, P2 = later feature; these are proposed priorities, not owner decisions. Each issue remains open. Record evidence, alternatives, recommendation, affected rule IDs and owner decision.

## NUM-01 — P0
Decisions: 3.2,3.3,6.1,6.5

**Question:** Arithmetic promotion, literal typing, compound narrowing, checked/saturate behavior, explicit casts

**Next action:** Resolve before first arithmetic slice; owner approves new rules.

## NUM-02 — P1
Decisions: 3.4–3.7,6.2,6.4

**Question:** Fixed scales, intermediate width, signed remainder, shifts beyond width and dynamic bit bounds

**Next action:** Define before respective feature; distinguish AVM low-nibble shifts from language widths.

## UNIT-01 — P1
Decisions: 4.1–4.5

**Question:** Sub-base values (0.5mm), fixed-point quantities, conversion result types, rational unit algebra, precision and ABI saturation

**Next action:** Owner decision before unit lowering.

## CONST-01 — P0
Decisions: 6.1,14.3

**Question:** Required constant overflow vs optional folding of runtime wraparound; fault preservation and evaluator budget

**Next action:** Define contexts explicitly, profile-independent.

## SYNTAX-01 — P0
Decisions: 2.1–2.4,6.7

**Question:** Lexing, newline continuation, reserved words, identifier alphabet/case, literal syntax and grammar ambiguities

**Next action:** Formalize before parser slice; owner review semantic gaps.

## FLOW-01 — P1
Decisions: 5.1,7.3–7.7,13.1

**Question:** Definite assignment for partial arrays/out, goto scope, dynamic zero step, range overflow, index bounds

**Next action:** Specify before relevant control/data feature.

## ERROR-01 — P1
Decisions: 9.3,11.1–11.9,12.1

**Question:** try/?/throws contracts, typed error conversions, status propagation, safe release, actual terminal fault

**Next action:** Review adapter and firmware; owner approves behavior.

## ABI-01 — P1
Decisions: 8.2–8.9,14.6

**Question:** Function ABI register allocation, word extension, stack order/cleanup, hidden results, tuples, refs, flags, recursion budget

**Next action:** Verify against ISA; freeze before ordinary calls.

## GEN-01 — P2
Decisions: 8.6,13.2

**Question:** Generic constraint taxonomy, Numeric vs Quantity, overload resolution, specialization merging

**Next action:** Formalize before generics.

## TASK-01 — P2
Decisions: 12.6–12.8

**Question:** Stackless nested suspension, ref lifetimes, scheduler starvation, blocking waits and event reentry

**Next action:** Prepare IR contracts early; owner resolves before tasks.

## TIME-01 — P1
Decisions: 12.2–12.5

**Question:** Operation epoch/stale handle rules, clock domains, timer overflow, actual firmware concurrent resource support

**Next action:** Review existing contract; no assumption current firmware supports all future concurrency.

## MEM-01 — P1
Decisions: 10.7,13.5–13.9

**Question:** Bitfield overflow, union validity, pointer null encoding/lifetimes, allocator metadata, actual runtime isolation

**Next action:** Distinguish compiler checks from enforcement; owner decision.

## OPT-01 — P1
Decisions: 9.7–9.8,13.9,14.4–14.8

**Question:** Alias/effect contracts, mutable code vs optimization, retained identities, flags and fault equivalence

**Next action:** Conservative until proven; no arbitrary optimization across unknown writes.

## ISA-01 — P0
Decisions: 9.2,14.1,14.7

**Question:** ISA source 1.0 vs assembler 1.1; verify current opcode table, loader and assembler integration

**Next action:** Read code and phase reports, run existing tests; no ISA changes without approval.

## LAYOUT-01 — P1
Decisions: 5.5,10.3,14.8

**Question:** Dense initial image vs regions/reservations, stack sentinel, fixed code and relocation constraints

**Next action:** Validate actual loader and layout before fixed placement.

## COST-01 — P1
Decisions: 11–14

**Question:** Hidden generated runtime cost, actual stack and multiword helpers, scheduler and checks

**Next action:** Report all emitted bytes/cycles; no zero-cost claim without measurement.

## REPLAY-01 — P2
Decisions: 12.9,15.3

**Question:** Exact Jolt internal physics snapshots, external inputs, branching, cross-platform determinism

**Next action:** Investigate feasibility; label reconstruction vs exact restore.

## HOT-01 — P2
Decisions: 15.5

**Question:** Safe patching, live return addresses/function pointers, inlined code, mutable image provenance

**Next action:** Reject uncertain patch; no automatic relocation.

## TOOL-01 — P2
Decisions: 15.1–15.9

**Question:** Mapping optimized code, lossless cards, host overhead, physical transport/debug instrumentation, headless

**Next action:** Prototype separately; no new runtime.

## ENERGY-01 — P2
Decisions: 15.7

**Question:** Energy model not defined; measured vs modeled

**Next action:** Do not invent model or report hypothetical values as measured.

## SOURCE-01 — P0
Decisions: 1–16

**Question:** Full original transcript not available for steps 1–13; exact labels and example coverage unverified

**Next action:** Reconcile against owner-provided export; retain differences, obtain signoff.

## LIB-01 — P2
Decisions: 16.3

**Question:** Exact core/standard module APIs, precision contracts and capability dependency semantics

**Next action:** Version contracts independently; do not silently define new behavior.

## PHYSICAL-01 — P2
Decisions: 10.8,11.8,15.9

**Question:** ESP32 runtime, transport, watchdog independence, binary/timing compatibility

**Next action:** Validate on hardware in later phase; no safety guarantees from simulator.
