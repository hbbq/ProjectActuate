# Phase 0.6 evaluation

ActASM assembles AVM-16 ISA 1.1 source to actual machine code. A standalone disassembler uses the same decoder as the processor. The laboratory can edit, assemble, load and inspect source alongside live RAM. All 14 original hand-authored demos remain independent bytecode fixtures. [ActASM reference](ACTASM.md) · [ISA 1.1](AVM-16-ISA.md)

## Design decisions

| Area | Decision and implications |
| --- | --- |
| Syntax | Global, case-insensitive symbols and explicit register operands keep instructions close to the ISA. Instruction operands, data values and entry expressions can use forward references. Layout expressions must resolve before they affect placement, which avoids iterative placement and ambiguous symbol cycles. |
| Numeric validation | Signed 64-bit expressions use checked arithmetic and context-specific encoding ranges. A valid negative immediate or data value encodes as two’s complement. Literal addresses and SYS IDs are unsigned. |
| Encoding and decoding | The assembler uses the authoritative instruction definitions and validates emitted instructions with the shared decoder. Disassembly preserves valid instruction bytes and emits a byte directive when a line cannot decode. The processor's encodings, timing and execution behavior stay at ISA 1.1. |
| Placement and load | Images consist of a zero-based initial RAM span and an independent entry. This makes initialized data, gaps and reserved storage explicit and keeps capacity checks simple. Dense output can include up to 64 KiB of zero-filled gaps. A sparse loader or linker would add complexity without a current use case. |
| Image files | Raw export contains only machine bytes. A small versioned AVMI envelope adds entry, ISA and size for standalone use. It carries no symbols, source or relocations. |
| Debug mapping | Optional metadata keeps resolved symbols, source snapshots, include sites, mapped ranges and their original bytes separately. The CPU never consults it. The lab labels PC locations that overlap operands, data or unmapped addresses and reports changed bytes next to the live decode. |
| Editor and loading | The editor buffer, latest successful assembly and CPU image are separate. Failed assembly leaves the running or paused CPU image and its map intact. Explicit load enters the CPU debugger paused. The source view follows the loaded snapshot. |
| Reset and reload | CPU reset keeps live memory, and reload restores the initial assembled image, including data. Arena reset still preserves live RAM. Freeze, instruction step, tick, suspend and emergency stop retain their Phase 0.5.1 behavior. |
| Robot compatibility | Robot-specific constants are handwritten include files outside the assembler and CPU. The reference ABI and Robot Contract bindings remain unchanged. |

## Verification

- Standalone ActASM tests checked independent expected encodings and disassembly round trips for all 59 ISA instructions, signed expressions, include resolution and cycles, placement and alignment, invalid source, image limits and metadata. All 14 converted demos matched the original bytes and entries.
- All 117 portable AVM vectors and existing contract, physics, sensors, firmware and AVM regression suites passed through `.\scripts\dev.cmd -Task Test`. The usual Windows certificate-store message appeared in sandboxed Godot processes.
- Headless ActASM integration passed at 30, 60 and 120 fixed render FPS. The checks followed source through JMP, CALL and RET, verified live decode after a byte patch, set PC to an operand, data and unmapped memory, and checked CPU reset, reload and raw image loading. Assembled programs drove the simulated robot using a sensor, issued a time-based motor pulse using robot time, and polled an actual firmware operation to completion.
- A clean source copy with package sources cleared built and ran the standalone assembler, tests and CLI without Godot. Separate CLI checks exercised raw and AVMI output, listing, symbols, JSON map and hex, entry-preserving round trips and malformed input. Failed assembly returned an error and retained the previous output file. Headless editor import succeeded.
- A scripted input check passed in the rendered Godot window at 1280×800 using Vulkan Forward+ on the GTX 1050 Ti. It exercised the six lab tabs, source save and open, assembly listings, paused build and AVMI loads, branch and subroutine highlights, live memory edits, reset and reload, failed-build isolation, and unsaved-edit confirmation. Viewport captures confirmed that original source and live decode are visible together.

## Try in the laboratory

1. Open **ActASM**, choose **arrays and variables**, assemble and load it. Inspect the data near 0000 and the entry at 0040. Freeze and step a loop iteration, then run to HALT. CPU reset keeps the written result. Reload restores the reserved result to zero.
2. Load **Stack and subroutine** and follow the Source view across CALL and RET. Freeze, change PC to an operand or edit an opcode in RAM, and compare the live decode with the original line.
3. Load **Sensor approach**, **checked motor pulse**, or **Firmware timed drive** to exercise range readings, direct motor timing or firmware polling. Inspect status and robot calls in the CPU **External calls** view.
4. Save a source copy, introduce an undefined symbol and assemble. Inspect the diagnostic, then switch to CPU to examine the previously loaded image.

Disassembly is a linear interpretation of bytes. It cannot infer intended control flow, labels or which ranges are data. AVMI files contain executable bytes and entry metadata. The CLI's JSON debug map is a separate export. Build snapshots capture includes at assembly time, so external include edits take effect on the next assembly. The laboratory is scoped to editing, loading and instruction-level inspection. ActScript and generated robot definitions are planned for Phase 0.7. [Roadmap](ROADMAP.md)
