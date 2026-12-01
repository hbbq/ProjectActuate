using System;
using System.Linq;
using System.Threading.Tasks;
using ProjectActuate.ContractTests;
using ProjectActuate.RobotApi;
using static ProjectActuate.ContractTests.RobotContractChecks;

var robot = new FakeRobot();
Require(!typeof(IRobot).Assembly.GetReferencedAssemblies().Any(assembly =>
        assembly.Name!.Contains("Godot", StringComparison.OrdinalIgnoreCase)),
    "The robot contract assembly should have no Godot dependency.");
Require(RobotValue.FromInteger(long.MaxValue).Integer == long.MaxValue &&
    RobotValue.FromBoolean(true).Boolean == true && RobotValue.FromText("test").Text == "test",
    "Scalar values should preserve their types and exact integer payloads.");
Require(robot.Components.Any(item => item.Id == "encoder.left" && !item.Availability.Available) &&
    robot.Capabilities.Any(item => item.Id == RobotIds.DriveDistance && !item.Availability.Available) &&
    robot.ReadSensor("encoder.left").Status == RobotMeasurementStatus.Unavailable,
    "The fake robot should distinguish installed inventory from available capabilities and measurements.");

await Run(robot, seconds =>
{
    robot.Advance(seconds);
    return Task.CompletedTask;
});
CheckBoundedHistory(robot);
Console.WriteLine("Standalone robot contract tests passed.");
