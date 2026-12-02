# Incremental implementation roadmap
Project phases 0.0–0.4 robot foundation, 0.5 AVM, 0.5.1 refinement, 0.6 ActASM are historical baseline; confirm current repo. Phase 0.7.0 is specification/review ONLY. Phase 0.7.x compiler increments below are candidate ordering, not authorization. Studio 0.8 and physical integration 0.9 separate.

| Compiler milestone | Scope | Gate evidence |
|---|---|---|
| 0.1 | minimal vertical main/int16/global/assignment/arithmetic/HALT, AST/HIR/MIR/LIR | actual AVMI executes, result observed; negative diagnostics, baseline tests |
| 0.2 | bool, control flow, functions, stack, basic register allocation | ABI cases, branches, wrap and calls, stack tests |
| 0.3 | units, profiles, definitions, basic robot IO/motion | typed units, real ABI status, actual virtual robot run; include required error handling before motion |
| 0.4 | arrays, structs, enums, refs, generics, libraries | layout and lifetime tests, specialization |
| 0.5 | richer Results, errors, protection, timers, nonblocking ops | faults/status/release and time tests |
| 0.6 | tasks/events, pointers, allocation, inline ASM | suspension, alias and safety contracts |
| 0.7 | advanced optimization and layout | differential, size/cycle regressions, deterministic builds |
| 0.8 | language services, symbols, reports, tests | tooling integration and mapping |
| 0.9 | outstanding language features and stabilization | conformance inventory complete |
| 1.0 | verified normative language scope | owner-approved release; optional advanced Studio/hardware not gating |

This ordering does not defer a feature's mandatory semantics until after it is exposed. E.g. robot motion needs error handling in 0.3, not only 0.5. Unsupported features get explicit diagnostics. Each increment: scope/spec approval → implement → actual execution verification → regressions → report → owner acceptance. No automatic progression. No changes to ISA/ABI or firmware without separate approval. Track actual emitted code, data, stack and CPU costs. Resolve P0 and relevant P1 issues before affected work; nonblocking later issues documented with architecture constraints.
