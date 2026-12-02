# Tooling design

Independent versioned Studio, language services, simulator and hardware integration. The following is the accepted design inventory; UI layouts and file formats are proposals.

## 15.1 — Multi-level debugging
ActScript/HIR/MIR/LIR/ActASM/AVM/hardware views of one actual execution; no interpreter; source mapping best effort; optimized out vs reconstructed; original image vs live RAM; external symbols; physical capability dependent.

## 15.2 — System breakpoints
Source/instruction/conditional, memory read/write/change, register, hit count, one-shot, tracepoint, sensor/status/operation/timing/task/fault/world events; no patching or AVM cycles in simulator; side-effect-free inspection, no hidden sensor calls; source of memory change where known; ground truth external.

## 15.3 — Reverse debugging
Instruction/source/over/out/operation/task stepping, independent physics/time/CPU control; Freeze preserves state, Suspend releases drive, E-stop independent; reverse steps/continue, checkpoints, instruction/program/world history, branch timelines, external changes recorded; off/ring/checkpoints/full/adaptive proposed; exact world restore dependent on physics internals; physical world cannot rewind.

## 15.4 — Memory history and references
Typed and raw views, units/hex/decimal/binary, structs/arrays/pointers/slices, custom typed views, alias analysis when known, history and last writer within trace, snapshot diff, allocator views if available; distinguish unavailable/reconstructed/optimized out/out of scope/invalid/stale/unknown; no invented values or implicit IO.

## 15.5 — Experiment and fault injection
Typed/raw edits, CPU/register/flags/PC/SP/RAM/code patches, controlled hot reload with compatibility checks; reproducible external experiments and seed/schedule, sensor/motor/firmware/comms/power/physics faults; record interventions and branch histories; policy-gated; independent physical safety not bypassable; no auto runtime or AVMI changes for reload.

## 15.6 — Custom visualizers
Standard list/tree plus grid/heatmap/chart/scatter/vector/path/state/graph/bitfield/queue/gauge; declarative type/generic-bound reusable library visualizers, multiple views, snapshot/timeline comparison/export; external truth comparison, no robot function execution or mandatory metadata; .vis proposed, robust to bad data; physical instrumentation may cost resources.

## 15.7 — System profiling
Exact simulator cycle/instruction counts, self/inclusive function metrics, source mapping/inlined attribution, flame graphs/coverage, stack high-water/memory access/pools, tasks/deadlines, firmware/sensor/motor/resource/physics metrics, energy only measured or modeled; compare builds/runs/hardware, regression/export; configurable counters/sampling/detail/trace; host overhead distinct from AVM cycles.

## 15.8 — Shared language services and cards
Authoritative ActScript text, two-way non-destructive card/text editing where representable, generic code cards, preserve comments/format and invalid code, shared undo; robot-aware completion, signatures, hover, references, rename/refactor, diagnostics/quick fixes/format; common frontend independent of Godot, LSP and proposed DAP, CLI/AI; library .card metadata not new semantics or runtime.

## 15.9 — Automated development platform
Unit/processor/integration/simulation/robustness/performance/hardware tests using actual compiled AVM for executable code; headless, test matrices, parallel independent runs, seed/provenance, failure replay, external ground truth assertions, CLI/CI, structured reports; deployment discover/inspect/validate/upload/verify/activate/start/rollback where supported; no motion after upload, physical safety; formats and CLI proposed.

## Integration details
Candidate CLI: act build/check/test/run/simulate/benchmark/replay/deploy/inspect/disassemble. Test definitions may use .scenario, .experiment and .suite; external ground truth assertions never expose truth to the program. LSP for language services; DAP candidate for debug integration. Hot reload requires safe points, active frame and function pointer validation, address/ABI/data layout compatibility; otherwise reject or reload explicitly. All external changes recorded. Physical deployment is capability/permission gated, upload separate from activation and start. No automatic movement.
