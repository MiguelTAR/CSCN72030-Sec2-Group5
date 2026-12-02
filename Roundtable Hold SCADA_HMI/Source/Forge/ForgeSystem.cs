using System.Globalization;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

internal sealed class ForgeSystem : IDeviceModule, IDeviceCommandTarget, IDisposable
{
    private readonly IMessageBus _messageBus;
    private readonly object _sync = new();
    private readonly IDisposable _deliverySubscription;
    private readonly HashSet<Guid> _processedDeliveries = new();
    private string[] _csvLines = Array.Empty<string>();
    private int _currentRow = 1;
    private bool _isMonitoring;
    private bool _manualMode;
    private bool _hasValidData;
    private int _ironInventory;
    private string _ironInventoryStatus = "Normal";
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
    public int IronInventory
    {
        get
        {
            lock (_sync)
            {
                return _ironInventory;
            }
        }
    }

    public int IronWeightKg
    {
        get
        {
            lock (_sync)
            {
                return _ironInventory * Config.IronWeightPerUnitKg;
            }
        }
    }

    public ForgeConfiguration Config { get; } = new();
    public ForgeAlarms Alarms { get; } = new();

    private string _temperatureStatus = "Normal";
    private string _fuelLevelStatus = "Normal";
    private string _equipmentHealthStatus = "Normal";

    public ForgeSystem(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
        _ironInventory = Config.InitialIronInventory;
        _deliverySubscription =
            _messageBus.Subscribe<InventoryDeliveryCompletedMessage>(HandleInventoryDelivery);
    }

    public void Initialize()
    {
        StopMonitoring();
        lock (_sync)
        {
            _manualMode = false;
            _hasValidData = false;
            _csvLines = Array.Empty<string>();
            _currentRow = 1;
            _dataError = "Forge CSV is unavailable";
            _ironInventory = Config.InitialIronInventory;
            _ironInventoryStatus = "Normal";
            _processedDeliveries.Clear();
            TargetTemperature = null;
            ProductionStatus = "stopped";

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
        }

        PublishTelemetry();
    }

    public void StartMonitoring()
    {
        StopMonitoring();
        lock (_sync)
        {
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
    }

    public void StopMonitoring()
    {
        lock (_sync)
        {
            _isMonitoring = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    public DeviceTelemetry GetTelemetry()
    {
        lock (_sync)
        {
            string target = TargetTemperature.HasValue
                ? $" (Target: {TargetTemperature.Value}C)"
                : string.Empty;
            string summary = string.IsNullOrEmpty(_dataError)
                ? $"Temperature: {Temperature}C{target} | Fuel Level: {FuelLevel}% | " +
                  $"Equipment Health: {EquipmentHealth}% | " +
                  $"Production Status: {FormatProductionStatus(ProductionStatus)}"
                : $"{_dataError} | Temperature: {Temperature}C{target} | " +
                  $"Fuel Level: {FuelLevel}% | Equipment Health: {EquipmentHealth}% | " +
                  $"Production Status: {FormatProductionStatus(ProductionStatus)}";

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
                            "Target temperature",
                            TargetTemperature?.ToString() ?? "Not set",
                            "C",
                            null,
                            Status),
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
                            FormatProductionStatus(ProductionStatus),
                            string.Empty,
                            null,
                            Status),
                        new(
                            "Iron inventory",
                            _ironInventory.ToString(),
                            "units",
                            null,
                            _ironInventory < Config.IronLowStockThreshold
                                ? DeviceStatus.Warning
                                : Status),
                        new(
                            "Iron weight",
                            (_ironInventory * Config.IronWeightPerUnitKg).ToString(),
                            "kg",
                            null,
                            Status),
                        new(
                            "Inventory status",
                            _ironInventoryStatus == "Warning" ? "LOW STOCK" : "Normal",
                            string.Empty,
                            null,
                            Status == DeviceStatus.Offline
                                ? DeviceStatus.Offline
                                : _ironInventoryStatus == "Warning"
                                    ? DeviceStatus.Warning
                                    : DeviceStatus.Normal)
                    }
                    : Array.Empty<TelemetryMetric>(),
                Timestamp = DateTime.Now
            };
        }
    }

    private static DeviceStatus ToDeviceStatus(string status) =>
        status switch
        {
            "Critical" => DeviceStatus.Critical,
            "Warning" => DeviceStatus.Warning,
            _ => DeviceStatus.Normal
        };

    private static string FormatProductionStatus(string status) =>
        status switch
        {
            "active" => "Running",
            "stopped" => "Stopped",
            "paused" => "Paused",
            "completed" => "Completed",
            "emergency_stopped" => "Emergency stopped",
            _ => status.Replace('_', ' ')
        };

    public void ReadNextRow()
    {
        lock (_sync)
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

            if (ProductionStatus == "active" && _ironInventory > 0)
            {
                _ironInventory--;
            }

            CheckStatus();
        }

        PublishTelemetry();
    }

    public void CheckStatus()
    {
        lock (_sync)
        {
            string previousTemperatureStatus = _temperatureStatus;
            string previousFuelLevelStatus = _fuelLevelStatus;
            string previousEquipmentHealthStatus = _equipmentHealthStatus;
            string previousInventoryStatus = _ironInventoryStatus;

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
            _ironInventoryStatus = _ironInventory < Config.IronLowStockThreshold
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
            PublishThresholdAlarm(
                "Iron Inventory",
                previousInventoryStatus,
                _ironInventoryStatus,
                $"{_ironInventory} units");

            if (_temperatureStatus == "Critical" ||
                _fuelLevelStatus == "Critical" ||
                _equipmentHealthStatus == "Critical")
            {
                Status = DeviceStatus.Critical;
            }
            else if (_temperatureStatus == "Warning" ||
                     _fuelLevelStatus == "Warning" ||
                     _equipmentHealthStatus == "Warning" ||
                     _ironInventoryStatus == "Warning")
            {
                Status = DeviceStatus.Warning;
            }
            else
            {
                Status = DeviceStatus.Normal;
            }
        }
    }

    public CommandResultMessage HandleCommand(DeviceCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);

        string result;
        bool publishTelemetry = false;
        lock (_sync)
        {
            if (command.CommandName == "Set Target Temperature")
            {
                if (!int.TryParse(
                        command.Parameter,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int requestedTarget) ||
                    requestedTarget is < 0 or > 1000)
                {
                    return CreateCommandResult(
                        command,
                        false,
                        "Invalid target temperature. Enter a whole number from 0 to 1000 C.");
                }

                if (!_hasValidData)
                {
                    return CreateCommandResult(command, false, "Failure: Forge is offline.");
                }

                TargetTemperature = requestedTarget;
                result = $"Target temperature set to {requestedTarget} C.";
                publishTelemetry = true;
            }
            else if (command.CommandName is "Increase Temperature" or "Decrease Temperature")
            {
                if (!_hasValidData)
                {
                    return CreateCommandResult(command, false, "Failure: Forge is offline.");
                }

                int currentTarget = TargetTemperature ?? Temperature;
                int adjustment = command.CommandName == "Increase Temperature" ? 10 : -10;
                int requestedTarget = currentTarget + adjustment;
                if (requestedTarget is < 0 or > 1000)
                {
                    return CreateCommandResult(
                        command,
                        false,
                        "Target temperature must remain between 0 and 1000 C.");
                }

                TargetTemperature = requestedTarget;
                result = $"Target temperature changed to {requestedTarget} C.";
                publishTelemetry = true;
            }
            else if (command.CommandName is "Start Production" or "Stop Production")
            {
                if (!_hasValidData)
                {
                    return CreateCommandResult(command, false, "Failure: Forge is offline.");
                }

                _manualMode = true;
                ProductionStatus = command.CommandName == "Start Production"
                    ? "active"
                    : "stopped";
                result = $"Production is now {FormatProductionStatus(ProductionStatus)}.";
                publishTelemetry = true;
            }
            else
            {
                return CreateCommandResult(
                    command,
                    false,
                    $"Failure: Unknown Forge command '{command.CommandName}'.");
            }

            if (publishTelemetry)
            {
                CheckStatus();
            }
        }

        if (publishTelemetry)
        {
            PublishTelemetry();
        }

        return CreateCommandResult(command, true, result);
    }

    private void HandleInventoryDelivery(InventoryDeliveryCompletedMessage delivery)
    {
        if (delivery.SourceDeviceId != "HALL-001" ||
            delivery.DeliveryId == Guid.Empty ||
            delivery.Quantity <= 0)
        {
            return;
        }

        lock (_sync)
        {
            string previousInventoryStatus = _ironInventoryStatus;
            if (!_processedDeliveries.Add(delivery.DeliveryId))
            {
                return;
            }

            _ironInventory = checked(_ironInventory + delivery.Quantity);
            _ironInventoryStatus = _ironInventory < Config.IronLowStockThreshold
                ? "Warning"
                : "Normal";
            PublishThresholdAlarm(
                "Iron Inventory",
                previousInventoryStatus,
                _ironInventoryStatus,
                $"{_ironInventory} units");
            CheckStatus();
        }

        PublishTelemetry();
    }

    public void Dispose()
    {
        StopMonitoring();
        _deliverySubscription.Dispose();
    }

    private static CommandResultMessage CreateCommandResult(
        DeviceCommandMessage command,
        bool success,
        string result) =>
        new()
        {
            DeviceId = command.TargetDeviceId,
            CommandName = command.CommandName,
            Success = success,
            ResultMessage = result,
            Timestamp = DateTime.Now
        };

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
