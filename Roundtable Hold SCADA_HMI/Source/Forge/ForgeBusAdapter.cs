using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

// TEST ADAPTER (forge-original-test branch only).
// Runs the original forge-system ForgeSystem code unchanged and connects it
// to master's message bus, so it can be tested inside the current dashboard.
// The adapter only does three things the original code did not do itself:
//   1. drives ReadNextRow() on a 3-second timer,
//   2. publishes each reading as a TelemetryUpdatedMessage,
//   3. publishes any new entries in ForgeAlarms as AlarmRaisedMessage
//      (Critical, Warning, or Cleared when a reading returns to normal).
// It also turns DeviceCommandMessages into the ForgeCommands, including the
// limit commands (SetTemperatureLimits / SetFuelLimits / SetHealthLimits).
internal sealed class ForgeBusAdapter : IDeviceModule
{
    private readonly IMessageBus _messageBus;
    private readonly ForgeSystem _forge = new();
    private readonly object _sync = new();
    private System.Threading.Timer? _timer;
    private int _alarmsPublished;

    public ForgeBusAdapter(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));

        // Commands arrive from the HMI through the bus (SRS FR-09).
        _messageBus.Subscribe<DeviceCommandMessage>(HandleCommand);
    }

    // Translates a DeviceCommandMessage into one of the original
    // ForgeCommands and replies with a CommandResultMessage.
    private void HandleCommand(DeviceCommandMessage command)
    {
        if (command.TargetDeviceId != DeviceId)
        {
            return;
        }

        string result = command.CommandName switch
        {
            "Start" => RunCommand(forge => forge.StartProduction()),
            "Pause" => RunCommand(forge => forge.PauseProduction()),
            "Stop" => RunCommand(forge => forge.StopProduction()),
            "EmergencyShutdown" => RunCommand(forge => forge.EmergencyShutdown()),
            "ResetEmergency" => RunCommand(forge => forge.ResetEmergency()),
            "SetTarget" when int.TryParse(command.Parameter, out int target)
                => RunCommand(forge => forge.AdjustTemperature(target)),
            "SetTarget" => "Invalid temperature: enter a whole number.",

            // Limit commands carry "warning,critical", for example "800,850".
            "SetTemperatureLimits" when TryParseLimits(command.Parameter, out int warning, out int critical)
                => RunCommand(forge => forge.ChangeTemperatureLimits(warning, critical)),
            "SetFuelLimits" when TryParseLimits(command.Parameter, out int warning, out int critical)
                => RunCommand(forge => forge.ChangeFuelLimits(warning, critical)),
            "SetHealthLimits" when TryParseLimits(command.Parameter, out int warning, out int critical)
                => RunCommand(forge => forge.ChangeHealthLimits(warning, critical)),
            "SetTemperatureLimits" or "SetFuelLimits" or "SetHealthLimits"
                => "Invalid limits: enter two whole numbers as warning,critical.",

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

        _messageBus.Publish(new CommandResultMessage
        {
            DeviceId = DeviceId,
            CommandName = command.CommandName,
            Success = success,
            ResultMessage = result,
            Timestamp = DateTime.Now
        });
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

        lock (_sync)
        {
            telemetry = BuildTelemetry();
            List<string> alarms = _forge.Alarms.Alarm_list;
            newAlarms = alarms.Skip(_alarmsPublished).ToArray();
            _alarmsPublished = alarms.Count;
        }

        _messageBus.Publish(new TelemetryUpdatedMessage(telemetry));

        foreach (string alarm in newAlarms)
        {
            _messageBus.Publish(new AlarmRaisedMessage
            {
                DeviceId = telemetry.DeviceId,
                DeviceName = telemetry.DeviceName,
                Severity = SeverityOf(alarm),
                Description = alarm,
                Timestamp = DateTime.Now
            });
        }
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
