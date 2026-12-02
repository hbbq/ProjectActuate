# Library boundaries
Decisions 4, 9, 11–13, 16.3 govern this plan. Dependency direction: application → robotics → hardware → standard → Core/Units → intrinsics → language/AVM. Higher levels may depend on lower; not the reverse. Core and Units automatically available; all others explicit. Versioned local libraries, locked dependencies, no initial dynamic loading or registry. Library code emitted only when reachable or explicitly retained.

| Proposed module | Scope |
|---|---|
| Core | Result, basic helpers and contracts |
| Units | Dimensions, units, conversions |
| Math / Bits | Numeric and bit algorithms |
| Memory / Collections | Copy, fill, compare, explicit pools/arenas/heap, fixed queues/stacks |
| Text / Random / Statistics | UTF-8, seeded PRNG, statistical algorithms |
| Time | Timers and periodic strategies |
| Reliability / Diagnostics | CRC, redundancy, verification, assertions, logs |
| Actuate.Hardware / Motors / Sensors / Drive | Typed component and firmware wrappers |
| Actuate.Control / Geometry / Odometry | Control, geometry and estimation |
| Actuate.Navigation / Mapping / Localization / Communication | Optional specialized algorithms |

Names and API signatures are proposed. Core language mechanisms include dimension typing, generics, component definitions, errors, tasks/events, unsafe and intrinsic lowering; specific motor/sensor meanings are library contracts. No implicit precision downgrade by optimization profile. Alternative math variants must either meet the same numeric contract or be explicitly selected. Tooling metadata (.vis/.card) is external. Advanced algorithms need not gate language 1.0.

## Unit catalog candidates (not finalized)
Distance mm; Duration ms; Angle mrad; AngularVelocity mrad/s; PowerRatio per mille; Timestamp ms (distinct domain/epoch); Speed mm/s; Acceleration mm/s²; AngularAcceleration mrad/s²; Mass g; Force mN; Torque mNm; Energy mJ; Power mW; Frequency Hz; Voltage mV; Current mA; Charge mC; Temperature mK (offset units deferred); Area mm²; Volume mm³; Resistance mΩ. Review rational conversions, scales and relations before normative adoption.
