# Phase 0.2 evaluation

The reference robot now has two rotary encoders, a yaw gyroscope, two directional distance sensors, and two local bumpers. The arena and accepted Phase 0.1 drive model, defaults, and presets carry forward. [Drive presets](PHASE-0.1-REPORT.md#presets-for-owner-evaluation)

## Robot-facing interface

`Arena.Sensors` exposes `IRobotSensors`. `AvailableSensors` lists the stable ID and type of each enabled sensor. `ReadLatest(id)` returns a typed sample for an available ID and null for a disabled or absent ID. The interface contains no Godot objects, world coordinates, collided objects, or chassis pose. `ArenaSensorSources` uses that information internally where a physical measurement needs it. The developer's Drive tab keeps raw motor state, wheel diagnostics, and chassis ground truth separately identifiable. [Architecture](ARCHITECTURE.md)

Each component has its own enabled state and sampling frequency. A shared clock advances by Godot's physics delta. A component takes its first sample on the next physics tick and then samples on its own cadence, at most once per physics tick. Rates such as 13 Hz have intervals rounded to the available physics ticks, with the nominal phase retained over time. Timestamps are elapsed simulation seconds when sampled.

**Pending** means the enabled sensor is waiting for its first sample. **Valid** indicates a usable measurement. A range sensor reports **No return** with an empty distance when its ray finds no surface within range. A gyro reports **Saturated** with a clipped signed rate when the true rate exceeds its configured range. The panel reports disabled sensors separately from the available robot-facing catalog.

## Reference configuration

Mount coordinates are local to the chassis in metres. +X is right, +Y is up, and −Z is forward. Direction yaw is zero forward and positive toward the left. Positive pitch points upward.

| Sensor IDs | Defaults | Reading |
| --- | --- | --- |
| `encoder.left`, `encoder.right` | 30 Hz, 360 ticks/revolution each | Signed accumulated ticks, signed tick delta, and an optional rate in rad/s |
| `gyro.yaw` | 30 Hz, 0.01 rad/s resolution, ±8 rad/s | Angular velocity around the chassis up axis |
| `distance.front`, `distance.rear` | 20 Hz, 6 m range, 0.01 m resolution, mounts at (0, 0.12, ∓0.64) | Range along the configured direction to the nearest body hit |
| `contact.front`, `contact.rear` | 60 Hz, mounts at (0, 0.12, ∓0.70), radius 0.75 m | Pressed or clear inside the configured bumper region |

Each encoder observes its motor shaft. The accepted drive model uses a 1:1 shaft-to-wheel coupling. The encoder converts signed accumulated shaft angle to whole ticks toward zero. It derives rate from consecutive sampled counts and their timestamps. The first sample after reset, reconfiguration, or enabling gives the current count, no interval rotation, and no rate. Counts can change while a wall holds the chassis still.

The gyro measures angular rate and quantizes it to the configured increment. Its sample contains angular rate only. The distance sensor transforms its mount into world space, casts one Godot physics ray, excludes the robot's own body by RID, and quantizes the measured distance. The bumper tests reported Jolt contact points on the robot against a sphere in chassis space. It ignores the supporting floor. The sensor reports a Boolean and discards the identity and other details of each contact. [Godot ray queries](https://docs.godotengine.org/en/4.7/classes/class_physicsdirectspacestate3d.html#class-physicsdirectspacestate3d-method-intersect-ray) · [Godot rigid-body contact data](https://docs.godotengine.org/en/4.7/classes/class_physicsdirectbodystate3d.html#class-physicsdirectbodystate3d-method-get-contact-local-position)

## Laboratory

Use the **Drive** and **Sensors** tabs to keep the arena in view. **Sensors** shows each installed identity, reading, status, and timestamp. Select a sensor to edit its availability, sampling frequency, and type-specific parameters. **Apply sensor** applies the changed configuration on the next physics tick and starts that sensor's sample history again. The chassis and other sensors continue their current run. **R** resets the arena, shafts, and sensor clock and histories while retaining the applied settings. The Drive tab's reset actions behave the same way for sensors. Settings live in the current session.

**Show range rays** displays each enabled range sensor's configured mount, direction, and maximum range as a developer guide. The numerical readout remains the robot-observable distance. The guide adds no collision shape.

## Try in the laboratory

1. **Slip versus stall.** Use the Phase 0.1 low-grip slip and high-grip stall presets. Hold **S** against the south wall and compare rear contact, encoder tick changes, and chassis displacement. The existing recipes use 4 N·m with 0.15 longitudinal traction and 0.65 N·m with 1.20 traction, respectively.
2. **Gyro versus motor activity.** Hold **A** or **D** in open space. Then steer while pressing into a wall or corner and compare the two motor commands with the gyro and chassis yaw-rate readouts. A wall can still let the chassis pivot. The automated test uses two rigid side rails to constrain yaw.
3. **Distance and mounting.** Drive **W** toward the crate with the range guides visible. Reduce the front range below the current reading to see **No return**. Change mount yaw or pitch to aim at a different surface, then apply the settings.
4. **Availability.** Disable one encoder or range sensor and apply. Its row shows **Disabled** while the other instance keeps sampling. Re-enable it to start a fresh measurement interval.

## Verification

- The CLI build passed with zero warnings. The existing Phase 0.1 smoke suite passed with unchanged drive observations.
- The scalar tests covered independent configurations, sample timing, reset, signed tick quantization, finite-difference rate, saturation, no return, and enabling and disabling. Native Jolt integration covered range and mount transforms, self-exclusion, localized contact, free and constrained gyro readings, and encoder behavior in slip and stall.
- At both 30 and 120 fixed render FPS, a 13 Hz sensor produced 26 samples over 120 physics ticks and 2.000 simulation seconds. The two runs processed 60 and 240 render-loop frames, respectively. Spawn readings were 2.88 m to the crate and 2.16 m to the rear wall. A ray that crossed the chassis reached the crate 4.47 m away.
- The gyro measured 2.57 rad/s during free rotation and 0.00 rad/s between test rails, while the commanded wheels remained active. Over 72 blocked physics ticks, one encoder counted −1373 ticks with the slip preset and −38 with the stall preset.
- The default graphical scene launched on Vulkan Forward+ at 1280×800. A scripted graphical probe verified both tabs fit, staged range edits, no return, independent disable, range guides, a rear bumper press at the wall, and reset retaining settings. The probe reported 60 FPS with VSync. It used synthetic Godot input.
- The sandboxed Godot processes logged the previous Windows root certificate store access error and still passed.

## Limits

These are ideal sampled sensors. Quantization, bounded range, and timing are modeled. Bias, drift, noise, lag, and faults could be added within the relevant sensor's sampling function while retaining the interface. Effective update rate is capped by the physics rate. A bumper can miss brief impacts between its samples or contacts omitted from the chassis's finite reported manifold. The range measurement is a narrow ray with no beam width or surface-specific effects. The first gyro adapter projects onto yaw and could supply more axes through a future measurement type.
