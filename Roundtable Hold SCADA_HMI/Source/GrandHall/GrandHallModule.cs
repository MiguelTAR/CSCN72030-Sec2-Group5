using System.Globalization;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.GrandHall;

public sealed class GrandHallModule : IDeviceModule, IDeviceCommandTarget
{
    private readonly IMessageBus _messageBus;
    private readonly object _sync = new();
    private readonly RoomControlState _roomControls = new();
    private string[] _records = Array.Empty<string>();
    private int _index = 1;
    private System.Threading.Timer? _timer;
    private int _occupancy;
    private int _smokeLevelPpm;
    private string _threat = "Low";
    private string _connection = "Offline";
    private bool _emergency;
    private string? _threatOverride;
    private bool? _emergencyOverride;
    private string _summary = "Waiting for data";
    private DeviceStatus _lastPublishedAlarmStatus = DeviceStatus.Normal;
    private bool _hasValidData;

    public string DeviceId => "HALL-001";
    public string DeviceName => "Grand Hall";

    public DeviceStatus Status { get; private set; } = DeviceStatus.Offline;

    public GrandHallModule(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
    }

    public void Initialize()
    {
        _hasValidData = false;
        _smokeLevelPpm = 0;
        _smokeAlarmActive = false;
        _lastPublishedAlarmStatus = DeviceStatus.Normal;
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "Source",
            "GrandHall",
            "GrandHallData.csv");

        try
        {
            if (File.Exists(path))
            {
                _records = File.ReadAllLines(path);
                _index = 1;
                _summary = _records.Length > 1
                    ? "Waiting for data"
                    : "CSV file contains no data rows";
                Status = DeviceStatus.Offline;
            }
            else
            {
                _summary = "CSV file not found";
                Status = DeviceStatus.Offline;
            }
        }
        catch (IOException ex)
        {
            _records = Array.Empty<string>();
            _summary = $"Cannot read CSV file: {ex.Message}";
            Status = DeviceStatus.Offline;
        }
        catch (UnauthorizedAccessException ex)
        {
            _records = Array.Empty<string>();
            _summary = $"Cannot read CSV file: {ex.Message}";
            Status = DeviceStatus.Offline;
        }

        PublishTelemetry();
    }

    public void StartMonitoring()
    {
        StopMonitoring();

        if (_records.Length > 1)
        {
            _timer = new System.Threading.Timer(
                ReadData,
                null,
                TimeSpan.Zero,
                TimeSpan.FromSeconds(3));
        }
    }

    public void StopMonitoring()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void ReadData(object? state)
    {
        AlarmRaisedMessage? smokeAlarm = null;
        AlarmClearedMessage? smokeCleared = null;
        lock (_sync)
        {
            if (_records.Length <= 1)
            {
                return;
            }

            if (_index >= _records.Length)
            {
                _index = 1;
            }

            string[] data = _records[_index].Split(',');
            _index++;

            if (data.Length is not (6 or 7) ||
                !int.TryParse(data[0], out int occupancy) ||
                !int.TryParse(data[3], out int lighting) ||
                !bool.TryParse(data[4], out bool emergency) ||
                (data.Length == 7 &&
                    (!int.TryParse(data[6], out int parsedSmokeLevel) ||
                     parsedSmokeLevel is < 0 or > 1000)) ||
                occupancy < 0 ||
                lighting is < 0 or > 100 ||
                data[1].Trim() is not
                    ("Open" or "Closed" or "Unlocked" or "Locked" or "ForcedOpen") ||
                data[2].Trim() is not ("Low" or "Medium" or "High") ||
                data[5].Trim() is not ("Online" or "Offline"))
            {
                _connection = "Offline";
                Status = DeviceStatus.Offline;
                _summary = "Invalid CSV data";
            }
            else
            {
                int smokeLevel = data.Length == 7
                    ? int.Parse(data[6], CultureInfo.InvariantCulture)
                    : 0;
                _occupancy = occupancy;
                _smokeLevelPpm = smokeLevel;
                _hasValidData = true;
                _roomControls.UpdateFromSensors(data[1].Trim(), lighting > 0);
                _threat = _threatOverride ?? data[2].Trim();
                _emergency = emergency || (_emergencyOverride ?? false);
                _connection = data[5].Trim();

                UpdateStatus();
                if (_smokeLevelPpm > SmokeThresholds.WarningPpm && !_smokeAlarmActive)
                {
                    _smokeAlarmActive = true;
                    smokeAlarm = new AlarmRaisedMessage
                    {
                        AlarmId = $"{DeviceId}:status",
                        DeviceId = DeviceId,
                        DeviceName = DeviceName,
                        Severity = _smokeLevelPpm >= SmokeThresholds.CriticalPpm
                            ? "Critical"
                            : "Warning",
                        Description = $"Smoke level exceeded threshold: {_smokeLevelPpm} ppm.",
                        Timestamp = DateTime.Now
                    };
                }
                else if (_smokeLevelPpm <= SmokeThresholds.WarningPpm && _smokeAlarmActive)
                {
                    _smokeAlarmActive = false;
                    smokeCleared = new AlarmClearedMessage(
                        DeviceId,
                        DeviceName,
                        "Smoke threshold",
                        $"Smoke level returned to normal: {_smokeLevelPpm} ppm.",
                        DateTime.Now,
                        $"{DeviceId}:status");
                }
            }
        }

        if (smokeCleared is not null)
        {
            _messageBus.Publish(smokeCleared);
        }

        PublishTelemetry(smokeAlarm);
    }

    private void UpdateStatus()
    {
        if (_connection == "Offline")
        {
            Status = DeviceStatus.Offline;
        }
        else if (_emergency ||
                 _threat == "High" ||
                 _roomControls.DoorForcedOpen ||
                 _smokeLevelPpm >= SmokeThresholds.CriticalPpm)
        {
            Status = DeviceStatus.Critical;
        }
        else if (_threat == "Medium" ||
                 _occupancy > 20 ||
                 _smokeLevelPpm > SmokeThresholds.WarningPpm)
        {
            Status = DeviceStatus.Warning;
        }
        else
        {
            Status = DeviceStatus.Normal;
        }

        _summary =
            $"Occupancy: {_occupancy}, " +
            $"Door: {_roomControls.DoorState}, " +
            $"Threat: {_threat}, " +
            $"Lighting: {(_roomControls.LightingOn ? "On" : "Off")}, " +
            $"Smoke: {_smokeLevelPpm} ppm, " +
            $"Emergency: {_emergency}, " +
            $"Connection: {_connection}";
    }

    public string GetAlarm()
    {
        lock (_sync)
        {
            return Status switch
            {
                DeviceStatus.Critical => "CRITICAL: Security or emergency alarm",
                DeviceStatus.Warning => "WARNING: Abnormal Grand Hall condition",
                DeviceStatus.Offline => "OFFLINE: Grand Hall unavailable",
                _ => "No active alarms"
            };
        }
    }

    public string ExecuteCommand(string command)
    {
        bool resetControls = false;
        string result;

        lock (_sync)
        {
            if (Status == DeviceStatus.Offline)
            {
                return "Failure: Grand Hall is offline.";
            }
            if (Status == DeviceStatus.Critical &&
    (command == "Open Door" || command == "Lights Off"))
{
    return "Failure: Command blocked during critical conditions.";
}
            if (_roomControls.TryExecuteCommand(command, out result))
            {
                UpdateStatus();
            }
            else
            {
                switch (command)
                {
                    case "Activate Alert":
                        _threatOverride = _threat = "High";
                        break;
                    case "Activate Emergency":
                        _emergencyOverride = _emergency = true;
                        break;
                    case "Reset Controls":
                        _roomControls.ResetSensorOverrides();
                        _threatOverride = null;
                        _emergencyOverride = null;
                        resetControls = true;
                        break;
                    default:
                        return "Failure: Unknown command.";
                }
            }

            if (resetControls)
            {
                result = "Success: Simulation controls reset.";
            }
            else
            {
                UpdateStatus();
                result = "Success: " + command + " executed.";
            }
        }

        if (resetControls)
        {
            ReadData(null);
        }
        else
        {
            PublishTelemetry();
        }

        return result;
    }

    public CommandResultMessage HandleCommand(DeviceCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);

        string result = ExecuteCommand(command.CommandName);
        return new CommandResultMessage
        {
            DeviceId = DeviceId,
            CommandName = command.CommandName,
            Success = result.StartsWith("Success:", StringComparison.Ordinal),
            ResultMessage = result,
            Timestamp = DateTime.Now
        };
    }

    public DeviceTelemetry GetTelemetry()
    {
        lock (_sync)
        {
            return new DeviceTelemetry
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Status = Status,
                Summary = _summary,
                Metrics = _hasValidData
                    ? new TelemetryMetric[]
                    {
                        new(
                            "Occupancy",
                            _occupancy.ToString(),
                            "people",
                            Math.Clamp(_occupancy / 30m * 100m, 0m, 100m),
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _occupancy > 20 ? DeviceStatus.Warning : DeviceStatus.Normal),
                        new(
                            "Threat level",
                            _threat,
                            string.Empty,
                            null,
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _threat switch
                                {
                                    "High" => DeviceStatus.Critical,
                                    "Medium" => DeviceStatus.Warning,
                                    _ => DeviceStatus.Normal
                                }),
                        new(
                            "Smoke level",
                            _smokeLevelPpm.ToString(),
                            "ppm",
                            Math.Clamp(_smokeLevelPpm / 200m * 100m, 0m, 100m),
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _smokeLevelPpm >= SmokeThresholds.CriticalPpm
                                    ? DeviceStatus.Critical
                                    : _smokeLevelPpm > SmokeThresholds.WarningPpm
                                        ? DeviceStatus.Warning
                                        : DeviceStatus.Normal),
                        new(
                            "Emergency",
                            _emergency ? "Active" : "Clear",
                            string.Empty,
                            null,
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _emergency ? DeviceStatus.Critical : DeviceStatus.Normal),
                        new(
                            "Connection",
                            _connection,
                            string.Empty,
                            null,
                            _connection == "Online" ? DeviceStatus.Normal : DeviceStatus.Offline)
                    }
                    .Concat(_roomControls.CreateMetrics(Status))
                    .ToArray()
                    : Array.Empty<TelemetryMetric>(),
                Timestamp = DateTime.Now
            };
        }
    }

    private void PublishTelemetry(AlarmRaisedMessage? explicitAlarm = null)
    {
        DeviceTelemetry telemetry = GetTelemetry();
        _messageBus.Publish(new TelemetryUpdatedMessage(telemetry));

        bool publishAlarm = false;
        lock (_sync)
        {
            if (telemetry.Status is DeviceStatus.Warning or DeviceStatus.Critical)
            {
                publishAlarm =
                    telemetry.Status != _lastPublishedAlarmStatus &&
                    explicitAlarm?.Severity != telemetry.Status.ToString();
                _lastPublishedAlarmStatus = telemetry.Status;
            }
            else
            {
                _lastPublishedAlarmStatus = DeviceStatus.Normal;
            }
        }

        if (explicitAlarm is not null)
        {
            _messageBus.Publish(explicitAlarm);
        }

        if (publishAlarm)
        {
            _messageBus.Publish(new AlarmRaisedMessage
            {
                AlarmId = $"{DeviceId}:status",
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Severity = telemetry.Status.ToString(),
                Description = telemetry.Summary,
                Timestamp = telemetry.Timestamp
            });
        }
    }

    private bool _smokeAlarmActive;
}
