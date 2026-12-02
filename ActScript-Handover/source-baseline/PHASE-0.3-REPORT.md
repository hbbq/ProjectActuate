# Phase 0.3 evaluation

The lab runs individual motion operations using the accepted drive model and sensor configuration. The robot contract is intended to support behavior portability between the simulator and the owner's ESP32 robot. Shared AVM bytecode execution, local embedded execution, and the proposed toolchain are long-term goals. The instruction set, program representation, and runtime strategy remain open. [Vision](VISION.md) · [Architecture](ARCHITECTURE.md)

## Firmware and control

`MotionRunner` takes a command-only `IDriveCommands` interface, the existing `IRobotSensors` catalog and measurements, drive capability and binding metadata, and a caller-supplied simulation timestamp. The arena uses the same fixed-step clock for firmware and sensor timestamps. The runner advances one operation at a time and returns its status, elapsed seconds, optional progress fraction, optional sensor estimate, and reason.

- **Idle** means the runner is ready after initialization or reset. **Running** includes waiting at zero power for an initial sensor sample.
- **Completed** means the operation's own criterion was reached. **Cancelled** means an operator action or keyboard override interrupted it.
- **Blocked** means the encoder or gyro reported too little progress toward the target over the configured interval. **TimedOut** means the clock reached the operation's deadline first. **Failed** means required hardware, valid measurements, or time became unavailable or unsuitable.
- A rejected start returns a reason and leaves the current result and motor output in place. A second operation cannot take ownership while one is running. Stop is the exception.
- Every accepted completion, failure, timeout, block, cancellation, and reset commands zero motor power. Keyboard override cancels the operation and issues the requested keyboard command in the same physics tick. Direct external motor commands are ignored while firmware owns the drive.
- **Cancel**, **Stop**, and **R** require a held driving key to be released before keyboard motion resumes. **R** resets the arena, sensor clock and readings, and firmware result while retaining applied drive and sensor settings. Stop cancels a running operation with a Stop reason. When idle, it completes after issuing zero power.

Zero power requests braking in the accepted virtual motor model. The chassis can keep moving as it brakes. The firmware reports the command and operation state without inferring physical standstill.

## Operations

Drive and turn operations use nonzero power from −1 to +1, displayed as a percentage in the lab. For measured distance and angle, power is a positive magnitude and the target's sign sets direction. Positive drive goes forward. Positive turn goes left. The API uses seconds, metres and radians, and the lab displays angles in degrees.

| Operation | Completion criterion | Hardware and arguments |
| --- | --- | --- |
| `DriveFor` | Duration elapsed | Forward/reverse drive, duration, signed power |
| `TurnFor` | Duration elapsed | Differential turn, duration, signed power |
| `DriveDistance` | Encoder estimate reaches signed distance | Distinct enabled left and right shaft encoders, known wheel diameter and transmission, distance, power, timeout, no-progress window |
| `TurnAngle` | Integrated gyro estimate reaches signed relative angle | Differential turn, compatible yaw gyro, angle, power, timeout, no-progress window |
| `DriveUntilDistance` | Selected sensor reports a valid distance at or below threshold | Forward/reverse drive, selected range sensor, nonnegative threshold, signed power, timeout |
| `DriveUntilContact` | Selected bumper reports pressed | Forward/reverse drive, selected contact sensor, signed power, timeout |
| `Wait` | Duration elapsed with zero motor power commanded | Simulation clock and motor command interface |
| `Stop` | Zero motor power issued | Motor command interface |

Distance uses the average of both shafts' signed tick changes since the starting readings. Each encoder's own ticks per revolution, the wheel circumference, and the motor-turns-per-wheel-turn ratio convert counts to metres. The reference drive ratio is 1:1. The operation has no heading correction. Encoder completion can occur while the chassis is stationary during slip.

TurnAngle integrates new gyro timestamps by the trapezoid rule and clips the first interval to the operation start. Repeated reads of one sample contribute no extra rotation. To limit overshoot, power tapers over the final 0.6 rad to a minimum of 25% of the requested magnitude. The no-progress windows use direction-corrected sensor estimates. The minimum progress rates are 0.12 m/s times commanded power for encoder distance and 0.025 rad/s for gyro angle. The window is evaluated when suitable sample time has passed.

The capability check uses enabled sensor bindings and compatible hardware. An initial pending sample can wait at zero power. For sensor readings, maximum age is the greater of 0.15 seconds or three nominal sampling periods. Stale, malformed, missing, or incompatible measurements end the operation safely. Gyro saturation fails the turn because the reported rate is clipped. A fresh range **No return** permits continued drive until a valid threshold hit or timeout. Changing or disabling a bound sensor during an operation ends it. The operator chooses both drive direction and the trigger sensor, so an installed rear or angled sensor is a valid choice. [Sensor semantics](PHASE-0.2-REPORT.md)

## Laboratory

Open **Firmware**, choose an operation, and fill in the visible arguments and any sensor selection. The panel shows hardware requirements, availability, and which source owns the drive. The run result includes elapsed simulation time, progress where measurable, and a reason. **Start**, **Cancel**, and **Stop** are available in the tab. A driving key takes back control, including when another lab tab is open.

The estimate comes from the operation. Developer ground truth shows true displacement projected onto the starting forward direction and true accumulated yaw since start. These comparisons freeze when the operation ends. The body can still translate or rotate afterward while braking.

## Try in the laboratory

1. **Timed versus measured drive.** Reset and run `DriveFor` for 0.8 s at 50% power. Compare chassis displacement under two motor settings. Then run `DriveDistance` for 0.7 m at the same power and compare the elapsed time.
2. **Slip versus stall.** Use the accepted low-grip slip preset and back up to the south wall. Release **S**, then run `DriveDistance` at −0.6 m and 100% power. Repeat with the high-grip stall preset. Compare encoder-estimated distance and chassis displacement. [Drive presets](PHASE-0.1-REPORT.md#presets-for-owner-evaluation)
3. **Gyro turns.** Run `TurnAngle` at +90° and 45% power. Compare estimate and ground truth, then change gyro frequency or resolution. Try a turn with the chassis wedged against an obstacle. A single wall can still allow pivoting.
4. **Availability.** Disable an encoder or the gyro from **Sensors**. Return to **Firmware** and check `DriveDistance` or `TurnAngle` alongside `DriveFor`.
5. **Thresholds, contact, and timeout.** From spawn, run `DriveUntilDistance` with `distance.front`, a 0.85 m threshold, and forward power. Reset, then use `DriveUntilContact` with `contact.rear` and reverse power. Try a short timeout or cancel midway. The range guides on the Sensors tab help verify mount direction.

## Verification

- The CLI build passed with zero warnings and errors. The Phase 0.1 and 0.2 smoke suites passed with unchanged measurements, including sensor cadence at 30 and 120 fixed render FPS.
- Firmware test doubles exercised ownership, validation, all operation transitions, deadlines, cancellation, neutral terminal output, encoder conversion, gyro sampling, trigger conditions, and pending, invalid, stale, changed, and unavailable sensors. The portable runner also compiled in an isolated .NET probe without Godot references.
- Headless Jolt runs moved about 0.42 m in both directions with timed drive, reached about 0.74 m estimated for a 0.70 m encoder target, and reached about −0.80 rad estimated for a −0.75 rad right turn. The front range trigger ended at about 0.79 m for a 0.85 m threshold, and an unmatched range trigger timed out at 0.40 s.
- In the blocked reverse trial, the slip preset completed at about −0.60 m encoder estimate with 0.000 m chassis movement. The stall preset reported `Blocked` at about −0.12 m estimated. Tests also covered contact, gyro obstruction, keyboard override, conflicting commands, Stop and reset.
- The default graphical scene launched on Vulkan Forward+ at 1280×800. Scripted pointer and keyboard input verified all eight forms fit, timed operation ownership, cancellation, manual takeover, Stop, reset, and availability updates. The graphical +90° turn showed a 92.4° estimate and 93.3° chassis rotation at completion. The slip example showed −0.69 m estimated and about 0.00 m chassis displacement. The graphical probe reported 60 FPS with VSync. Headless editor import completed and the complete CLI suite passed again in the desktop context.
- Sandboxed Godot runs logged the previously observed Windows certificate-store access error and still passed. [Phase 0.0 environment report](PHASE-0.0-REPORT.md)

## Limits

Firmware reacts at physics-tick and sensor-sample resolution. Encoder baselines use the first available fresh counts, and the two encoders can be sampled at different times. The gyro estimates a relative turn and quantization, sampling delays, and physical braking can affect how far the robot actually turns. The progress heuristic can classify a very slow maneuver as blocked. A fresh range no-return reading is ambiguous, so trigger operations rely on appropriate sensor selection and a timeout.
