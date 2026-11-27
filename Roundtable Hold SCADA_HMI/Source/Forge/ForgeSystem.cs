using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

internal sealed class ForgeSystem : IDeviceModule
{
    private readonly IMessageBus _messageBus;
    private string[] _csvLines = Array.Empty<string>();
    private int _currentRow = 1;
    private bool _isMonitoring;
    private bool _manualMode;
    private bool _hasValidData;
    private System.Threading.Timer? _timer;
    private string _dataError = "Waiting for data";

    public string DeviceId => "FORGE-001";
    public string DeviceName => "Forge";
    public DeviceStatus Status { get; private set; } = DeviceStatus.Offline;

    public int Temperature { get; private set; }
    public int? TargetTemperature { get; private set; }
    public int FuelLevel { get; private set; }
    public int EquipmentHealth { get; private set; }
    public string ProductionStatus { get; private set; } = "stopped";

    public ForgeConfiguration Config { get; } = new();
    public ForgeAlarms Alarms { get; } = new();

    private string _temperatureStatus = "Normal";
    private string _fuelLevelStatus = "Normal";
    private string _equipmentHealthStatus = "Normal";

    public ForgeSystem(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
    }

    public void Initialize()
    {
        StopMonitoring();
        _manualMode = false;
        _hasValidData = false;
        _csvLines = Array.Empty<string>();
        _currentRow = 1;
        _dataError = "Forge CSV is unavailable";

        string path = Path.Combine(
            AppContext.BaseDirectory,
            "Source",
            "Forge",
            "ForgeData.csv");

        try
        {
            if (File.Exists(path))
            {
                string[] lines = File.ReadAllLines(path);
                if (lines.Length > 1)
                {
                    _csvLines = lines;
                    _dataError = string.Empty;
                }
                else
                {
                    _dataError = "Forge CSV contains no data rows";
                }
            }
        }
        catch (IOException ex)
        {
            _dataError = $"Cannot read Forge CSV: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            _dataError = $"Cannot read Forge CSV: {ex.Message}";
        }

        Status = DeviceStatus.Offline;
        PublishTelemetry();
    }

    public void StartMonitoring()
    {
        StopMonitoring();
        _isMonitoring = true;

        if (_csvLines.Length > 1)
        {
            _timer = new System.Threading.Timer(
                _ => ReadNextRow(),
                null,
                TimeSpan.Zero,
                TimeSpan.FromSeconds(3));
        }
    }

    public void StopMonitoring()
    {
        _isMonitoring = false;
        _timer?.Dispose();
        _timer = null;
    }

    public DeviceTelemetry GetTelemetry()
    {
        string target = TargetTemperature.HasValue
            ? $" (Target: {TargetTemperature.Value}C)"
            : string.Empty;
        string summary = string.IsNullOrEmpty(_dataError)
            ? $"Temperature: {Temperature}C{target} | Fuel Level: {FuelLevel}% | " +
              $"Equipment Health: {EquipmentHealth}% | Production Status: {ProductionStatus}"
            : $"{_dataError} | Temperature: {Temperature}C{target} | " +
              $"Fuel Level: {FuelLevel}% | Equipment Health: {EquipmentHealth}% | " +
              $"Production Status: {ProductionStatus}";

        return new DeviceTelemetry
        {
            DeviceId = DeviceId,
            DeviceName = DeviceName,
            Status = Status,
            Summary = summary,
            Metrics = _hasValidData
                ? new TelemetryMetric[]
                {
                    new(
                        "Temperature",
                        Temperature.ToString(),
                        "C",
                        Math.Clamp(Temperature / 10m, 0m, 100m),
                        Status == DeviceStatus.Offline ? DeviceStatus.Offline : ToDeviceStatus(_temperatureStatus)),
                    new(
                        "Fuel level",
                        FuelLevel.ToString(),
                        "%",
                        FuelLevel,
                        Status == DeviceStatus.Offline ? DeviceStatus.Offline : ToDeviceStatus(_fuelLevelStatus)),
                    new(
                        "Equipment health",
                        EquipmentHealth.ToString(),
                        "%",
                        EquipmentHealth,
                        Status == DeviceStatus.Offline ? DeviceStatus.Offline : ToDeviceStatus(_equipmentHealthStatus)),
                    new(
                        "Production",
                        ProductionStatus.Replace('_', ' '),
                        string.Empty,
                        null,
                        Status)
                }
                : Array.Empty<TelemetryMetric>(),
            Timestamp = DateTime.Now
        };
    }

    private static DeviceStatus ToDeviceStatus(string status) =>
        status switch
        {
            "Critical" => DeviceStatus.Critical,
            "Warning" => DeviceStatus.Warning,
            _ => DeviceStatus.Normal
        };

    public void ReadNextRow()
    {
        if (!_isMonitoring)
        {
            return;
        }

        if (_csvLines.Length <= 1)
        {
            Status = DeviceStatus.Offline;
            PublishTelemetry();
            return;
        }

        if (_currentRow >= _csvLines.Length)
        {
            _currentRow = 1;
        }

        string[] values = _csvLines[_currentRow].Split(',');
        _currentRow++;

        if (values.Length < 4 ||
            !int.TryParse(values[0], out int temperature) ||
            !int.TryParse(values[1], out int fuelLevel) ||
            !int.TryParse(values[2], out int equipmentHealth) ||
            fuelLevel is < 0 or > 100 ||
            equipmentHealth is < 0 or > 100 ||
            values[3].Trim() is not
                ("stopped" or "active" or "paused" or "completed" or "emergency_stopped"))
        {
            _dataError = "Invalid Forge CSV row";
            Status = DeviceStatus.Offline;
            PublishTelemetry();
            return;
        }

        _dataError = string.Empty;
        _hasValidData = true;
        Temperature = temperature;
        FuelLevel = fuelLevel;
        EquipmentHealth = equipmentHealth;
        if (!_manualMode)
        {
            ProductionStatus = values[3].Trim();
            if (ProductionStatus == "emergency_stopped")
            {
                _manualMode = true;
            }
        }

        CheckStatus();
        PublishTelemetry();
    }

    public void CheckStatus()
    {
        string previousTemperatureStatus = _temperatureStatus;
        string previousFuelLevelStatus = _fuelLevelStatus;
        string previousEquipmentHealthStatus = _equipmentHealthStatus;

        _temperatureStatus = Temperature >= Config.TempCritical
            ? "Critical"
            : Temperature > Config.TempWarning
                ? "Warning"
                : "Normal";

        _fuelLevelStatus = FuelLevel < Config.FuelCritical
            ? "Critical"
            : FuelLevel <= Config.FuelWarning
                ? "Warning"
                : "Normal";

        _equipmentHealthStatus = EquipmentHealth <= Config.HealthCritical
            ? "Critical"
            : EquipmentHealth <= Config.HealthWarning
                ? "Warning"
                : "Normal";

        PublishThresholdAlarm(
            "Temperature",
            previousTemperatureStatus,
            _temperatureStatus,
            $"{Temperature}C");
        PublishThresholdAlarm(
            "Fuel Level",
            previousFuelLevelStatus,
            _fuelLevelStatus,
            $"{FuelLevel}%");
        PublishThresholdAlarm(
            "Equipment Health",
            previousEquipmentHealthStatus,
            _equipmentHealthStatus,
            $"{EquipmentHealth}%");

        if (_temperatureStatus == "Critical" ||
            _fuelLevelStatus == "Critical" ||
            _equipmentHealthStatus == "Critical")
        {
            Status = DeviceStatus.Critical;
        }
        else if (_temperatureStatus == "Warning" ||
                 _fuelLevelStatus == "Warning" ||
                 _equipmentHealthStatus == "Warning")
        {
            Status = DeviceStatus.Warning;
        }
        else
        {
            Status = DeviceStatus.Normal;
        }
    }

    private void PublishThresholdAlarm(
        string metric,
        string previousStatus,
        string currentStatus,
        string value)
    {
        if (currentStatus == previousStatus ||
            (currentStatus != "Warning" && currentStatus != "Critical"))
        {
            return;
        }

        string description = $"{metric} is {currentStatus}: {value}";
        if (currentStatus == "Critical")
        {
            Alarms.RaiseAlarm($"CRITICAL: {description}");
        }

        _messageBus.Publish(new AlarmRaisedMessage
        {
            DeviceId = DeviceId,
            DeviceName = DeviceName,
            Severity = currentStatus,
            Description = description,
            Timestamp = DateTime.Now
        });
    }

    private void PublishTelemetry()
    {
        _messageBus.Publish(
            new TelemetryUpdatedMessage(GetTelemetry()));
    }
}
