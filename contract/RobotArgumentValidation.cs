using System;
using System.Linq;

namespace ProjectActuate.RobotApi;

/// <summary>Validates argument shape and constraints. The robot checks availability and component bindings.</summary>
public static class RobotArgumentValidation
{
    public static RobotValidation Validate(RobotCommand command, RobotCapability capability)
    {
        if (!string.Equals(command.Id, capability.Id, StringComparison.Ordinal))
        {
            return new(false, "unsupported_command", $"Command '{command.Id}' is unsupported.");
        }

        if (command.Arguments is null)
        {
            return Invalid("The command must contain an argument map.");
        }

        foreach (var (id, value) in command.Arguments)
        {
            RobotParameter? parameter = capability.Parameters.FirstOrDefault(parameter => parameter.Id == id);
            if (parameter is null)
            {
                return Invalid($"Unknown argument '{id}'.");
            }

            if (!Matches(parameter, value))
            {
                return Invalid($"Argument '{id}' must be a {ExpectedValue(parameter)}.");
            }
        }

        foreach (RobotParameter parameter in capability.Parameters)
        {
            if (parameter.Required && parameter.Default is null && !command.Arguments.ContainsKey(parameter.Id))
            {
                return Invalid($"Missing required argument '{parameter.Id}'.");
            }
        }

        return new(true, "ok", "Arguments are valid.");
    }

    private static bool Matches(RobotParameter parameter, RobotValue value)
    {
        if (value.Kind != parameter.Kind)
        {
            return false;
        }

        return value.Kind switch
        {
            RobotValueKind.Number => value.Number is double number && double.IsFinite(number) &&
                InRange(parameter, number),
            RobotValueKind.Integer => value.Integer is long integer && InIntegerRange(parameter, integer),
            RobotValueKind.Text => value.Text is not null,
            RobotValueKind.Boolean => value.Boolean.HasValue,
            _ => false,
        };
    }

    private static bool InRange(RobotParameter parameter, double value) =>
        (!parameter.ExcludesZero || value != 0) &&
        (parameter.Minimum is not double minimum || value >= minimum) &&
        (parameter.Maximum is not double maximum || value <= maximum);

    private static bool InIntegerRange(RobotParameter parameter, long value)
    {
        // Compare an integer directly with the rounded bound where possible. Converting
        // a large count to double first can round it past an exact inclusive boundary.
        const double exclusiveUpperLimit = 9223372036854775808d;
        return (!parameter.ExcludesZero || value != 0) &&
            (parameter.Minimum is not double minimum || minimum <= long.MinValue ||
                minimum < exclusiveUpperLimit && value >= (long)Math.Ceiling(minimum)) &&
            (parameter.Maximum is not double maximum || maximum >= exclusiveUpperLimit ||
                maximum >= long.MinValue && value <= (long)Math.Floor(maximum));
    }

    private static string ExpectedValue(RobotParameter parameter)
    {
        string kind = parameter.Kind switch
        {
            RobotValueKind.Number => "finite number",
            RobotValueKind.Integer => "whole number",
            RobotValueKind.Text => "text value",
            RobotValueKind.Boolean => "Boolean",
            _ => "valid value",
        };
        if (parameter.ExcludesZero)
        {
            kind = $"nonzero {kind}";
        }

        string bounds = (parameter.Minimum, parameter.Maximum) switch
        {
            (double minimum, double maximum) => FormattableString.Invariant($" in [{minimum}, {maximum}]"),
            (double minimum, null) => FormattableString.Invariant($" at least {minimum}"),
            (null, double maximum) => FormattableString.Invariant($" at most {maximum}"),
            _ => "",
        };

        return $"{kind}{bounds}";
    }

    private static RobotValidation Invalid(string reason) => new(false, "invalid_argument", reason);
}
