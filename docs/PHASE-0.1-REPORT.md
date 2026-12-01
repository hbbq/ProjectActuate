# Phase 0.1 evaluation

The arena now uses two virtual motors and differential drive. Godot 4.7.2 .NET, C#, and Jolt remain the accepted stack. Build and launch from the repository root with `.\scripts\dev.cmd`. The existing crate and four walls provide loads for the experiment.

## Control and drive model

The keyboard mixes throttle and steering into signed left and right driver commands. For example, forward with left steering commands the right motor at full power and the left motor at neutral. An alternate controller can send independent powers through `IMotorHardware`. That interface exposes issued commands, shaft velocity, and signed accumulated shaft rotation. The laboratory reads drive diagnostics and physical ground truth separately.

Each wheel has a 1:1 shaft coupling and an equivalent inertia of **0.035 kg·m²**. The drive torque comes from the signed command minus normalized shaft speed, multiplied by the torque limit and clamped to that limit. At full command the torque drops to zero at the configured no-load speed. Neutral produces a speed-dependent braking torque. The model also caps shaft speed when back-driven. A bounded implicit step advances the shaft at the simulation tick rate, with tire force producing an opposing reaction torque.

The drive takes chassis velocity at each wheel offset and computes signed longitudinal slip as rim speed minus the contact point's speed along the chassis. It applies the corresponding force to the chassis through Godot at the wheel offset. Each wheel has half the chassis weight as its normal load. Grip limits are the configured coefficients times that load. The solver gives longitudinal force priority and limits the remaining lateral force with an elliptical budget. Rolling drag opposes wheel-point movement and fades smoothly below 0.25 m/s. A floor probe gates traction and drag. The shaft continues to rotate according to motor torque while airborne.

The panel flags slip at 0.15 m/s or more of relative rim speed and at least 98% of the longitudinal grip limit. A loaded wheel reports stall when the command is at least 20%, shaft speed is under 0.65 rad/s, and reaction torque reaches 80% of the commanded stall torque without a slip flag. Both behaviors come from wheel load and traction. With the compliant tire law, a stalled wheel can creep slowly rather than settling at exactly zero shaft speed.

## Laboratory settings

The fields configure both motors symmetrically. Type a value or use the arrows in a field. **Apply & reset** commits the staged settings and resets the arena, including shaft state and the distance counters. **R** resets with the active settings. **Restore defaults** restores the baseline and resets in one action. Driving input pauses while a numeric field has focus. Values live in the current application session.

| Setting | Default | Panel range | Effect |
| --- | --- | --- | --- |
| Motor speed | 22 rad/s | 2–60 rad/s | No-load shaft speed at full power and hard speed cap |
| Motor torque | 3 N·m | 0.1–12 N·m | Peak torque per motor |
| Chassis mass | 2.8 kg | 0.5–15 kg | Body mass, inertia, and load available to each wheel |
| Wheel diameter | 0.36 m | 0.16–0.55 m | Rim speed for a given shaft speed and leverage against shaft torque |
| Wheel spacing | 1.00 m | 0.78–1.12 m | Distance between contacts and their yaw lever arm |
| Longitudinal traction | 0.90 | 0–2 | Dimensionless grip available for thrust and braking |
| Lateral traction | 1.00 | 0–2 | Dimensionless grip resisting sideways movement |
| Rolling resistance | 0.035 | 0–0.2 | Dimensionless drag proportional to each wheel's share of weight |

Power, shaft speed and cumulative shaft angle are signed. Load shows the magnitude of the road reaction at the shaft. Chassis ground truth includes world-space velocity, yaw rate, planar displacement from spawn, and cumulative planar distance. The wheel marks rotate with the virtual shafts and the pale nose identifies forward.

## Presets for owner evaluation

Start each trial from the spawn point. Keep settings at their defaults except where shown.

| Preset | Changes | Try |
| --- | --- | --- |
| Baseline | Select **Restore defaults** | Drive forward into the crate, combine forward and steering, and release the controls to brake. |
| Low-grip slip | Torque 4 N·m, longitudinal traction 0.15 | Hold **S** until the south wall stops the chassis. The shaft angle should keep changing and the panel should show **Slip**. |
| High-grip stall | Torque 0.65 N·m, longitudinal traction 1.20 | Hold **S** against the same wall. Compare the near-zero shaft speed and **Stall** indication with the low-grip trial. |

## Verification

- The CLI build passed with zero warnings and errors, and headless editor import completed. The headless smoke suite passed three consecutive runs using native Jolt. It covered keyboard replacement and combined keys, independent motor commands, straight forward and reverse, a spin and a curve, braking, traction, collisions, and full reset.
- The robot pushed the crate 4.63 m. With a configured no-load limit of 8 rad/s and 1.10 N·m, the test observed 7.99 rad/s and a peak of 1.03 N·m. A sideways impulse left 0.72 m/s with zero lateral grip and approximately 0 m/s with default grip after 18 ticks.
- Over the same 75 blocked ticks, the low-grip shaft turned 24.95 rad and the high-grip shaft turned 0.69 rad. Both trials used the same wall and included the expected diagnostic. A 0.6 kg chassis with 5 N·m motors and 0.55 m wheels also stayed finite, grounded, and straight in the short test.
- The graphical Vulkan probe inspected the rendered panel at 1280×800 on the GTX 1050 Ti and observed 59–60 FPS with VSync. It used synthetic Godot pointer and keyboard events to verify staged inputs, **Apply & reset**, live slip telemetry at the wall, **R** with applied settings, **Restore defaults**, and pushing the crate. Physical keyboard feel awaits the owner's evaluation.
- Sandboxed runs logged the previously observed Windows certificate-store access error and still passed the simulation checks. [Phase 0.0 environment report](PHASE-0.0-REPORT.md)

## Limits

This is a flat-floor model with a shared floor probe and fixed per-wheel load. It keeps pitch and roll locked. Contact feedback is compliant, with an approximate one-tick correction for chassis inertia. The chassis uses frictionless engine contact plus small additional linear and angular damping of 0.05 and 0.12. The two virtual wheel contacts provide traction, and the engine handles rigid-body collisions. Rolling drag is modeled separately from the traction budget.

Motor torque, shaft inertia, static load, and slip diagnostics are simplified. Wheel geometry changes the lever arms, rim speed, and visual meshes while shaft inertia stays fixed. Body collision height and length stay fixed as width tracks the wheel envelope. Cross-machine physics repeatability, longer sessions, additional surfaces, and actual drivetrain calibration remain open.
