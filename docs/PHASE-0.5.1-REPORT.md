# Phase 0.5.1 evaluation

The CPU laboratory supports freezing the arena, stepping an instruction or one physics tick, and resuming the same run. CPU suspension remains a separate drive-control action. AVM-16 ISA 1.1 adds stack pointer access and an indirect call. Robot ABI 1.0 and Robot Contract 1.0 remain the interfaces used by bytecode. [ISA 1.1](AVM-16-ISA.md) · [Robot ABI 1.0](AVM-16-ROBOT-ABI.md)

## Design decisions

| Area | Decision |
| --- | --- |
| Debug freeze | The arena gates its fixed-step updates and Jolt physics space. CPU state, unspent scheduling credit, active operations, actuator ownership, sensor samples and robot time stay in place. Rendering and laboratory controls remain active. |
| Instruction step | One instruction executes against live RAM and the current robot interface. Its architectural cycles count normally. The automatic scheduler credit stays intact. A command or new operation takes effect at the frozen robot time. A manually stepped HALT or fault leaves the last actuator output available for inspection and further world ticks. |
| One simulation tick | The laboratory uses the same fixed-step path as normal execution. At the following engine synchronization point it publishes the new body state and re-freezes the space before another integration. Leaving **Run CPU on tick** off skips the CPU slice and leaves its credit in place. |
| Safe controls | **Suspend CPU** releases AVM drive, cancels AVM-owned motion and clears scheduling credit. **Emergency stop** suspends CPU execution, cancels active firmware regardless of owner, and commands zero power. It preserves the world’s freeze state. Normal keyboard takeover still applies when the arena advances. |
| CPU reset and reload | **Reset CPU** restores the execution state at the loaded entry and keeps live RAM. **Reload program** replaces RAM with a retained copy of the loaded image, zero-fills the remaining bytes, and then resets execution state. Both release AVM drive. **Reset arena** restores the experiment and resets CPU execution state, with live RAM and the reload image intact. |
| SP access | `1A GETSP Rd` and `1B SETSP Rs` each take two bytes and one cycle. SP accepts even addresses from zero through installed memory size minus two. The existing empty-stack sentinel remains representable at every memory size. The highest two installed bytes remain ordinary RAM outside the stack. |
| Indirect call | `54 CALLR Ra` takes two bytes and two cycles. It validates the register target before stack space and uses the existing little-endian return frame. The return address is the sequential PC calculated from the two-byte encoding. |
| Faults and compatibility | All three instructions preserve flags. Invalid SP, invalid targets, and exhausted stack space fault before modifying architectural state or counters. The new instructions use formerly unassigned opcodes. Existing valid ISA 1.0 encodings and timings are preserved. |

Gating the physics space keeps the solver and body state intact. Freezing bodies individually could affect activation and contact state. A timer or a render-frame pause could advance a variable number of physics steps. The selected engine loop publishes body updates before the arena callback and integrates afterward. [Godot 4.7.2 main loop](https://raw.githubusercontent.com/godotengine/godot/4.7.2-stable/main/main.cpp#L4624-L4667)

The existing SP sentinel keeps compiler frames simple and costs one word of theoretical stack capacity compared with a wider sentinel. The processor continues sharing stack, program and data memory. Future generated code must manage overlap and frame layout. A register-indirect call gives function pointers and dispatch tables the same return convention as immediate CALL.

## Verification

- Standalone AVM conformance passed all 117 portable golden vectors. The 97 original vectors are unchanged. Twenty additions cover stack frames, SP limits and alignment, indirect call and return, wrapped sequential PC, decoder faults, and fault atomicity. [Golden vectors](../tests/avm/golden-v1.json)
- Headless Jolt passed at fixed render rates of 30, 60 and 120 FPS. The tests verified frozen chassis and crate pose and velocity, exact single-tick body and sensor advancement, retained direct drive and firmware identity, time-independent instruction stepping, suspension, emergency stop and keyboard release behavior, and CPU reset, reload and arena reset.
- The uninterrupted and interrupted motor-hold runs each advanced 70 simulated ticks at 67 CPU cycles per second. The interrupted run froze after tick 68, waited through seven completed process frames, single-stepped tick 69, and resumed for tick 70. There were no state edits or additional simulated ticks. Both runs retired 78 cycles with identical registers, PC, SP, flags, counts and CPU status. Chassis position, velocity and shaft angle differed by 0.0000 m, 0.0000 m/s and 0.0000 rad at the displayed precision. The checks allow small physical differences across platforms.
- `.\scripts\dev.cmd -Task Build` and `.\scripts\dev.cmd -Task Test` passed, including the Phase 0.1–0.5 regressions. Headless editor import succeeded. The sandboxed Windows certificate store message remained visible during headless runs. [Environment report](PHASE-0.0-REPORT.md)
- A scripted input check passed in the rendered 1280×800 Godot window using Vulkan Forward+ on the GTX 1050 Ti. The probe checked panel bounds, demo and raw-hex loads, freeze, instruction step, both tick modes, resume, suspend, emergency stop, register and memory editing, reset, reload, fault display and SYS tracing. Viewport captures confirmed the frozen firmware panel and PC-highlighted live memory.

## Try in the laboratory

1. Load **Stack frame** or **Indirect subroutine**, select **Freeze**, and step while watching the Registers and Memory views. Inspect the allocated word or saved return address.
2. Load **Debug motor hold**, freeze, and step through both OUTs. Check that the drive owner stays AVM and the robot clock stays fixed. Use **Tick** with **Run CPU on tick** off, then try **Emergency stop** while still frozen.
3. Load **Debug firmware hold** and step to SYS. Note the active operation ID. Wait, tick, then resume and inspect the same operation in Contract. Repeat and use **Suspend CPU** to observe cancellation.
4. Run **Reset and reload** to patch its first byte. Compare the decode at 0000 after **Reset CPU**, **Reset arena**, and **Reload program**. [Hex bytecode and listings](AVM-16-DEMOS.md)

The debugger controls are simulator facilities. Retaining output during inspection is deliberate. Physical robots will require independent actuator limits, watchdogs and emergency stops. The trajectory comparison covers the reference arena and selected test program on the local machine. Physics is tolerance-tested and remains platform-dependent. ActASM, disassembly tooling and source-address mappings are planned for Phase 0.6. [Roadmap](ROADMAP.md)
