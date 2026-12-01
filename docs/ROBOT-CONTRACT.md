# Robot contract 1.0

This document defines the robot-facing interface. [The C# binding](../contract/RobotContract.cs) is an in-process way to call it. The semantics also apply to a compatible implementation in another language. Transport discovery, message framing, serialization and wire encodings are open decisions.

## Identity, names, and discovery

A robot exposes a stable configured ID, a human-readable name, and a major and minor contract version. A controller should require a compatible major version and discover component IDs, capabilities, and argument definitions at runtime. Minor revisions may add optional fields or capabilities. A breaking change to an existing meaning requires a new major version.

Component and command identifiers are case-sensitive strings. Use lowercase ASCII dot-separated segments with letters, digits and internal underscores. Component instances each have their own ID within a robot, such as `encoder.left`. A component kind, such as `sensor.encoder`, describes a family. Commands have stable semantic names such as `motion.drive_for` and `motor.set_power`. Bindings name a role, such as `left_encoder`, and the installed component that fills it. C# type names, enum ordinals, scene paths, and display names carry no protocol meaning.

- **Installed components** report presence. **Availability** says whether an installed component can currently be used and may give a reason. Disabled sensors remain in inventory. The reference inventory includes `drive.base`, `motor.left`, `motor.right`, and the seven Phase 0.2 sensors.
- **Supported capabilities** describe commands the firmware or hardware offers. Each exposes its stable ID, argument definitions, current availability, and concrete bindings where applicable. A sensor's presence alone makes no promise about higher-level commands. Another robot may implement the same motion semantics using different components.
- Availability is a snapshot of current admission conditions. A busy drive may temporarily make commands unavailable while sensors remain available. A parameter naming a component specifies its required kind. When a selectable sensor is required, a capability can be available with at least one choice and still reject an invalid choice.
- Developer diagnostics access simulator state separately. The robot contract contains no chassis pose, actual displacement, ray hit identities, or collision data.

## Values and conventions

Arguments are a map of case-sensitive names to typed **number**, **integer**, **text**, or **Boolean** values. Definitions declare required names, optional defaults, units, inclusive limits, zero exclusions, and component kinds. A number must be finite. Unknown argument names, wrong scalar types, missing required arguments and values outside the declared domain are invalid. The C# binding uses binary64 numbers and signed 64-bit integers. The reference motor controller converts its power to binary32. A compatible wire numeric encoding, byte order, field representation, tolerances across runtimes and an AVM numeric model remain open. Conformance depends on the specified meaning and domain.

The robot-local right-handed convention is +X right, +Y up, and −Z forward. Forward movement and forward shaft counts are positive. Positive yaw turns left around +Y. Physical quantities use seconds, metres, radians and their derived SI units. Motor power is a dimensionless ratio, and completion progress, when present, is a fraction from zero to one.

## Reference commands

The following IDs identify semantics. Concrete arguments and availability are discoverable from each robot. The reference supplies these definitions.

| Command ID | Arguments | Outcome |
| --- | --- | --- |
| `motion.drive_for` | `duration_s` > 0, signed nonzero `power` in [−1, 1] | Complete when the duration elapses. No displacement measurement is required. |
| `motion.turn_for` | `duration_s` > 0, signed nonzero `power` in [−1, 1] | Complete when the duration elapses. Positive power turns left. |
| `motion.drive_distance` | Signed nonzero `distance_m`, `power` in (0, 1], optional `timeout_s` and `no_progress_s` | Complete on the encoder estimate. Reference bindings are two shaft encoders and known wheel geometry and ratio. |
| `motion.turn_angle` | Signed nonzero `angle_rad`, `power` in (0, 1], optional `timeout_s`, `no_progress_s`, and yaw gyro component ID `sensor` | Complete on the gyro-integrated relative angle. Omit the sensor for the reference's default yaw gyro. |
| `motion.drive_until_distance` | `threshold_m` ≥ 0, signed nonzero `power` in [−1, 1], distance component ID `sensor`, optional `timeout_s` | Complete when the chosen sensor reports a valid distance at or below the threshold. Fresh no-return permits continued driving until a measurement or deadline. |
| `motion.drive_until_contact` | Signed nonzero `power` in [−1, 1], contact component ID `sensor`, optional `timeout_s` | Complete when the chosen sensor reports contact. |
| `motion.wait` | `duration_s` > 0 | Complete when the duration elapses while commanding zero motor power. |
| `motion.stop` | Empty map | Issue zero motor power and cancel an active motion, if present. Acknowledgment describes the command output. Physical braking takes time. |
| `motor.set_power` | Motor component ID `motor`, `power` in [−1, 1] | Set one identified channel immediately if the hardware capability is offered. |

Reference timeout and no-progress arguments are positive, with defaults of 10 s and 2 s. Range and contact commands deliberately leave direction to the controller. Sensors may face any direction. [Firmware criteria and behavior](PHASE-0.3-REPORT.md)

The reference permits one motion operation at a time. Stop can preempt it. Direct power commands are rejected while firmware owns the drive. The first direct command takes drive ownership and starts other channels at zero. Subsequent direct commands preserve the other channel. A new accepted firmware operation, Stop, reset or local keyboard drive releases direct ownership. On the reference, direct output persists until overwritten or ownership changes. Physical implementations must impose independent local power limits, watchdog behavior and emergency stop appropriate to the hardware.

## Submission, observations, and cancellation

Validation checks a command against the current catalog and state without writing motors, allocating an ID or emitting an event. It is advisory because conditions may change before submission. Submission revalidates and immediately returns acceptance with an operation ID or rejection with an error code and message. A rejected request leaves any active operation and outputs intact. A command can be accepted and reach a terminal result during the same call. Calls return promptly and do not wait for motion or sensor sampling.

Accepted operation IDs are positive and strictly increasing within a robot runtime instance. Rejection allocates none. Stop has a new ID of its own. If it interrupts motion, the previous ID remains associated with a cancelled result and Stop's separate ID completes when zero power has been issued. Reset never reuses IDs in the same instance and retains earlier results subject to the history bound. A new instance starts a new ID scope, even when it uses the same configured robot identity.

An operation snapshot contains its ID, command ID, status, start and update times, elapsed seconds, optional progress and estimate with unit, a stable code, and a human-readable message. A terminal result is immutable while retained. `ActiveOperation` is absent when no operation owns the drive. `GetOperation` returns the retained result or absence, including for an expired ID. The reference retains the most recent 64 accepted results.

| Status token | Meaning |
| --- | --- |
| `running` | The operation has been accepted and is advancing or waiting for a suitable initial sample. |
| `completed` | The command-specific criterion was reached. It may be an estimate or a motor command acknowledgment. |
| `cancelled` | Operator cancellation, Stop, a local override, or reset interrupted the operation. |
| `blocked` | The firmware's required progress criterion was missed. |
| `timed_out` | The operation deadline elapsed before completion. |
| `failed` | Hardware, sensor data, or another execution requirement became unsuitable. |

Cancellation targets a specific active ID and ends that operation. It allocates no new operation ID. Cancelling an unknown or evicted ID returns `unknown_operation`, and a retained terminal ID returns `not_running`. Reference terminal codes include the status token, with `manual_override`, `stopped`, and `reset` distinguishing cancellation causes. Admission uses `ok`, `unsupported_command`, `invalid_argument`, `unavailable`, and `busy`. Controllers should use codes for behavior and messages for display. Firmware issues zero motor power on exit. Local keyboard override can then issue its own input in the same tick.

## Measurements and time

Read a sensor by its component ID. Every result identifies the requested instance and its sensor kind when known. A sampled result uses robot-local time. The reference defines the following value keys.

| Sensor kind | Keys |
| --- | --- |
| `sensor.encoder` | Signed integer `ticks` and `delta_ticks`. Optional numeric `angular_velocity_rad_s` becomes available after a usable interval. |
| `sensor.gyroscope` | Numeric `angular_velocity_rad_s` on the mounted yaw axis in the reference robot. |
| `sensor.distance` | Numeric `distance_m` for a usable return. |
| `sensor.contact` | Boolean `pressed`. |

| Validity token | Meaning |
| --- | --- |
| `pending` | Available, no sample yet. Timestamp and values absent. |
| `valid` | Usable sampled data. |
| `no_return` | The distance sensor sampled and found no return. Timestamp present, distance value absent. |
| `unavailable` | Unknown, disabled or otherwise inaccessible. Timestamp and values absent. |
| `invalid` | Malformed data or invalid time. Values absent. A trustworthy sample timestamp may still be present. |
| `stale` | The latest sample exceeded its accepted age. Original timestamp present, values absent. |
| `saturated` | A clipped measured value is present and must be treated as limited. |

Robot time is an **epoch** and elapsed seconds within that epoch. Seconds are nonnegative and nondecreasing. New samples of a sensor advance in timestamp order within an epoch. Repeated reads can return the same sample. Compare elapsed times only within the same epoch. The virtual robot uses physics time. A future embedded adapter can use its monotonic local clock. No wall-clock synchronization is assumed.

Reset finishes an active operation as cancelled in the old epoch, increments the epoch, restarts its seconds and clears samples. Retained operation records keep their original timestamps. Other discontinuities that restart the clock require a new epoch or a new instance. Controllers can poll robot time and operation state across their own scheduling ticks. Waiting for completion in a future AVM should suspend program progress cooperatively.

## Event trace and limits

Read events strictly after an exclusive sequence cursor, in sequence order. Sequences advance independently of clock epochs within a runtime instance. A batch supplies the latest sequence and flags lost history when a cursor predates retained events. A reader can inspect retained events and current state after a gap. The reference retains 64 events and publishes these kinds.

- `command.accepted` associates submission with its ID.
- `command.rejected` reports a rejection. A rejected cancellation can identify the targeted ID.
- `operation.terminal` captures the final status code for an accepted ID.
- `component.availability_changed` records an installed sensor becoming enabled or disabled.
- `robot.reset` reports the new epoch.

Progress is visible in the operation snapshot. Sample and progress changes are polled. Trace capacity, timing accuracy, chassis dynamics, motor update rate, and the hardware implementing a capability can vary. Embedded variants should bound retained history and memory. Wire reliability, remote authorization, concurrency guarantees across threads or clients, and session negotiation belong to future transport and runtime work.
