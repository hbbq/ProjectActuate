# Vision

ProjectActuate is an experimental platform for programmable robots that move and interact in continuous space. RoboRally inspired the idea of giving robots instructions and watching the results. Here, instructions execute in real time, contact has physical consequences, and robot hardware and control systems can vary between experiments.

## Established principles

- Discover interesting play through small, interactive experiments.
- Give robots functionally simulated components with meaningful capabilities and limits. Differences in motor speed, torque, and acceleration should matter when a drive experiment needs them.
- Use the engine for physical simulation, collision handling, and rendering.
- Treat what the robot can sense as part of the design. Its available hardware determines what firmware can observe and which operations it can offer.
- Keep hardware and control logic testable where practical. Expect variation in physical outcomes and use SI units where applicable.
- Keep the platform open to multiple control styles and game modes.

## Open design questions

- Which situations make physical contact, momentum, and control interesting to a player?
- How much hardware variation improves play, and how much is enough to express meaningful tradeoffs?
- When should a player drive directly, assemble a sequence, or use another control system?
- Which objectives benefit most from the platform? Racing, obstacle courses, cooperation, combat, puzzles, and open-ended sandboxes are candidates.
