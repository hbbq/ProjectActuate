using Godot;
using ProjectActuate.RobotApi;
using System;
using System.Globalization;
using System.Text;

namespace ProjectActuate;

public partial class LaboratoryPanel
{
    private IRobot? _contractRobot;
    private Control _contractPage = null!;
    private Label _contractIdentity = null!;
    private Label _contractTime = null!;
    private Label _contractOperation = null!;
    private OptionButton _contractView = null!;
    private ScrollContainer _contractScroll = null!;
    private Label _contractDetails = null!;
    private long? _latestContractOperationId;

    private void BuildContractPage(TabContainer tabs)
    {
        var page = new VBoxContainer { Name = "Contract" };
        page.AddThemeConstantOverride("separation", 6);
        tabs.AddChild(page);
        _contractPage = page;

        _contractIdentity = AddContractLabel(page, "Identity", 15, Teal);
        _contractTime = AddContractLabel(page, "RobotTime", 13, Muted);
        _contractOperation = AddContractLabel(page, "Operation", 13, Ink);
        AddDivider(page);

        _contractView = new OptionButton { Name = "View", FocusMode = FocusModeEnum.None };
        _contractView.AddThemeFontSizeOverride("font_size", 14);
        _contractView.AddItem("Components and sensors");
        _contractView.AddItem("Capabilities");
        _contractView.AddItem("Command and event trace");
        _contractView.Select(0);
        page.AddChild(_contractView);

        _contractScroll = new ScrollContainer
        {
            Name = "Scroll",
            CustomMinimumSize = new Vector2(0, 446f),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FocusMode = FocusModeEnum.None,
        };
        _contractScroll.GetVScrollBar().FocusMode = FocusModeEnum.None;
        page.AddChild(_contractScroll);
        _contractDetails = AddContractLabel(_contractScroll, "Details", 13, Ink);
        _contractDetails.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        _contractView.ItemSelected += _ =>
        {
            _contractScroll.ScrollVertical = 0;
            RefreshContract();
        };
        page.VisibilityChanged += RefreshContract;
    }

    public void InitializeContract(IRobot robot)
    {
        _contractRobot = robot;
        _latestContractOperationId = null;
        var identity = robot.Identity;
        var version = identity.ContractVersion;
        _contractIdentity.Text = $"{identity.Name}\n{identity.Id}";
        _contractIdentity.TooltipText = $"Robot contract {version.Major}.{version.Minor}";
        RefreshContract();
    }

    public void RefreshContract()
    {
        if (_contractRobot is not { } robot || !_contractPage.IsVisibleInTree())
        {
            return;
        }

        RobotTime now = robot.Time;
        var version = robot.Identity.ContractVersion;
        _contractTime.Text = $"Contract {version.Major}.{version.Minor} · {FormatContractTime(now)}";

        var batch = robot.ReadEvents();
        foreach (var item in batch.Events)
        {
            if (item.Kind is "command.accepted" or "operation.terminal" && item.OperationId is long id &&
                (_latestContractOperationId is null || id > _latestContractOperationId))
            {
                _latestContractOperationId = id;
            }
        }

        var operation = robot.ActiveOperation ?? (_latestContractOperationId is long latest
            ? robot.GetOperation(latest)
            : null);
        _contractOperation.Text = DescribeContractOperation(operation);

        string details = _contractView.Selected switch
        {
            1 => DescribeContractCapabilities(robot),
            2 => DescribeContractEvents(batch),
            _ => DescribeContractComponents(robot),
        };
        if (_contractDetails.Text != details)
        {
            _contractDetails.Text = details;
        }
    }

    private static string DescribeContractOperation(RobotOperation? operation)
    {
        if (operation is null)
        {
            return "Operation · idle";
        }

        string progress = operation.Progress is double amount
            ? FormattableString.Invariant($" · {amount:P0}")
            : "";
        string estimate = operation.Estimate is { } quantity
            ? $"\nEstimate · {FormatContractNumber(quantity.Value)} {quantity.Unit}"
            : "";
        string reason = string.IsNullOrEmpty(operation.Message)
            ? ""
            : $"\n{operation.Message}";
        return FormattableString.Invariant(
            $"#{operation.Id} · {operation.CommandId}\n{operation.Status} · {operation.ElapsedSeconds:F2} s{progress}{estimate}{reason}");
    }

    private static string DescribeContractComponents(IRobot robot)
    {
        var details = new StringBuilder();
        foreach (var component in robot.Components)
        {
            details.AppendLine($"{component.Id} · {component.Kind}");
            details.AppendLine(DescribeContractAvailability(component.Availability));
            if (component.Kind.StartsWith("sensor.", StringComparison.Ordinal))
            {
                var sample = robot.ReadSensor(component.Id);
                string timestamp = sample.SampledAt is RobotTime time ? $" · {FormatContractTime(time)}" : "";
                details.AppendLine($"  {sample.Status}{timestamp}");
                foreach (var (name, value) in sample.Values)
                {
                    details.AppendLine($"  {name} = {FormatContractValue(value)}");
                }

                if (!string.IsNullOrEmpty(sample.Message))
                {
                    details.AppendLine($"  {sample.Message}");
                }
            }

            details.AppendLine();
        }

        return details.Length == 0 ? "No installed components." : details.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private static string DescribeContractCapabilities(IRobot robot)
    {
        var details = new StringBuilder();
        foreach (var capability in robot.Capabilities)
        {
            details.AppendLine($"{capability.Name} · {capability.Id}");
            details.AppendLine(DescribeContractAvailability(capability.Availability));

            foreach (var parameter in capability.Parameters)
            {
                details.AppendLine(DescribeContractParameter(parameter));
                if (!string.IsNullOrWhiteSpace(parameter.Description))
                {
                    details.AppendLine($"    {parameter.Description}");
                }
            }

            foreach (var binding in capability.RequiredBindings)
            {
                details.AppendLine($"  {binding.Role} → {binding.ComponentId}");
            }

            details.AppendLine();
        }

        return details.Length == 0 ? "No supported capabilities." : details.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private static string DescribeContractParameter(RobotParameter parameter)
    {
        var text = new StringBuilder($"  {parameter.Id} · {parameter.Kind}");
        if (!string.IsNullOrEmpty(parameter.Unit))
        {
            text.Append($" · {parameter.Unit}");
        }

        if (parameter.Minimum is double minimum)
        {
            text.Append($" · minimum {FormatContractNumber(minimum)}");
        }

        if (parameter.Maximum is double maximum)
        {
            text.Append($" · maximum {FormatContractNumber(maximum)}");
        }

        if (parameter.ExcludesZero)
        {
            text.Append(" · nonzero");
        }

        if (!string.IsNullOrEmpty(parameter.ComponentKind))
        {
            text.Append($" · {parameter.ComponentKind}");
        }

        if (parameter.Default is RobotValue defaultValue)
        {
            text.Append($" · default {FormatContractValue(defaultValue)}");
        }
        else
        {
            text.Append(parameter.Required ? " · required" : " · optional");
        }

        return text.ToString();
    }

    private static string DescribeContractEvents(RobotEventBatch batch)
    {
        if (batch.Events.Count == 0)
        {
            return "Run an operation from Firmware to see command and result events.";
        }

        var details = new StringBuilder();
        if (batch.HistoryLost)
        {
            details.AppendLine("Older events are outside the retained history.");
            details.AppendLine();
        }

        for (int index = batch.Events.Count - 1; index >= 0; index--)
        {
            var item = batch.Events[index];
            string operation = item.OperationId is long id ? $" · operation #{id}" : "";
            string subject = item.CommandId ?? item.ComponentId ?? "";
            details.AppendLine($"{item.Sequence} · {FormatContractTime(item.Time)}{operation}");
            details.AppendLine($"{item.Kind} · {item.Code}");
            if (subject.Length != 0)
            {
                details.AppendLine(subject);
            }

            if (!string.IsNullOrEmpty(item.Message))
            {
                details.AppendLine(item.Message);
            }

            details.AppendLine();
        }

        return details.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private static string DescribeContractAvailability(RobotAvailability availability) =>
        availability.Available ? "Available" :
            string.IsNullOrEmpty(availability.Message)
                ? "Unavailable"
                : $"Unavailable · {availability.Message}";

    private static string FormatContractTime(RobotTime time) =>
        FormattableString.Invariant($"epoch {time.Epoch} / {time.Seconds:F3} s");

    private static string FormatContractNumber(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

    private static string FormatContractValue(RobotValue value) => value.Kind switch
    {
        RobotValueKind.Number when value.Number is double number => FormatContractNumber(number),
        RobotValueKind.Text => value.Text ?? "—",
        RobotValueKind.Integer when value.Integer is long integer => integer.ToString(CultureInfo.InvariantCulture),
        RobotValueKind.Boolean when value.Boolean is bool flag => flag ? "true" : "false",
        _ => "—",
    };

    private static Label AddContractLabel(Node parent, string name, int size, Color color)
    {
        var label = Text("", size, color);
        label.Name = name;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        parent.AddChild(label);
        return label;
    }
}

