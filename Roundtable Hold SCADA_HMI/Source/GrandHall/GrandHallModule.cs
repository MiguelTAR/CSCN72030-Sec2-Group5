using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.GrandHall;

public sealed class GrandHallModule : IDeviceModule
{
    private readonly IMessageBus _messageBus;
    private readonly object _sync = new();
    private string[] _records = Array.Empty<string>();
    private int _index = 1;
    private System.Threading.Timer? _timer;
    private int _occupancy;
    private int _lighting;
    private string _door = "Closed";
    private string _threat = "Low";
    private string _connection = "Offline";
    private bool _emergency;
    private string? _doorOverride;
    private int? _lightingOverride;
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

            if (data.Length != 6 ||
                !int.TryParse(data[0], out int occupancy) ||
                !int.TryParse(data[3], out int lighting) ||
                !bool.TryParse(data[4], out bool emergency) ||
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
                _occupancy = occupancy;
                _hasValidData = true;
                _door = _doorOverride ?? data[1].Trim();
                _threat = _threatOverride ?? data[2].Trim();
                _lighting = _lightingOverride ?? lighting;
                _emergency = emergency || (_emergencyOverride ?? false);
                _connection = data[5].Trim();

                UpdateStatus();
            }
        }

        PublishTelemetry();
    }

    private void UpdateStatus()
    {
        if (_connection == "Offline")
        {
            Status = DeviceStatus.Offline;
        }
        else if (_emergency || _threat == "High" || _door == "ForcedOpen")
        {
            Status = DeviceStatus.Critical;
        }
        else if (_threat == "Medium" || _occupancy > 20 || _lighting < 40)
        {
            Status = DeviceStatus.Warning;
        }
        else
        {
            Status = DeviceStatus.Normal;
        }

        _summary =
            $"Occupancy: {_occupancy}, " +
            $"Door: {_door}, " +
            $"Threat: {_threat}, " +
            $"Lighting: {_lighting}%, " +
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

            switch (command)
            {
                case "Open Door":
                    _doorOverride = _door = "Open";
                    break;
                case "Close Door":
                    _doorOverride = _door = "Closed";
                    break;
                case "Lights On":
                    _lightingOverride = _lighting = 100;
                    break;
                case "Lights Off":
                    _lightingOverride = _lighting = 0;
                    break;
                case "Activate Alert":
                    _threatOverride = _threat = "High";
                    break;
                case "Activate Emergency":
                    _emergencyOverride = _emergency = true;
                    break;
                case "Reset Controls":
                    _doorOverride = null;
                    _lightingOverride = null;
                    _threatOverride = null;
                    _emergencyOverride = null;
                    resetControls = true;
                    break;
                default:
                    return "Failure: Unknown command.";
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
                            "Doors",
                            _door,
                            string.Empty,
                            null,
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _door == "ForcedOpen" ? DeviceStatus.Critical : DeviceStatus.Normal),
                        new(
                            "Lighting",
                            _lighting.ToString(),
                            "%",
                            _lighting,
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _lighting < 40 ? DeviceStatus.Warning : DeviceStatus.Normal),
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
                    : Array.Empty<TelemetryMetric>(),
                Timestamp = DateTime.Now
            };
        }
    }

    private void PublishTelemetry()
    {
        DeviceTelemetry telemetry = GetTelemetry();
        _messageBus.Publish(new TelemetryUpdatedMessage(telemetry));

        bool publishAlarm = false;
        lock (_sync)
        {
            if (telemetry.Status is DeviceStatus.Warning or DeviceStatus.Critical)
            {
                publishAlarm = telemetry.Status != _lastPublishedAlarmStatus;
                _lastPublishedAlarmStatus = telemetry.Status;
            }
            else
            {
                _lastPublishedAlarmStatus = DeviceStatus.Normal;
            }
        }

        if (publishAlarm)
        {
            _messageBus.Publish(new AlarmRaisedMessage
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Severity = telemetry.Status.ToString(),
                Description = telemetry.Summary,
                Timestamp = telemetry.Timestamp
            });
        }
    }
}
