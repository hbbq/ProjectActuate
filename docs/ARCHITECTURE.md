# Architecture

ProjectActuate uses a Godot .NET application plus standalone libraries for the robot contract, AVM-16 and ActASM. `Arena` coordinates a fixed-step simulation, configuration, resetting the experiment, and developer telemetry. Godot and Jolt integrate the chassis and crate and resolve their contacts with the arena.

| Layer | Responsibility |
| --- | --- |
| External control | `KeyboardDrive` mixes throttle and steering. The lab starts individual firmware operations, and other controllers can issue motor commands through the existing interface. |
| Control ownership | `Arena` arbitrates keyboard, firmware, and direct external output. One operation at a time may own the motors. |
| Robot-facing drive commands | `IDriveCommands` accepts signed left and right motor powers. `IMotorHardware` also provides raw motor state to the simulation and developer tools. |
| Virtual motors and drive | Two independent shaft models respond to motor power and wheel load. The drive applies traction-limited forces at the wheels. [Drive model](PHASE-0.1-REPORT.md) |
| Virtual sensors | `SensorBank` schedules each configured component on a shared simulation clock. The components consume narrow inputs for shaft angle, angular rate, distance, and contact. |
| Robot-facing sensor interface | `IRobotSensors` lists enabled sensor IDs and types and returns typed latest readings with sample timestamps and status. |
| Godot sensor adapters | `ArenaSensorSources` connects the installed components to shaft rotation and the physics world. It converts world data into the inputs required by each sensor. |
| Firmware | `MotionRunner` consumes drive commands, robot-observable measurements, capability metadata and simulation time. It validates and advances one operation and reports its result. [Operations and ownership](PHASE-0.3-REPORT.md) |
| Developer tools | The laboratory edits drive and sensor settings. Its readouts distinguish motor state, robot-observable measurements, firmware estimates and chassis ground truth. |

## Robot-facing boundary

Firmware receives a command-only drive interface and a read-only sensor interface. Sensor bindings and wheel geometry come from the reference robot's hardware profile. Sample age and operation deadlines share the simulated clock. Physical ground truth, raw shaft angle, drive load, ray hits and collision data stay on the simulation side. For the lab, the arena independently measures motion during an operation so the owner can compare it with firmware estimates. [Sensor semantics](PHASE-0.2-REPORT.md)

## Portable robot contract

`ProjectActuate.RobotApi.IRobot` exposes the configured identity, version, inventory, capabilities, measurements, operation results and a bounded event trace. Its C# binding has its own plain .NET project. The semantic specification defines stable identifiers and behavior for other implementations. Serialization and transport are later design decisions. [Robot contract 1.0](ROBOT-CONTRACT.md)

`VirtualRobotAdapter` maps commands and sensor observations to the existing firmware and hardware. It tracks IDs, ownership results, clock epochs, and events. The arena still handles local keyboard arbitration and simulation lifecycle. The laboratory's Firmware controls submit through the contract and the Contract tab reads robot-visible state. Raw engine data stays in device simulation and separate developer telemetry. A standalone fake exercises the compiled binding and shared conformance checks.

## AVM-16

The standalone AVM library owns RAM, registers, decode and instruction semantics. Its host bus carries 16-bit component, property and system-call numbers. The reference `AvmRobotBus` maps those calls to the robot contract. It handles sensor units, status codes, motion IDs and local control ownership. The arena schedules CPU slices using physics time. The CPU laboratory can edit paused or debug-frozen virtual state and decodes the bytes currently in memory. The laboratory retains a separate load image for explicit reload. [ISA](AVM-16-ISA.md) · [Robot ABI](AVM-16-ROBOT-ABI.md)

Debug freeze gates both the arena callback and its Jolt physics space. It keeps the rendering and laboratory UI active. A single simulation step follows the normal physics schedule and pauses again after the engine publishes the updated bodies. The CPU slice is optional for that step. A separate instruction step preserves its robot-facing effects at the current robot time. CPU suspension and emergency stop remain explicit drive safety actions. [Debugger controls](AVM-16-ROBOT-ABI.md#control-and-scheduling-in-projectactuate)

## ActASM

The standalone ActASM library references the AVM instruction definitions and decoder. It assembles instructions and resolves global symbols, placement and includes. The library produces a zero-based initial RAM image with a separate entry address. Its optional debug map contains original source and bytes. The CLI can emit the payload alone, wrap it in a minimal AVMI file, or export the map separately. The CPU receives RAM contents and an entry address through its load interface and has no dependency on ActASM.

The laboratory keeps the editor buffer, latest successful assembly and loaded image separate. The CPU Source view uses the loaded debug map for original source context and the live decoder for current instructions. The reference robot ports and services are handwritten include definitions. They do not enter the generic assembler or decoder. [ActASM reference](ACTASM.md) · [Reference include](../examples/actasm/robot-abi-1.0.inc)

## ActScript milestone 0.1

The standalone ActScript library parses one source file, binds int16 locals and globals into typed HIR, lowers a straight-line MIR block to register-level LIR, then emits symbolic ActASM. ActASM resolves addresses and supplies the bytes, entry and assembly map. The compiler joins the map to ActScript spans, checks layout against a separate processor target and serializes AVMI v1. The CLI publishes the image with a build manifest, map, resource report and generated assembly. Execution and RAM observations use the existing AVM. [Compiler entry](../actscript/Compiler.cs) · [Approved scope](actscript/SPEC.md)

## Long-term compatibility

A transport- and engine-independent robot contract is the portability target. AVM-16 calls the contract in the simulator. The future embedded runtime should do the same via its physical adapter. The same bytecode format should execute in both environments. ActASM and the disassembler operate on those bytes. The future compiler can use the same encodings. Physical deployments need independent local limits, emergency stop and watchdog behavior. Future fault injection must act only on explicitly simulated state. The versioned ISA defines raw bytes and the reference ABI. Embedded deployment packaging, runtime strategy, transport and further contract capabilities remain open. [Vision](VISION.md)
