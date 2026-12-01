using System;
using System.Linq;
using ProjectActuate.Avm;
using ProjectActuate.AvmTests;

Checks.Require(typeof(AvmCpu).Assembly.GetReferencedAssemblies().All(reference =>
        !(reference.Name?.Contains("Godot", StringComparison.OrdinalIgnoreCase) ?? false) &&
        reference.Name != "RobotContract"),
    "The processor assembly must be independent of Godot and robot hardware.");
int count = GoldenVectors.Run();
ProcessorChecks.Run();
Console.WriteLine($"Standalone AVM tests passed ({count} golden vectors).");
