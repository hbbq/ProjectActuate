# ProjectActuate

ProjectActuate is an experiment in programmable robots moving through a continuous 3D world. The robot laboratory lets you drive a rigid-body robot with two virtual motors, push a crate, and compare motor settings and sensor readings in the same arena.

## Run on Windows

Use Godot 4.7.2 .NET for Windows x86-64 and the .NET 10 SDK. If the portable engine is missing, download the **.NET** Windows archive and extract it to `.tools/Godot_v4.7.2-stable_mono_win64/` in this checkout, keeping the executables and `GodotSharp/` together. To use an existing portable copy, pass the path to its console executable with `-GodotPath` or set `GODOT_EXE` for the current shell. [Godot 4.7.2 release](https://godotengine.org/download/archive/4.7.2-stable/) · [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

Run the arena from the repository root in PowerShell.

```powershell
.\scripts\dev.cmd
```

| Input | Action |
| --- | --- |
| W or ↑ | Drive forward |
| S or ↓ | Drive backward |
| A or ← | Steer left |
| D or → | Steer right |
| R | Reset with the active settings |

Combine drive and steering to curve, or steer on its own to rotate in place. Releasing the controls commands neutral and brakes the motors.

The laboratory on the right shows virtual motor readings, wheel diagnostics, and chassis ground truth. Enter new settings and select **Apply & reset** to start a fresh run with those settings. **Restore defaults** resets the arena and reinstates the baseline. Compare slip and stall using the [Phase 0.1 presets](docs/PHASE-0.1-REPORT.md#presets-for-owner-evaluation).

Open **Sensors** to inspect both shaft encoders, the yaw gyro, and the front and rear range sensors and bumpers. Select a sensor to edit it. Apply the sensor settings to use them on the next physics tick while keeping the current drive run. Toggle the developer range rays to inspect the two mounts and their configured range. The robot-facing interface lists only enabled sensors. [Phase 0.2 experiments](docs/PHASE-0.2-REPORT.md#try-in-the-laboratory)

Open **Firmware** to select a single operation, set its arguments, and check its required hardware. Start the operation and watch its status, estimate, and chassis comparison. A driving key takes back control. **Cancel** ends the current operation, and **Stop** commands zero motor power. [Phase 0.3 experiments](docs/PHASE-0.3-REPORT.md#try-in-the-laboratory)

Open **Contract** to inspect what a controller can discover and read. The Firmware controls submit through this interface. The event view shows accepted and rejected commands, terminal operations, availability changes, and resets. [Robot contract 1.0](docs/ROBOT-CONTRACT.md)

Open **CPU** to load a bytecode demonstration or paste raw hex. Use **Freeze** to preserve the arena and CPU state, **Step instruction** to execute one instruction, and **Tick** to advance one physics timestep. **Suspend CPU** releases AVM drive while allowing the arena to run. **Emergency stop** zeros motor commands in either simulation state. **Reset CPU** keeps live memory and **Reload program** restores the original bytes. [Bytecode demonstrations](docs/AVM-16-DEMOS.md)

Open **ActASM** to write or open assembly source. Select a demo, choose **Assemble**, inspect its listing and entry address, and select **Load into CPU**. The CPU opens paused. Its **Source** view highlights the original line and shows when live RAM or the PC no longer matches an assembled instruction. The editor, last successful build and loaded program are tracked separately. Use **Open image** to load a CLI-exported AVMI file. [ActASM reference](docs/ACTASM.md) · [Phase 0.6 report](docs/PHASE-0.6-REPORT.md)

## Build, test, and edit

```powershell
.\scripts\dev.cmd -Task Build
.\scripts\dev.cmd -Task Test
.\scripts\dev.cmd -Task Editor
```

`Build` uses the NuGet packages bundled with Godot. `Test` runs the standalone contract, AVM, ActASM and ActScript checks plus the headless simulator suites. The arena scene and its resources are versioned text files. You can edit them directly or open the project in the Godot editor. [Arena scene](arena/Arena.tscn)

Run the standalone toolchain with the .NET SDK.

```powershell
dotnet run --project tools/actasm/ActAsmCli.csproj -- assemble examples/actasm/arrays-and-variables.asm -o array.avm
dotnet run --project tools/actasm/ActAsmCli.csproj -- disassemble array.avm --start 0x40
```

Compile the first ActScript fixture with the standalone .NET SDK.

```powershell
dotnet run --project tools/actscript/ActScriptCli.csproj -- build tests/actscript/fixtures/result.act --target tests/actscript/fixtures/processor.json -o .tools/actscript-output
dotnet run --project tests/actscript/ActScriptChecks.csproj
```

The build command prints the AVMI path on success. The output directory's `actscript.current.json` selects a complete snapshot when its state is `success`. A failed compilation clears that selection and prints a diagnostic. In a snapshot, `program.asm`, `program.avmi`, `symbols.map.json`, `report.json` and `build.json` belong to the same build. [ActScript specification](docs/actscript/SPEC.md) · [Accepted storage and arithmetic baseline](docs/PHASE-0.7.2A-REPORT.md) · [Accepted native operators](docs/PHASE-0.7.2B-REPORT.md) · [Accepted wide values](docs/PHASE-0.7.2C-REPORT.md) · [Wide arithmetic and consolidated numeric coverage](docs/PHASE-0.7.2D-REPORT.md)

## Project documents

- Project intent and open design questions. [Vision](docs/VISION.md)
- Layer responsibilities and sensor isolation. [Architecture](docs/ARCHITECTURE.md)
- Completed phases and directions for later experiments. [Roadmap](docs/ROADMAP.md)
- Processor encodings, host services, and verification. [AVM-16 ISA](docs/AVM-16-ISA.md) · [Robot ABI](docs/AVM-16-ROBOT-ABI.md) · [Phase 0.5.1 report](docs/PHASE-0.5.1-REPORT.md)
- Protocol-independent robot semantics. [Robot contract 1.0](docs/ROBOT-CONTRACT.md)
- Virtual adapter, portability checks, and experiments. [Phase 0.4 report](docs/PHASE-0.4-REPORT.md)
- Firmware operations, ownership, experiments, and verification results. [Phase 0.3 report](docs/PHASE-0.3-REPORT.md)
- Sensor interface, settings, experiments, and verification results. [Phase 0.2 report](docs/PHASE-0.2-REPORT.md)
- Motor and traction model, parameter presets, and verification results. [Phase 0.1 report](docs/PHASE-0.1-REPORT.md)
- Machine inventory and initial technology evaluation. [Phase 0.0 report](docs/PHASE-0.0-REPORT.md)
