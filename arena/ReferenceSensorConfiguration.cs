using System.Collections.Generic;
using System.Numerics;

namespace ProjectActuate;

internal static class ReferenceSensorConfiguration
{
    internal static IReadOnlyList<SensorConfiguration> Create() =>
    [
        new EncoderConfiguration(ArenaSensorSources.LeftEncoderId, true, 30, 360),
        new EncoderConfiguration(ArenaSensorSources.RightEncoderId, true, 30, 360),
        new GyroscopeConfiguration("gyro.yaw", true, 30, 0.01, 8),
        new DistanceConfiguration("distance.front", true, 20, new Vector3(0, 0.12f, -0.64f), -Vector3.UnitZ, 6, 0.01),
        new DistanceConfiguration("distance.rear", true, 20, new Vector3(0, 0.12f, 0.64f), Vector3.UnitZ, 6, 0.01),
        new ContactConfiguration("contact.front", true, 60, new Vector3(0, 0.12f, -0.70f), 0.75),
        new ContactConfiguration("contact.rear", true, 60, new Vector3(0, 0.12f, 0.70f), 0.75),
    ];
}
