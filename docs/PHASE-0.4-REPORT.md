# Phase 0.4 evaluation

The reference robot implements Robot Contract 1.0. The portable contract covers discovery, validation, command submission, sensor reads, operation polling, cancellation, and a bounded event trace. The accepted drive model, sensors, firmware behavior, and presets carry forward. [Robot contract specification](ROBOT-CONTRACT.md) · [Architecture](ARCHITECTURE.md)

## Implementation

- `RobotContract.csproj` is a plain .NET 10 C# binding with a reusable argument validator. It builds independently of the simulator. The contract specification defines semantics suitable for other language bindings and leaves transport representation open.
- `VirtualRobotAdapter` maps stable command IDs and arguments to the existing `MotionRunner`. It reads robot-observable sensors through the existing interface. The arena preserves keyboard arbitration and keeps engine state in local developer diagnostics.
- The reference robot advertises identity `actuate.reference.virtual`, version 1.0, ten installed components, the eight firmware commands and `motor.set_power`. Disabled sensors stay installed. Dependent capabilities and new command submissions reflect current availability. Local keyboard drive can override a firmware operation or direct contract output.
- Every accepted command gets a positive operation ID, including immediate motor changes and Stop. A cancelled operation retains its identity and result. Reset increments the clock epoch and keeps operation IDs and event sequences increasing. The adapter retains the latest 64 accepted operations and 64 events. Clients can recognize a trace gap and reread current state.
- The **Contract** tab displays robot identity and time, inventory and sensor samples, command definitions and bindings, current or latest operation, and recent events. The **Firmware** tab now sends Start, Cancel, and Stop through the contract. **Drive** and **Sensors** retain their existing uses.

## Portability and compatibility

The specification separates accepted meanings, stable IDs, units, status and error codes from the C# representation. The same controller-style conformance checks run against a Godot-free fake and the virtual adapter. They check discovery, command admission and rejected cases, lifecycle, Stop, cancellation, IDs, and bounded trace behavior.

A future embedded adapter can implement the same capabilities with different hardware and use a monotonic local clock. Bounded histories and explicit scalar types limit storage and simplify compatibility testing. Independent local safety limits, emergency stop, and watchdog behavior belong to the physical implementation. The wire encoding, session and transport details, numeric representation outside C#, and AVM instruction set remain open. Local motor power in the simulator can persist until release of drive ownership. Physical adapters may need watchdog limits and should advertise their relevant constraints.

## Verification

- A fresh standalone copy containing only the contract and standalone test sources passed with all NuGet package sources cleared and without Godot project files. The portable assembly and simulator build produced zero warnings and errors.
- Shared conformance and headless Godot checks covered stable discovery, type and argument limits, unsupported commands, all eight firmware operations, direct motor power, operation IDs, progress and terminal results, cancellation and Stop, keyboard takeover, conflicts, reset epochs and event replay.
- Integration tests checked pending, valid, no-return, saturated, absent and disabled sensor readings. Injected samples verified stale and invalid behavior. Robot-visible fields contain no physical pose or collision details.
- With the accepted slip preset, the contract-driven reverse completed at about −0.60 m encoder-estimated distance and 0.000 m chassis movement. The stall preset reported `Blocked`. The existing Phase 0.1–0.3 suites passed with their previous observations.
- The default graphical scene launched on Vulkan Forward+ at 1280×800. A scripted graphical probe verified all four tabs fit, capability arguments and bindings were readable, and Firmware commands produced an accepted ID, running state, terminal result and validation rejection in Contract. Disabling an encoder produced an availability event while preserving inventory. Reset showed the new epoch and a reset event. Headless editor import and the complete CLI suite also passed in the desktop context.
- Sandboxed Godot processes logged the previously observed Windows certificate-store access error and still passed. [Phase 0.0 environment report](PHASE-0.0-REPORT.md)

Repeat the integrated verification with `.\scripts\dev.cmd -Task Test`. Run the Godot-free checks independently with `dotnet run --project tests/contract/ContractChecks.csproj`. In a fresh repository checkout the launcher first copies the Godot build packages supplied by the portable distribution. The separate contract projects have no package dependencies.

## Try in the laboratory

1. **Track a command.** Run `DriveFor` for two seconds in **Firmware**. Switch to **Contract** and choose **Command and event trace**. Follow the same operation ID from acceptance to completion.
2. **Inspect a rejection.** Set a timed drive's power to zero and select **Start**. Find `invalid_argument` in the trace and compare it with the unchanged last operation.
3. **Compare inventory and capability.** Disable `encoder.left` in **Sensors**. In **Contract**, inspect the retained encoder entry and sample status. Switch to **Capabilities** and compare the unavailable `motion.drive_distance` with the available `motion.drive_for`.
4. **Watch takeover and reset.** Start a long operation and press a driving key. Verify its terminal cancellation in the trace. Press **R** and compare the new epoch, persistent earlier IDs, and restarted sample times.

## Limits and next decision

The binding is local to one process and the adapter is designed for the simulator thread. Polling returns a snapshot, and availability can change before submission. The bounded history can omit older records, and the same configured robot identity can be used by a fresh runtime instance with a new ID and cursor scope. The virtual reference supplies one drive and the existing Phase 0.2 sensors. Remote discovery, serialization and hardware deployment are separate future work.

The next planned phase is Processor Research & ISA Design. It requires explicit owner participation before implementation or decisions about a processor design. [Roadmap](ROADMAP.md) · [Processor research](VISION.md#processor-research)
