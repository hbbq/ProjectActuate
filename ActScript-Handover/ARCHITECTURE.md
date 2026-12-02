# Architecture blueprint

| Layer | Responsibility |
|---|---|
| Frontend | Lossless syntax representation for editor, AST, binding, typed HIR, dimensions, profile and policy validation |
| MIR | Explicit CFG/dataflow/effects, SSA or equivalent; failure paths and suspension lowering; generic specialization |
| LIR | Machine operations, calling convention, register allocation, spill/frame layout, flag liveness |
| ActASM | Real instructions and directives; no duplicate assembler |
| Existing assembler | Address resolution, AVMI and original byte/source map |
| AVM | Actual instruction execution and host interface |
| Host | Firmware, robot contract, safety, simulator and tools |

See decisions 9–10, 12–14. Keep frontend/backend independent of Godot. Reuse shared ISA metadata or derive it from authoritative instruction definitions; do not silently introduce an ISA extension. Maintain observable order and fault behavior, including status checks. Model actual register clobbers (SYS scratch all, IN destination and R7, OUT R7 per supplied ABI). Standard function ABI is separate and not finalized. Candidate R0–R3 arguments/returns, R4–R6 callee-saved, R7 scratch; validate multiword, hidden result pointers, stack argument order, cleanup and flags. No permanent frame pointer required.

## Existing baseline to verify
AVM eight 16-bit registers, PC/SP and Z/C/N/V; unified writable byte RAM, little endian, 256–65536 bytes, stack downward from size−2. CPU reset preserves live memory; reload restores image. ActASM targets ISA 1.1 and emits dense zero-based AVMI with separate entry; verify header/version and actual assembler API. Source baseline includes ISA 1.0 heading and Phase 0.5.1 report; establish exact current ISA, not guessed opcodes. Host calls nonblocking; higher-level blocking wrappers poll actual operation IDs. Robot contract stable component IDs distinct from ActScript names; no true pose in program ABI. Reference documents are in `source-baseline/`.

## Artifacts
Proposed `.act`, `.def`, `.robot`, `.asm`, `.avmi`, `.map.json`, `.build.json`, `.report.json`, `.memory.json`, `.verify.json`; normalized profiles and dependency lock; optional IR dumps. Exact code size, initial image length, file bytes, reserved memory, estimated maximum stack and measured high-water mark are distinct. Hashes identify artifacts, not authorization. Build provenance must include versioned dependencies and effective settings. No runtime relocation or AVMI changes assumed.
