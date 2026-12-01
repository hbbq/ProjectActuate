# Architecture

ProjectActuate uses one Godot .NET project. `Arena` coordinates a fixed-step simulation, configuration, resetting the experiment, and developer telemetry. Godot and Jolt integrate the chassis and crate and resolve their contacts with the arena.

| Layer | Responsibility |
| --- | --- |
| Control system | `KeyboardDrive` mixes throttle and steering into signed left and right motor powers. Other controllers can send those commands through the same interface. |
| Motor interface | `IMotorHardware` accepts driver commands and exposes each driver's command, shaft speed, and signed accumulated rotation to the simulation and developer tools. |
| Virtual motors and drive | Two independent shaft models respond to motor power and wheel load. The drive applies traction-limited forces at the wheels. [Drive model](PHASE-0.1-REPORT.md) |
| Virtual sensors | `SensorBank` schedules each configured component on a shared simulation clock. The components consume narrow inputs for shaft angle, angular rate, distance, and contact. |
| Robot-facing sensor interface | `IRobotSensors` lists enabled sensor IDs and types and returns typed latest readings with sample timestamps and status. |
| Godot sensor adapters | `ArenaSensorSources` connects the installed components to shaft rotation and the physics world. It converts world data into the inputs required by each sensor. |
| Developer tools | The laboratory edits drive and sensor settings. Its readouts distinguish motor state, robot-observable measurements, wheel diagnostics, and chassis ground truth. |

## Sensor isolation

A robot-facing caller can discover enabled sensor IDs and obtain their latest readings through `IRobotSensors`. The interface contains no Godot objects or world-state properties. Each distance reading contains a distance or no return. Each contact reading contains a single local bumper state. The yaw gyroscope reports angular rate. The encoders report quantized shaft movement, including rotation during slip.

Raw motor state and the simulation's true chassis pose and velocity belong to the simulation and developer tools. Future firmware can use dedicated commands and observations from installed components. Drive load, raw shaft angle, contact manifolds, ray hits and collider identities stay on the simulation side of that boundary. [Sensor configuration and semantics](PHASE-0.2-REPORT.md)

## Open design questions

- Which drive command units and tunable limits will be useful across future robot designs?
- Which sensor-limited operations make the difference between observation and world state useful to a player?
- How much physics variation should a test tolerate across runs, machines, and engine upgrades?
- Which architectural boundaries need their own modules after repeated experiments?
