; On success R0 holds the range in mm. Inspect R7 for STATUS_OK or a sensor status.
.include "../robot-abi-1.0.inc"
.entry start
start:
    MOVI R1, PORT_DISTANCE_FRONT
    MOVI R2, PROP_DISTANCE_RANGE
    IN R0, R1, R2
    HALT
