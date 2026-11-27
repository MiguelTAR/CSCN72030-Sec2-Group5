using System.Globalization;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Chamber;

public sealed class ChamberModule : IDeviceModule
{
    private const int PollIntervalSeconds = 3;
    private readonly IMessageBus _messageBus;
    private readonly object _sync = new();
    private string[] _records = Array.Empty<string>();
    private int _nextRecord = 1;
    private System.Threading.Timer? _timer;
    private int _occupancy;
    private decimal _temperature;
    private int _recoveryProgress;
    private string _lifeSupport = "Unknown";
    private string _connection = "Offline";
    private string _dataError = "Waiting for Chamber data";
    private DeviceStatus _status = DeviceStatus.Offline;
    private DeviceStatus _lastAlarmStatus = DeviceStatus.Normal;
    private bool _hasValidData;

    public string DeviceId => "CHAMBER-001";
    public string DeviceName => "Fia's Chamber";

    public DeviceStatus Status
    {
        get
        {
            lock (_sync)
            {
                return _status;
            }
        }
    }

    public ChamberModule(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
    }

    public void Initialize()
    {
        StopMonitoring();
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "Source",
            "Chamber",
            "ChamberData.csv");

        lock (_sync)
        {
            _records = Array.Empty<string>();
            _nextRecord = 1;
            _hasValidData = false;
            _status = DeviceStatus.Offline;
            _dataError = "Chamber CSV is unavailable";

            try
            {
                if (File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    if (lines.Length > 1)
                    {
                        _records = lines;
                        _dataError = "Waiting for Chamber data";
                    }
                    else
                    {
                        _dataError = "Chamber CSV contains no data rows";
                    }
                }
                else
                {
                    _dataError = $"Chamber CSV not found: {path}";
                }
            }
            catch (IOException ex)
            {
                _dataError = $"Cannot read Chamber CSV: {ex.Message}";
            }
            catch (UnauthorizedAccessException ex)
            {
                _dataError = $"Cannot read Chamber CSV: {ex.Message}";
            }
        }

        PublishTelemetry();
    }

    public void StartMonitoring()
    {
        StopMonitoring();
        lock (_sync)
        {
            if (_records.Length <= 1)
            {
                return;
            }
        }

        _timer = new System.Threading.Timer(
            ReadNextRecord,
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(PollIntervalSeconds));
    }

    public void StopMonitoring()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public DeviceTelemetry GetTelemetry()
    {
        lock (_sync)
        {
            IReadOnlyList<TelemetryMetric> metrics = _hasValidData
                ? new TelemetryMetric[]
                {
                    new(
                        "Occupancy",
                        _occupancy == 1 ? "Occupied" : "Vacant",
                        string.Empty,
                        _occupancy * 100m,
                        DeviceStatus.Normal),
                    new(
                        "Temperature",
                        _temperature.ToString("0.#", CultureInfo.InvariantCulture),
                        "C",
                        Math.Clamp(_temperature * 4m, 0m, 100m),
                        GetTemperatureStatus(_temperature)),
                    new(
                        "Recovery progress",
                        _recoveryProgress.ToString(CultureInfo.InvariantCulture),
                        "%",
                        _recoveryProgress,
                        DeviceStatus.Normal),
                    new(
                        "Life support",
                        _lifeSupport,
                        string.Empty,
                        null,
                        GetLifeSupportStatus(_lifeSupport)),
                    new(
                        "Connection",
                        _connection,
                        string.Empty,
                        null,
                        _connection == "Online"
                            ? DeviceStatus.Normal
                            : DeviceStatus.Offline),
                    new(
                        "Data source",
                        "CSV simulation",
                        string.Empty,
                        null,
                        DeviceStatus.Normal)
                }
                : Array.Empty<TelemetryMetric>();

            string summary = _hasValidData
                ? $"Occupancy: {(_occupancy == 1 ? "Occupied" : "Vacant")} | " +
                  $"Temperature: {_temperature.ToString("0.#", CultureInfo.InvariantCulture)}C | " +
                  $"Recovery: {_recoveryProgress}% | Life Support: {_lifeSupport} | " +
                  $"Connection: {_connection} | Data Source: CSV simulation"
                : _dataError;

            return new DeviceTelemetry
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Status = _status,
                Summary = summary,
                Metrics = metrics,
                Timestamp = DateTime.Now
            };
        }
    }

    private void ReadNextRecord(object? state)
    {
        lock (_sync)
        {
            if (_records.Length <= 1)
            {
                _status = DeviceStatus.Offline;
                _hasValidData = false;
                _dataError = "Chamber CSV contains no data rows";
            }
            else
            {
                if (_nextRecord >= _records.Length)
                {
                    _nextRecord = 1;
                }

                string[] values = _records[_nextRecord].Split(',');
                _nextRecord++;

                if (!TryParseRecord(
                        values,
                        out int occupancy,
                        out decimal temperature,
                        out int recoveryProgress,
                        out string? lifeSupport,
                        out string? connection))
                {
                    _status = DeviceStatus.Offline;
                    _hasValidData = false;
                    _dataError = "Invalid Chamber CSV row";
                }
                else
                {
                    _occupancy = occupancy;
                    _temperature = temperature;
                    _recoveryProgress = recoveryProgress;
                    _lifeSupport = lifeSupport!;
                    _connection = connection!;
                    _hasValidData = true;
                    _dataError = string.Empty;
                    _status = _connection == "Offline"
                        ? DeviceStatus.Offline
                        : GetOverallStatus();
                }
            }
        }

        PublishTelemetry();
    }

    private static bool TryParseRecord(
        string[] values,
        out int occupancy,
        out decimal temperature,
        out int recoveryProgress,
        out string? lifeSupport,
        out string? connection)
    {
        occupancy = 0;
        temperature = 0;
        recoveryProgress = 0;
        lifeSupport = null;
        connection = null;

        if (values.Length != 5 ||
            !int.TryParse(values[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out occupancy) ||
            occupancy is < 0 or > 1 ||
            !decimal.TryParse(values[1].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out temperature) ||
            temperature is < 0 or > 50 ||
            !int.TryParse(values[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out recoveryProgress) ||
            recoveryProgress is < 0 or > 100)
        {
            return false;
        }

        lifeSupport = values[3].Trim();
        connection = values[4].Trim();
        return lifeSupport is "Stable" or "Degraded" or "Failed" &&
               connection is "Online" or "Offline";
    }

    private DeviceStatus GetOverallStatus()
    {
        DeviceStatus temperatureStatus = GetTemperatureStatus(_temperature);
        DeviceStatus lifeSupportStatus = GetLifeSupportStatus(_lifeSupport);
        if (temperatureStatus == DeviceStatus.Critical ||
            lifeSupportStatus == DeviceStatus.Critical)
        {
            return DeviceStatus.Critical;
        }

        if (temperatureStatus == DeviceStatus.Warning ||
            lifeSupportStatus == DeviceStatus.Warning)
        {
            return DeviceStatus.Warning;
        }

        return DeviceStatus.Normal;
    }

    private static DeviceStatus GetTemperatureStatus(decimal temperature) =>
        temperature is < 15 or > 30
            ? DeviceStatus.Critical
            : temperature is < 18 or > 26
                ? DeviceStatus.Warning
                : DeviceStatus.Normal;

    private static DeviceStatus GetLifeSupportStatus(string lifeSupport) =>
        lifeSupport switch
        {
            "Failed" => DeviceStatus.Critical,
            "Degraded" => DeviceStatus.Warning,
            _ => DeviceStatus.Normal
        };

    private void PublishTelemetry()
    {
        DeviceTelemetry telemetry = GetTelemetry();
        _messageBus.Publish(new TelemetryUpdatedMessage(telemetry));

        bool publishAlarm;
        lock (_sync)
        {
            publishAlarm = telemetry.Status is DeviceStatus.Warning or DeviceStatus.Critical &&
                           telemetry.Status != _lastAlarmStatus;
            _lastAlarmStatus = telemetry.Status is DeviceStatus.Warning or DeviceStatus.Critical
                ? telemetry.Status
                : DeviceStatus.Normal;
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
