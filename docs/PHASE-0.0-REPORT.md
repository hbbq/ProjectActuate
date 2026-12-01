# Phase 0.0 evaluation

**Evaluated on 1 December 2026.** Keep Godot 4.7.2 .NET, C#, Jolt, and Windows desktop as the provisional stack. The arena is ready for the owner's keyboard playtest. Run `.\scripts\dev.cmd` from the repository root.

## Environment and setup

| Item | Finding |
| --- | --- |
| Operating system | Windows 10 Pro 22H2 x64, build 19045.6466 |
| Processor and memory | Intel Core i7-11700K, 8 cores and 16 threads, with 31.84 GiB of physical memory visible to Windows |
| GPU | NVIDIA GeForce GTX 1050 Ti, 4 GiB VRAM, driver 560.94 |
| Installed .NET SDKs | x64 10.0.401 stable and 10.0.200-preview.0.26103.119. Built with 10.0.401 and ran on .NET 10.0.12. The x86 installation supplies runtimes only. The project targets `net10.0`. |
| Existing Godot | No executable on PATH or installation found in the standard and checked local locations |
| Development tools | Git 2.43.0.windows.1, Windows PowerShell 5.1, GitHub CLI 2.100.0, and Visual Studio Community 2026 |

The official archive listed 4.7.2 as stable and 4.8 as a release candidate. The official x64 .NET ZIP was downloaded and its SHA-256 matched the published asset digest. The portable engine lives under `.tools/` together with the local NuGet feed and caches. The scripts use the engine's bundled packages and the existing SDK. They scope PowerShell policy, the CLI cache location, and the .NET settings for PATH additions and HTTPS certificate setup to the command process. Godot normally writes per-user logs. Isolated verification redirected these via process-local `APPDATA`. An early isolated .NET run printed a development-certificate setup notice. A subsequent read of the sandbox account's personal store found zero certificates. The final launcher disables that first-run step and was tested with an empty CLI cache. [Official release archive](https://godotengine.org/download/archive/) · [Published ZIP digest](https://github.com/godotengine/godot-builds/releases/expanded_assets/4.7.2-stable) · [Godot system requirements](https://docs.godotengine.org/en/stable/about/system_requirements.html) · [Godot C# documentation](https://docs.godotengine.org/en/stable/tutorials/scripting/c_sharp/c_sharp_basics.html)

## Simulation and rendering

The arena has a gridded floor, four static walls, a marked rigid-body robot, a movable crate, directional lighting, and an elevated orthographic camera. W/S or the vertical arrows apply 16 N of thrust along the robot's local heading. A/D or the horizontal arrows apply 6 N·m of yaw torque. R restores both bodies' spawn poses and clears their velocities.

Godot runs built-in Jolt at 60 physics ticks per second. The robot locks pitch and roll, uses continuous collision detection, and relies on damping with a frictionless contact material. That produced a straight drive in the crate test after the original friction setting introduced unwanted yaw. These settings are for the placeholder chassis. Forward+ uses Vulkan by default at 1280×800 with VSync. [Godot Jolt guide](https://docs.godotengine.org/en/4.7/tutorials/physics/using_jolt_physics.html)

## Verification

| Check | Result |
| --- | --- |
| C# build and command-line launch | Build passed with zero warnings and errors, including in a clean source copy with an explicitly supplied engine path. The Godot console executable launched the default graphical scene. |
| Engine and headless simulation | The smoke scene identified the native Jolt space state. Both bodies settled. Forward speed reached 2.42 m/s, yaw speed reached 2.55 rad/s, and the crate moved 5.31 m after contact. The south wall stopped the robot at Z = 6.12 m under sustained reverse thrust. The test also verified repeated resets. |
| Graphical interaction | Inspected rendered viewport captures before and after a scripted W press moved the crate, and after a scripted R tap reset both bodies. The checks injected Godot key events. Physical keyboard feel is for the owner's playtest. |
| Graphics API compatibility | Vulkan 1.3.280 ran Forward+ on the GTX 1050 Ti. Short command-line launches also passed with Direct3D 12 feature level 12_0 in Forward+ and OpenGL 3.3 in Compatibility. |
| Frame rate | At 1280×800 with VSync on the approximately 60 Hz display, 282 of 303 samples in the default Vulkan run were 60 FPS. Both reported samples during the rendered drive run were 60 FPS. This establishes performance for the primitive arena under the display cap. |
| Text editing | Godot's headless editor import accepted the authored `.tscn` and `.tres` files. A text change to the robot material changed the next physics run. |

Run `.\scripts\dev.cmd -Task Test` for the repeatable check. It uses synthetic key events through the production input map, checks observable outcomes with tolerances, and returns a failing exit code on assertion failure or an incomplete run. The sandboxed run logged a Windows root certificate store access error and still passed the simulation checks. The desktop-context check ran cleanly. The automated checks cover this arena on this machine. Larger scenes, long simulation sessions, and cross-machine repeatability remain open.

## Proposed Phase 0.1

After the owner tries the arena and decides whether to continue, compare one functional drive model with Phase 0.0's direct force control in the same scene. Give the candidate model a small command boundary and tunable limits. Observe acceleration, steering, and behavior against the crate and wall. Use those observations to choose a later sensor experiment and its first test. [Roadmap](ROADMAP.md)
