# AVM-16 external interface and robot ABI 1.0

The portable core sees an instruction-level host interface. IN reads a logical component and property, OUT writes one value, and SYS invokes a numbered service with eight 16-bit register words. Host work is non-blocking. The CPU does not interpret any robot IDs or units. A different host may assign its own peripherals and services. The reference adapter maps logical addresses to Robot Contract 1.0 component IDs and commands. [ISA 1.1](AVM-16-ISA.md) · [Robot Contract 1.0](ROBOT-CONTRACT.md)

## Status and representation

IN writes the value and R7. OUT writes only status R7. SYS uses the register assignments listed below and always writes R7. A normal unsuccessful IN returns zero. SYS errors leave the argument words in place, except R7. In a saturated sensor reading the returned word is clipped and can be inspected with status 7.

| R7 | Meaning |
| ---: | --- |
| 0 | Success |
| 1 | Missing or incompatible component, property, service, or capability |
| 2 | Recognized component or capability currently unavailable |
| 3 | Pending sample or encoder rate interval |
| 4 | Distance sample with no return |
| 5 | Invalid sample or time |
| 6 | Stale sample |
| 7 | Saturated value or out-of-range clock |
| 8 | Invalid command argument |
| 9 | Busy or the caller does not own the active drive operation |
| 10 | Unknown or expired operation ID |

Signed words use two's complement. A voltage-independent power ratio uses signed per mille from −1000 to +1000. Distance uses millimetres. Angles and angular rates use milliradians and milliradians per second. Intervals use milliseconds. Sensor real numbers round to the nearest integer, with ties away from zero, and clip to the representable range with a saturation status. The contract still distinguishes no-return, pending and stale from valid zero. Multiword integers use least significant word first. The core itself treats all words as bits.

## Reference peripheral mapping

| Address | Component | Properties |
| --- | --- | --- |
| 0001, 0002 | `motor.left`, `motor.right` | OUT property 0 sets signed motor power. |
| 0010, 0011 | `encoder.left`, `encoder.right` | IN properties 0–3 are signed 64-bit total ticks. Properties 4–7 are signed 64-bit delta ticks. Property 8 is signed 16-bit rate in mrad/s. |
| 0020 | `gyro.yaw` | IN property 0 is signed 16-bit yaw rate in mrad/s. |
| 0030, 0031 | `distance.front`, `distance.rear` | IN property 0 is unsigned 16-bit range in mm. |
| 0040, 0041 | `contact.front`, `contact.rear` | IN property 0 is 0 for clear or 1 for pressed. |

Read encoder property 0 first to latch a usable sample. Subsequent word reads for that encoder take values from the same sample until the next property 0 read. The adapter verifies current usability before delivering a latched value and discards the latch when it sees an unusable reading. Reload and reset clear latches. If a program reads a higher property first, the first usable read primes its latch. Read property 0 again to capture a newer sample. The fixed reference table is a platform mapping and remains separate from the CPU. A future target definition can describe a different map.

## System calls

| SYS service (hex) | Request registers at entry | Result on success |
| --- | --- | --- |
| 0000 | — | R0–R3 unsigned 64-bit robot milliseconds within the epoch, rounded down. |
| 0001 | — | R0–R3 unsigned 64-bit clock epoch. |
| 0010 DriveFor | R0 unsigned duration ms, R1 signed power | R0–R3 operation ID |
| 0011 TurnFor | R0 unsigned duration ms, R1 signed power | R0–R3 operation ID |
| 0012 DriveDistance | R0 signed mm, R1 positive power, R2 timeout ms, R3 progress window ms | R0–R3 operation ID |
| 0013 TurnAngle | R0 signed mrad, R1 positive power, R2 timeout ms, R3 progress window ms | R0–R3 operation ID |
| 0014 DriveUntilDistance | R0 unsigned threshold mm, R1 signed power, R2 timeout ms, R3 distance port | R0–R3 operation ID |
| 0015 DriveUntilContact | R0 bumper port, R1 signed power, R2 timeout ms | R0–R3 operation ID |
| 0016 Wait | R0 unsigned duration ms | R0–R3 operation ID |
| 0017 Stop | — | R0–R3 operation ID for the Stop acknowledgement |
| 0018 Poll | R0–R3 operation ID | R4 state, R5 progress per mille or FFFF if absent, R6 elapsed ms clipped to 65535. ID remains in R0–R3. |
| 0019 Cancel | R0–R3 operation ID | R7 success if AVM owns this active operation. |

Timeout or progress-window word zero requests the robot default. Positive timed powers drive forward or turn left. Signed targets set the direction for measured motion. TurnAngle uses the configured default yaw gyro. A positive operation ID occupies four words and is interpreted within the current robot instance. Poll states are 1 Running, 2 Completed, 3 Cancelled, 4 Blocked, 5 TimedOut, 6 Failed. A submit can finish immediately. A program checks R7 and polls its ID across bounded slices. It can poll retained results even after ownership has ended. The host never waits for a physical completion inside SYS.

## Control and scheduling in ProjectActuate

Robot ABI 1.0 keeps the same port numbers, service numbers, units and status codes under ISA 1.1. The commands below are simulator controls. They have no AVM opcode or Robot Contract representation.

The arena uses a 60 Hz physics timestep. A tick applies pending sensor configuration, advances robot time and samples the state from the previously completed physics step, arbitrates drive and updates firmware, publishes contract operation changes, runs the optional CPU budget, and evaluates drive forces. A requested arena reset takes priority over these updates. Jolt integrates those forces after the arena callback. A motion command issued by the CPU can change drive commands in that tick. A pending firmware operation progresses on subsequent simulation updates.

The CPU clock setting is 60–60,000 cycles per simulation second, with a default of 1,200. The scheduler retains fractional and unspent credit, limits stored credit to 4,096 cycles, and runs bounded slices only for a running CPU. An instruction step consumes its normal architectural cycles and increments the counters. It leaves the automatic scheduler credit untouched.

| Control | Effect |
| --- | --- |
| **Freeze** | Finish publishing the latest completed physics timestep and stop advancing the arena. Preserve body pose and velocity, motor output and ownership, firmware operations, sensors, robot time, CPU state and cycle credit. Rendering and laboratory controls continue. |
| **Step instruction** | While frozen, execute one instruction on a running or paused CPU. Apply its register, RAM and robot-interface effects immediately. A submitted firmware operation can remain pending at the current robot time. HALT and faults still set CPU status, and drive state stays as left by manual steps. |
| **Tick** | Run one normal arena and Jolt timestep, then remain frozen. **Run CPU on tick** includes the usual CPU slice if the CPU is running. Clearing it preserves CPU state and scheduler credit for that timestep. |
| **Resume** | Continue normal simulation with the same CPU state, commands, ownership, operations and clock. A CPU left paused by the operator stays paused until **Run CPU**. Output left by manual steps stays in effect until changed by the program, an operation ending, or a control action. |
| **Suspend CPU** | Stop automatic execution, discard its scheduling credit, release AVM drive output and cancel its own active firmware operation. The arena keeps running if it was running. HALT or a fault during automatic execution also releases AVM drive. |
| **Emergency stop** | Suspend automatic CPU execution, issue the robot's Stop command, cancel active motion regardless of owner and command zero power. Preserve the frozen or running arena state. Keyboard drive requires a fresh press after release. Existing body velocity follows normal physics and braking when time advances. |

Keyboard input can prevent actuator acquisition or take the drive back when simulation updates. Another controller can acquire the drive through the existing contract rules. Local takeover suspends AVM when it owns the drive and leaves the new controller in charge. Contract commands and deliberate lab edits may still change state during a freeze. Sensor changes queued from the lab apply at the next simulation update or arena reset.

**Reset CPU** returns to the loaded entry point with reset registers, flags, stack pointer, fault state and counters. It preserves current RAM, including modified instructions. **Reload program** replaces RAM with the initial load image and zeros the rest, then resets the CPU. Both release AVM-owned drive, reset scheduling credit and clear the ABI encoder latches. They preserve independently owned operations and robot time. **Reset arena** restores the physical world and starts a fresh robot clock epoch as defined by Robot Contract 1.0. It also resets CPU execution state, keeps current RAM and retains the reload image. It can run while the simulation is frozen without advancing time.

Physical robots require independent local limits, watchdogs and emergency stops. Freezing the simulation and retaining output during manual steps are desktop laboratory behaviors. [Phase 0.5.1 evaluation](PHASE-0.5.1-REPORT.md)
