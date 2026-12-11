using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

// ADAPTER (forge-original-test branch).
// Runs this branch's own ForgeSystem code (not master's Forge) and connects it
// to master's message bus, command router and dashboard.
// The adapter only does three things the original code did not do itself:
//   1. drives ReadNextRow() on a 3-second timer,
//   2. publishes each reading as a TelemetryUpdatedMessage,
//   3. publishes any new entries in ForgeAlarms as AlarmRaisedMessage
//      (Critical or Warning).
// It also turns DeviceCommandMessages into the ForgeCommands, including the
// limit commands (SetTemperatureLimits / SetFuelLimits / SetHealthLimits)
// and AddIron, and passes Chamber iron deliveries to ReceiveIron.
// When a reading returns to normal it publishes an AlarmClearedMessage.
internal sealed class ForgeBusAdapter : IDeviceModule, IDeviceCommandTarget
{
    private readonly IMessageBus _messageBus;
    private readonly ForgeSystem _forge = new();
    private readonly object _sync = new();
    private System.Threading.Timer? _timer;
    private int _alarmsPublished;
    private readonly HashSet<Guid> _deliveriesReceived = new();

    public ForgeBusAdapter(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));

        // Commands arrive from the HMI through master's DeviceCommandRouter,
        // which calls HandleCommand and publishes the reply (SRS FR-09).

        // Iron deliveries from the Chamber refill the Forge's stock.
        _messageBus.Subscribe<InventoryDeliveryCompletedMessage>(HandleIronDelivery);
    }

    // Translates a DeviceCommandMessage into one of the original
    // ForgeCommands and returns the reply for the router to publish.
    // Accepts master's dashboard button names ("Start Production", ...)
    // as well as this Forge's own commands (Pause, ResetEmergency, limits, AddIron).
    public CommandResultMessage HandleCommand(DeviceCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);

        string result = command.CommandName switch
        {
            "Start" or "Start Production" => RunCommand(forge => forge.StartProduction()),
            "Pause" or "Pause Production" => RunCommand(forge => forge.PauseProduction()),
            "Stop" or "Stop Production" => RunCommand(forge => forge.StopProduction()),
            "EmergencyShutdown" or "Emergency Stop" => RunCommand(forge => forge.EmergencyShutdown()),
            "ResetEmergency" or "Reset Emergency" => RunCommand(forge => forge.ResetEmergency()),
            "SetTarget" or "Set Target Temperature" when int.TryParse(command.Parameter, out int target)
                => RunCommand(forge => forge.AdjustTemperature(target)),
            "SetTarget" or "Set Target Temperature" => "Invalid temperature: enter a whole number.",

            // Master's +/- buttons move the target by 10C from the current target
            // (or from the current temperature if no target is set yet).
            "Increase Temperature" => RunCommand(forge =>
                forge.AdjustTemperature((forge.Target_temperature ?? forge.Temperature) + 10)),
            "Decrease Temperature" => RunCommand(forge =>
                forge.AdjustTemperature((forge.Target_temperature ?? forge.Temperature) - 10)),

            "AddIron" or "Add Iron" when int.TryParse(command.Parameter, out int units)
                => RunCommand(forge => forge.ReceiveIron(units)),
            "AddIron" or "Add Iron" => "Invalid delivery: enter a whole number of units.",

            // Limit commands carry "warning,critical", for example "800,850".
            "SetTemperatureLimits" when TryParseLimits(command.Parameter, out int warning, out int critical)
                => RunCommand(forge => forge.ChangeTemperatureLimits(warning, critical)),
            "SetFuelLimits" when TryParseLimits(command.Parameter, out int warning, out int critical)
                => RunCommand(forge => forge.ChangeFuelLimits(warning, critical)),
            "SetHealthLimits" when TryParseLimits(command.Parameter, out int warning, out int critical)
                => RunCommand(forge => forge.ChangeHealthLimits(warning, critical)),
            "SetTemperatureLimits" or "SetFuelLimits" or "SetHealthLimits"
                => "Invalid limits: type two numbers like 800,850 (warning, then critical).",

            _ => $"Unknown command: {command.CommandName}"
        };

        // The original commands report refusals as messages such as
        // "Cannot start: ..." or "Invalid temperature: ...".
        bool success =
            !result.StartsWith("Cannot", StringComparison.Ordinal) &&
            !result.StartsWith("Invalid", StringComparison.Ordinal) &&
            !result.StartsWith("Nothing", StringComparison.Ordinal) &&
            !result.StartsWith("Unknown", StringComparison.Ordinal) &&
            !result.EndsWith("already stopped.", StringComparison.Ordinal);

        return new CommandResultMessage
        {
            DeviceId = DeviceId,
            CommandName = command.CommandName,
            Success = success,
            ResultMessage = result,
            Timestamp = DateTime.Now
        };
    }
    // Reads "warning,critical" (for example "800,850") into two whole numbers.
    // Returns false for anything else, such as "abc", "800" or "800,850,900".
    internal static bool TryParseLimits(string? parameter, out int warning, out int critical)
    {
        warning = 0;
        critical = 0;

        string[] parts = (parameter ?? string.Empty).Split(',');
        return parts.Length == 2 &&
            int.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out warning) &&
            int.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out critical);
    }

    public string DeviceId => _forge.DeviceId;
    public string DeviceName => _forge.DeviceName;

    public DeviceStatus Status
    {
        get
        {
            lock (_sync)
            {
                return _forge.Status;
            }
        }
    }

    public DeviceTelemetry GetTelemetry()
    {
        lock (_sync)
        {
            return BuildTelemetry();
        }
    }

    // Uses the original GetTelemetry() unchanged, then adds the individual
    // readings so master's room page can draw its cards and trend charts.
    // Call only while holding _sync.
    private DeviceTelemetry BuildTelemetry()
    {
        DeviceTelemetry telemetry = _forge.GetTelemetry();
        if (_forge.Status == DeviceStatus.Offline)
        {
            return telemetry;
        }

        List<TelemetryMetric> metrics = new()
        {
            new(
                "Temperature",
                _forge.Temperature.ToString(),
                "C",
                Math.Clamp(_forge.Temperature / 10m, 0m, 100m),
                ToStatus(_forge.Temperature_status)),
            new(
                "Fuel level",
                _forge.Fuel_level.ToString(),
                "%",
                Math.Clamp(_forge.Fuel_level, 0, 100),
                ToStatus(_forge.Fuel_level_status)),
            new(
                "Equipment health",
                _forge.Equipment_health.ToString(),
                "%",
                Math.Clamp(_forge.Equipment_health, 0, 100),
                ToStatus(_forge.Equipment_health_status)),
            new(
                "Smoke level",
                _forge.Smoke_level.ToString(),
                "ppm",
                Math.Clamp(_forge.Smoke_level / 2m, 0m, 100m),
                ToStatus(_forge.Smoke_status)),
            // The names below match what master's dashboard shows
            // in the Forge's "Operational controls" strip.
            new(
                "Smoke status",
                _forge.Smoke_status,
                string.Empty,
                null,
                ToStatus(_forge.Smoke_status)),
            new(
                "Iron inventory",
                _forge.Iron_units.ToString(),
                "units",
                Math.Clamp(
                    _forge.Iron_units * 100m / Math.Max(1, _forge.Config.Starting_iron_units),
                    0m,
                    100m),
                ToStatus(_forge.Iron_status)),
            new(
                "Iron weight",
                _forge.Iron_weight_kg.ToString(),
                "kg",
                null,
                ToStatus(_forge.Iron_status)),
            new(
                "Inventory status",
                _forge.Iron_status,
                string.Empty,
                null,
                ToStatus(_forge.Iron_status)),
            new(
                "Production",
                _forge.Production_status.Replace('_', ' '),
                string.Empty,
                null,
                _forge.Status),
            new(
                "Active alarms",
                ActiveAlarmsText(),
                string.Empty,
                null,
                ActiveAlarmsStatus())
        };

        if (_forge.Target_temperature is int target)
        {
            metrics.Insert(1, new TelemetryMetric(
                "Target temperature",
                target.ToString(),
                "C",
                Math.Clamp(target / 10m, 0m, 100m),
                DeviceStatus.Normal));
        }

        telemetry.Metrics = metrics;
        return telemetry;
    }

    // Call only while holding _sync.
    private string ActiveAlarmsText()
    {
        Dictionary<string, string> active = _forge.Alarms.Active_alarms;
        return active.Count == 0
            ? "None"
            : $"{active.Count} ({string.Join(", ", active.Keys)})";
    }

    // Call only while holding _sync.
    private DeviceStatus ActiveAlarmsStatus()
    {
        Dictionary<string, string> active = _forge.Alarms.Active_alarms;
        if (active.Values.Any(message => message.StartsWith("CRITICAL", StringComparison.Ordinal)))
        {
            return DeviceStatus.Critical;
        }

        return active.Count > 0 ? DeviceStatus.Warning : DeviceStatus.Normal;
    }

    private static DeviceStatus ToStatus(string status) =>
        status switch
        {
            "Critical" => DeviceStatus.Critical,
            "Warning" => DeviceStatus.Warning,
            _ => DeviceStatus.Normal
        };

    public void Initialize()
    {
        lock (_sync)
        {
            _forge.Initialize();
            _alarmsPublished = _forge.Alarms.Alarm_list.Count;
        }

        Publish();
    }

    public void StartMonitoring()
    {
        StopMonitoring();

        lock (_sync)
        {
            _forge.StartMonitoring();
        }

        _timer = new System.Threading.Timer(
            _ => Tick(),
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(3));
    }

    public void StopMonitoring()
    {
        _timer?.Dispose();
        _timer = null;

        lock (_sync)
        {
            _forge.StopMonitoring();
        }
    }

    // Runs one of the original ForgeCommands (StartProduction, ResetEmergency,
    // AdjustTemperature, ...) safely and publishes the updated state.
    public string RunCommand(Func<ForgeSystem, string> command)
    {
        string result;
        lock (_sync)
        {
            result = command(_forge);
        }

        Publish();
        return result;
    }

    private void Tick()
    {
        lock (_sync)
        {
            _forge.ReadNextRow();
        }

        Publish();
    }

    private void Publish()
    {
        DeviceTelemetry telemetry;
        string[] newAlarms;
        string[] newAlarmReadings;

        lock (_sync)
        {
            telemetry = BuildTelemetry();
            List<string> alarms = _forge.Alarms.Alarm_list;
            newAlarms = alarms.Skip(_alarmsPublished).ToArray();
            newAlarmReadings = _forge.Alarms.Alarm_readings.Skip(_alarmsPublished).ToArray();
            _alarmsPublished = alarms.Count;
        }

        _messageBus.Publish(new TelemetryUpdatedMessage(telemetry));

        for (int i = 0; i < newAlarms.Length; i++)
        {
            string alarm = newAlarms[i];
            string reading = i < newAlarmReadings.Length ? newAlarmReadings[i] : string.Empty;

            // A reading going back to normal is its own message, so the dashboard
            // records it as the alarm being resolved, not as a new alarm.
            if (SeverityOf(alarm) == "Cleared")
            {
                _messageBus.Publish(new AlarmClearedMessage(
                    telemetry.DeviceId,
                    telemetry.DeviceName,
                    reading,
                    alarm,
                    DateTime.Now,
                    $"{telemetry.DeviceId}:{reading}"));
                continue;
            }

            _messageBus.Publish(new AlarmRaisedMessage
            {
                // Alarms about one reading get an ID, so master's alarm tracking
                // links them to their AlarmClearedMessage. One-off events have none.
                AlarmId = reading == string.Empty ? string.Empty : $"{telemetry.DeviceId}:{reading}",
                DeviceId = telemetry.DeviceId,
                DeviceName = telemetry.DeviceName,
                Severity = SeverityOf(alarm),
                Description = alarm,
                Timestamp = DateTime.Now
            });
        }
    }

    // Iron deliveries from the Chamber arrive on the bus. Each delivery is only
    // counted once, even if the same message is seen twice.
    private void HandleIronDelivery(InventoryDeliveryCompletedMessage delivery)
    {
        if (delivery.SourceDeviceId != "CHAMBER-001" ||
            delivery.DeliveryId == Guid.Empty)
        {
            return;
        }

        lock (_sync)
        {
            if (!_deliveriesReceived.Add(delivery.DeliveryId))
            {
                return;
            }
        }

        RunCommand(forge => forge.ReceiveIron(delivery.Quantity));
    }

    // ForgeAlarms entries look like "<time>: CRITICAL: ...", "<time>: WARNING: ..."
    // or "<time>: CLEARED: ...". The tag becomes the alarm's severity on the bus,
    // so the dashboard and SQLite show warnings and clears, not only criticals.
    internal static string SeverityOf(string alarm)
    {
        if (alarm.Contains(": CLEARED:", StringComparison.Ordinal))
        {
            return "Cleared";
        }

        if (alarm.Contains(": WARNING:", StringComparison.Ordinal))
        {
            return DeviceStatus.Warning.ToString();
        }

        return DeviceStatus.Critical.ToString();
    }
}
