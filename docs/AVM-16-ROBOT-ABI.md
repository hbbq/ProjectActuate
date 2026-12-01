# AVM-16 external interface and robot ABI 1.0

The portable core sees an instruction-level host interface. IN reads a logical component and property, OUT writes one value, and SYS invokes a numbered service with eight 16-bit register words. Host work is non-blocking. The CPU does not interpret any robot IDs or units. A different host may assign its own peripherals and services. The reference adapter maps logical addresses to Robot Contract 1.0 component IDs and commands. [ISA 1.0](AVM-16-ISA.md) · [Robot Contract 1.0](ROBOT-CONTRACT.md)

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

## Control and reset

AVM requests use the Robot Contract and its validation. Keyboard input can prevent actuator acquisition or take the drive back. Another controller can take ownership through the existing contract rules. AVM Pause, single-step completion, Halt, Fault, Reset and Load release AVM-owned drive output and cancel its own active firmware operation. They preserve independently owned operations. Local takeover pauses AVM when it owns the drive and leaves the new controller in charge.

The processor clock stops when paused, and the arena and sensors keep running. Single-step allows inspection of the immediate instruction effect, and any drive it acquires is released when Step returns. CPU Reset preserves current RAM and does not reset chassis, sensors or robot clock. Arena reset also resets CPU execution state, restores its load entry and keeps its current RAM. Robot time and operation history retain their Robot Contract semantics. The lab can inspect recent calls. Physical counterparts will need independent local limits and watchdog behavior.
