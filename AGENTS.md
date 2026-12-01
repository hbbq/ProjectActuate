# ProjectActuate agent instructions

- Keep work in this repository and within the requested phase. Treat roadmap work beyond the requested phase as proposals.
- Keep the Godot project and C# build simple. Introduce abstractions when an experiment gives them a concrete use.
- Use Godot for rendering, rigid-body motion, and collisions. Use SI units where applicable and give physics tests tolerance for variation.
- Preserve the firmware boundary. Future firmware may read only data exposed by installed virtual hardware. Keep ground-truth access in the simulation, tests, and developer tooling.
- Keep Godot scenes and authored resources as versioned text. Use the commands in the README and state which checks actually ran when reporting results, including the distinction between headless and graphical checks. [Development commands](README.md#build-test-and-edit)
- Review the project intent and phase scope before making architectural changes. [Vision](docs/VISION.md) · [Architecture](docs/ARCHITECTURE.md) · [Roadmap](docs/ROADMAP.md)
