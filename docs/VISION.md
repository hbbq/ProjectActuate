# Vision

ProjectActuate is an experimental platform for programmable robots. Its uses can include games, virtual robotics laboratories, autonomous behavior development, AI control, multi-agent simulations, and sim-to-real development. Robotics experiments may eventually include odometry, mapping, sensor fusion, SLAM, and autonomous navigation. RoboRally remains an inspiration for discovering interesting behavior through instructions and physical contact.

## Established goals

- Use simplified, configurable hardware in a physical simulation. Preserve the differences between what happens in the world and what a robot can observe.
- Discover useful behavior through small, interactive experiments. Expect variation in physical outcomes and use SI units where applicable.
- Make behavior portable between a virtual robot and the owner's physical ESP32 robot when they expose compatible capabilities. Their hardware and firmware implementations can differ. The robot contract should be independent of Godot and communication transport.
- Give the simulator and embedded robot a common compiled program format. The simulator should exercise the same portable bytecode as the physical robot, and a physical robot should execute uploaded programs locally.
- Keep independent local safety limits, emergency stop, and appropriate watchdog behavior on physical deployments.

## Proposed programming architecture

A high-level script or game-generated program goes through a compiler, assembly or intermediate representation, and an assembler to produce portable bytecode. A virtual processor executes the bytecode and calls the robot firmware contract.

Working names are **ActScript** for the high-level language, **ActASM** for assembly, **AVM** for the Actuate Virtual Machine, **Actuate Compiler and Assembler**, **AVM Debugger**, and **AVM Embedded** for a runtime targeting ESP32 and potentially other embedded platforms. Register and memory inspection, disassembly, breakpoints, stepping, and tracing are possible debugger features.

Games could generate programs from cards, visual blocks, scripts, or other interfaces. Keyboard control and external AI may drive a compatible robot contract directly. Game modes may eventually vary processor program and data memory, instruction budget, capabilities, parallel resources, reliability, and fault tolerance. Simulated faults could affect virtual registers, memory, sensors, power, and communication. Those faults must stay within the simulation's own data and never affect host memory integrity.

AVM-16 ISA 1.1 extends the first executable core and raw byte encoding with stack pointer access and indirect calls. Binary container format, high-level numeric and type systems, language syntax, advanced processor profiles, and embedded runtime strategy remain open. [ISA 1.1](AVM-16-ISA.md)

## Processor research

The owner selected a byte-addressed, 16-bit register architecture with variable-length instructions for AVM-16. MOS 6502, Zilog Z80, AVR, Core War and Redcode, embedded virtual machines, and fault-tolerant computing remain possible references for later extensions. Future instruction-set changes should preserve the portability of compatible bytecode.

A future generic processor and fault model could support simulated memory bit flips, register corruption, conditional opcode replacement such as JE becoming JNE, program counter reset or byte displacement, and clock throttling. Memory protection, watchdogs, recovery, redundant execution, and defensive techniques such as NOP sequences are possible responses or experiments. All effects stay within virtual processor state. The portable compiled program format must eventually run in the simulator and the embedded runtime.

## Toolchain principles

In ActASM, ordinary assembly instructions should correspond one-to-one with machine instructions. The assembler resolves directives, labels and constants and can emit an optional source-address map. A debugger reads current bytes so it can work without source and can show original source alongside live disassembly when a mapping is available.

ActScript should produce AVM code via the assembler or the same encoding mechanism. The high-level compiler validates types, units, hardware and firmware capabilities and the target processor's resources.

Robot definitions live outside program source. ProjectActuate should generate the definition from the actual virtual robot configuration and expose it to players as read-only. Physical ESP32 developers may maintain their definitions manually. Platform-specific mappings connect logical component numbers to devices. The simulator and embedded runtime should execute the same bytecode format locally. [Roadmap](ROADMAP.md)
