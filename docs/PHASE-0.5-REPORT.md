# Phase 0.5 evaluation

This report records the original Phase 0.5 behavior. A later evaluation documents the current ISA and debugger controls. [Phase 0.5.1 evaluation](PHASE-0.5.1-REPORT.md)

AVM-16 executes raw bytecode in a standalone .NET library. The reference simulator attaches a robot bus through Robot Contract 1.0 and schedules CPU slices using physics time. The CPU laboratory loads and inspects programs without changing the accepted motors, sensors, firmware, or physics. [AVM-16 ISA](AVM-16-ISA.md) · [Robot ABI 1.0](AVM-16-ROBOT-ABI.md)

## Consequential decisions

| Area | Decision | Alternative and tradeoff |
| --- | --- | --- |
| Processor state | Eight 16-bit registers, PC, SP and Z/C/N/V flags operate on virtual bytes. | Instruction-level execution supports bytecode and state experiments without logic-level or per-transfer simulation. |
| Memory | Writable unified little-endian RAM, up to 64 KiB. Smaller even installed sizes from 256 bytes use identical encodings. | Separate or protected code would restrict experiments with code writes and displaced instruction boundaries. |
| Instruction encoding | One-byte opcodes, explicit register bytes, and little-endian two-byte immediates or addresses. Instructions vary from one to four bytes. NOP is 00. | Fixed-width decoding simplifies instruction alignment. This layout preserves byte displacement and favors readable, regular operands over dense bit packing. There is no container header yet. |
| Addressing | Literal and register-indirect byte and word addressing. Word data can be unaligned. Branches use absolute targets, and JMPR supplies indirect control flow. | Indexed displacement and more addressing modes can improve code density later. Arithmetic plus register-indirect addressing already handles pointers and arrays. |
| Arithmetic | Results wrap to 16 bits. Signed values use two's complement. C means no borrow after subtraction, and V reflects signed overflow. Signed and unsigned quotient and remainder have separate instructions. Shifts use the count's low nibble. | Saturating arithmetic or language-specific exception rules would change normal machine arithmetic. Explicit semantics permit independent embedded verification. |
| Stack and boundaries | The stack grows downward with even SP and an installed-size-minus-two empty sentinel. A word access never wraps. Sequential PC wraps only at the 16-bit limit, while a taken transfer validates its target. | The sentinel works at full 64 KiB without separate depth state. It leaves the highest two bytes outside stack use. Software is responsible for stack/code overlap in unified RAM. |
| Reset and faults | Load replaces RAM, then resets at the load entry. CPU reset preserves live RAM. Faulting instructions keep pre-instruction CPU state and counters, and bytes at the current PC determine the next decode. | Reloading immutable bytes or prechecking original instruction boundaries would prevent self-modification experiments. Host effects outside the CPU require host-side cleanup. |
| Timing | Costs are 1 for ordinary instructions, 2 for memory, stack and host calls, and 3 for multiply and divide/remainder. Taken branches cost the same as untaken ones. Fractional cycle credit comes from physics time and bounded slices limit work per tick. | Fine-grained bus timing and wall-clock scheduling add complexity or make the simulation depend on render timing. Cycle cost is virtual and does not guarantee host wall-clock runtime. |
| External interface | Separate IN/OUT access and SYS calls use logical 16-bit identifiers. R7 carries status on the reference ABI. The bus receives and returns only virtual register words. | Memory-mapped I/O remains a possible profile. Separate access keeps this initial RAM map and bus ABI independent of a device's register allocation. |
| Robot representation | Power is signed per mille. Measurements and motion arguments use mm, mrad, mrad/s and ms as appropriate. Wide counts, time, epoch, and operation IDs use four low-word-first registers. | Fixed-width scaled values simplify portable implementations. They limit individual syscall arguments to a 16-bit interval or signed quantity and can saturate sensor ranges. |
| Robot progress and control | SYS submits without waiting and returns the Robot Contract operation ID. The program can poll across slices. Pause, step completion, halt, fault, reset and load release AVM-owned drive. Keyboard or another accepted owner can take control. | Blocking calls would freeze host scheduling. Continuing old motor output during a paused inspection would leave the chassis moving under a stopped program. |

## CPU laboratory and demonstrations

Run `.\scripts\dev.cmd` and open **CPU**. Load a built-in demonstration or paste hexadecimal bytes. Run, pause, single-step and reset from the CPU controls. Select an inspection view to edit paused registers, PC, SP, or RAM, view the current PC and live decode, and read the recent bus trace. Use the clock field to experiment with execution rate. CPU pause keeps the physical simulation and sensor clock running.

Nine hand-authored images cover arithmetic, a counting loop, branching, memory, stack and call/return, sensor reads, timed direct motor power, sensor-driven motion, and firmware submission and polling. [Hex bytecode and listings](AVM-16-DEMOS.md)

### Suggested experiments

1. Load **Stack and subroutine** and step CALL and RET. Check SP and the saved return address in RAM.
2. Load **Arithmetic**, inspect and edit its first opcode in memory, and watch the live decode change. Edit PC to an operand byte and step to observe what that byte now decodes as.
3. Reset the arena and run **Sensor approach**. Open the Calls view and inspect the range values and motor commands. Disable the front distance sensor, reset, and run again to see the no-motion behavior and unavailable status.
4. Run **Firmware timed drive** and switch to Contract to inspect the submitted and completed operation while the CPU polls. Try pausing the CPU during the operation and inspect cancellation.

## Verification

- Standalone .NET conformance passed 97 portable golden vectors. Coverage includes all implemented instructions and addressing forms, taken and untaken branches, signed and unsigned boundaries, flags, stack and memory, external status, fault atomicity, writable instruction bytes, execution from operand addresses, and bounded loops. A clean copy containing only the processor and standalone test sources also passed with all package sources cleared. [Golden vectors](../tests/avm/golden-v1.json)
- Adapter checks used a robot double for signed and saturated values, encoder word latches, wide clock and operation IDs, unit scaling, availability codes and operation ownership.
- Headless Jolt executed all nine demonstrations. **Sensor approach** travelled about 2.14 m and halted at or below 800 mm. With its front sensor disabled, the same bytes reported unavailable and produced no movement. A range below the current target reported no return. The firmware demonstration received a real operation ID, polled Running, and observed completion after 1.00 s.
- Integration checked direct power release on pause, step, halt, fault and reset, firmware cancellation on pause, keyboard takeover, and bounded clock execution. At 60 cycles/s the processor spent 29–30 cycles in 30 physics ticks.
- The default graphical scene launched at 1280×800 on Vulkan Forward+. Scripted pointer and keyboard input verified all five tabs, demo and raw hex loaders, CPU run/pause/step/reset, paused edits, PC-highlighted live memory, decode after a byte patch, invalid-opcode reporting and a successful front range trace. Headless editor import and the complete CLI suite also passed.
- Phase 0.1–0.4 regression suites passed. Sandboxed engine runs can still log the known Windows certificate store access error. [Environment report](PHASE-0.0-REPORT.md)

Run `.\scripts\dev.cmd -Task Test` for the whole suite, or `dotnet run --project tests/avm/AvmChecks.csproj` for the processor alone.

## Limits

Version 1.0 ships raw code and a fixed reference robot port map. Container format, generated robot definitions, source maps, the assembler, compiler, Studio and ESP32 runtime belong to their separate planned stages. The reference use of polling consumes CPU slices while firmware is pending. Unified RAM has no automatic separation between stack, data and executable bytes. Current instructions use SP implicitly through stack and call operations. Paused manual edits exercise simulated state without a fault injection system. Physical robot compatibility requires a separate target adapter and independent physical safety limits. [Roadmap](ROADMAP.md)
