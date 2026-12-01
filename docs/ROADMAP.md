# Roadmap

## Phase 0.0 · Foundation and technology evaluation

Godot .NET, C#, Jolt, and Windows desktop were evaluated in a primitive 3D arena and accepted by the owner after a hands-on playtest. The phase established the build, graphical launch, text scene editing, and headless simulation workflow. [Phase 0.0 report](PHASE-0.0-REPORT.md)

## Phase 0.1 · Virtual motors and differential drive

The arena gained two virtual motors, independent driver commands, and traction-limited wheel forces. The owner accepted the drive model and found the baseline, low-grip slip, and high-grip stall configurations useful as references. [Phase 0.1 report](PHASE-0.1-REPORT.md)

## Phase 0.2 · Virtual sensors

The reference robot has encoders, a yaw gyroscope, directional range sensors, and local bumpers. The owner accepted the sensor behavior and laboratory configuration controls after hands-on evaluation. [Phase 0.2 report](PHASE-0.2-REPORT.md)

## Phase 0.3 · Firmware and motion operations

The laboratory runs individual timed, encoder-based, gyro-based, range-triggered, and contact-triggered operations. Firmware uses robot-facing interfaces and simulation time. Operator cancellation and keyboard override share a single drive owner. [Phase 0.3 report](PHASE-0.3-REPORT.md)

## Future directions

Use the laboratory observations to refine the portable robot contract and choose the next behavior experiment. The long-term program path is ActScript or game-generated input through a compiler and assembler to shared AVM bytecode for the simulator and AVM Embedded. Debugging tools, ESP32 support, advanced robot behaviors and game modes remain future work. [Vision](VISION.md)
