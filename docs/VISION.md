# Vision

ProjectActuate is an experimental platform for programmable robots. Its uses can include games, virtual robotics laboratories, autonomous behavior development, AI control, multi-agent simulations, and sim-to-real development. Robotics experiments may eventually include odometry, mapping, sensor fusion, SLAM, and autonomous navigation. RoboRally remains an inspiration for discovering interesting behavior through instructions and physical contact.

## Established goals

- Use simplified, configurable hardware in a physical simulation. Preserve the differences between what happens in the world and what a robot can observe.
- Discover useful behavior through small, interactive experiments. Expect variation in physical outcomes and use SI units where applicable.
- Make behavior portable between a virtual robot and the owner's physical ESP32 robot when they expose compatible capabilities. Their hardware and firmware implementations can differ. The robot contract should be independent of Godot and communication transport.
- Give the simulator and embedded robot a common compiled program format. The simulator should exercise the same portable bytecode as the physical robot, and a physical robot should execute uploaded programs locally.
- Keep independent local safety limits, emergency stop, and appropriate watchdog behavior on physical deployments.

## Proposed programming architecture

A high-level script or game-generated program goes through a compiler, assembly or intermediate representation, and an assembler to produce portable bytecode. A virtual processor executes the bytecode and calls the robot firmware contract.

Working names are **ActScript** for the high-level language, **ActASM** for assembly, **AVM** for the Actuate Virtual Machine, **Actuate Compiler and Assembler**, **AVM Debugger**, and **AVM Embedded** for a runtime targeting ESP32 and potentially other embedded platforms. Register and memory inspection, disassembly, breakpoints, stepping, and tracing are possible debugger features.

Games could generate programs from cards, visual blocks, scripts, or other interfaces. Keyboard control and external AI may drive a compatible robot contract directly. Game modes may eventually vary processor program and data memory, instruction budget, capabilities, parallel resources, reliability, and fault tolerance. Simulated faults could affect virtual registers, memory, sensors, power, and communication. Those faults must stay within the simulation's own data and never affect host memory integrity.

The instruction set, binary format, numeric model, language syntax, processor configuration, and runtime strategy are open design questions.
