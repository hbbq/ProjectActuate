# Architecture

ProjectActuate uses one Godot .NET project. `Arena` coordinates a fixed-step simulation, configuration, resetting the experiment, and developer telemetry. Godot and Jolt integrate the chassis and crate and resolve their contacts with the arena.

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

## Long-term compatibility

A transport- and engine-independent robot contract is the portability target. A future AVM interpreter should be able to call it in the simulator or on the owner's ESP32 robot. The same bytecode format should execute in both environments. Compilers, an assembler and debugging tools would operate on that format. Physical deployments need independent local limits, emergency stop and watchdog behavior. Future fault injection must act only on explicitly simulated state. The AVM instruction set, program representation, runtime strategy, transport, and complete robot contract are open. [Vision](VISION.md)
