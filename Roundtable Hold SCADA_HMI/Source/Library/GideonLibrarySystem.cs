using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library;

public sealed class GideonLibrarySystem : IDeviceModule, IDeviceCommandTarget
{
    private readonly IMessageBus _messageBus;
    private readonly LibraryCsvSource _csv;
    private readonly object _sync = new();
    private readonly RoomControlState _roomControls = new();
    private readonly Dictionary<string, LibraryAlarm> _activeAlarms = new(StringComparer.Ordinal);
    private readonly object _alarmSync = new();
    private LibraryState? _state;
    private DateTime? _lastGoodUtc;
    private System.Threading.Timer? _timer;

    public string DeviceId => "LIBRARY-001";
    public string DeviceName => "Gideon's Library";
    public DeviceStatus Status => Current.Status;

    public IReadOnlyList<ILibraryMonitor> Monitors { get; } =
        Array.AsReadOnly<ILibraryMonitor>(
        [
            new ArchiveCapacityMonitor(),
            new RecordCounter(),
            new IntegrityMonitor(),
            new CorruptionDetector(),
            new BackupStatusMonitor(),
            new ResearchStatusMonitor()
        ]);

    public LibrarySnapshot Current { get; private set; } =
        new(
            null,
            true,
            DeviceStatus.Offline,
            Array.Empty<MonitorReading>(),
            ["No Library data has been read yet."]);

    public GideonLibrarySystem(IMessageBus messageBus, string csvPath)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
        _csv = new LibraryCsvSource(csvPath);
    }

    public void Initialize()
    {
        _csv.ResetInitialization();
        PublishSnapshot(Current);
    }

    public void StartMonitoring()
    {
        StopMonitoring();
        _timer = new System.Threading.Timer(
            _ => Tick(),
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(1));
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
            return CreateTelemetry(Current);
        }
    }

    public LibrarySnapshot Tick()
    {
        lock (_sync)
        {
            return TickCore();
        }
    }

    private LibrarySnapshot TickCore()
    {
        if (!_csv.TryReadNext(out LibraryFrame? frame, out bool isInitial, out string error))
        {
            return PublishOffline(error);
        }

        if (frame is null || !frame.SourceAvailable)
        {
            if (isInitial)
            {
                _csv.ResetInitialization();
            }

            return PublishOffline("Library input is unavailable.");
        }

        LibraryState next;
        try
        {
            next = isInitial || _state is null
                ? new LibraryState(
                    frame.RecordValue,
                    frame.CorruptedValue,
                    frame.CapacityValue,
                    frame.IntegrityValue,
                    frame.ResearchStatus,
                    frame.BackupStatus)
                : new LibraryState(
                    checked(_state.RecordCount + frame.RecordValue),
                    checked(_state.CorruptedCount + frame.CorruptedValue),
                    _state.CapacityPercent + frame.CapacityValue,
                    _state.IntegrityPercent + frame.IntegrityValue,
                    frame.ResearchStatus,
                    frame.BackupStatus);
        }
        catch (OverflowException)
        {
            if (isInitial)
            {
                _csv.ResetInitialization();
            }

            return PublishOffline("Library numeric value is too large.");
        }

        if (next.RecordCount < 0 ||
            next.CorruptedCount < 0 ||
            next.CorruptedCount > next.RecordCount ||
            next.CapacityPercent is < 0 or > 100 ||
            next.IntegrityPercent is < 0 or > 100)
        {
            if (isInitial)
            {
                _csv.ResetInitialization();
            }

            return PublishOffline("Invalid Library counts or percentages in CSV.");
        }

        _state = next;
        _lastGoodUtc = DateTime.UtcNow;
        MonitorReading[] readings = Monitors
            .Select(monitor => monitor.ReadSample(_state, _lastGoodUtc.Value))
            .ToArray();
        List<LibraryAlarm> alarmDetails = readings
            .Where(reading => reading.Reason != null)
            .Select(reading => new LibraryAlarm(
                reading.DeviceId,
                reading.Status,
                reading.Reason!,
                reading.TimestampUtc))
            .ToList();
        DeviceStatus smokeStatus = SmokeThresholds.GetStatus(frame.SmokeLevelPpm);
        if (smokeStatus is DeviceStatus.Warning or DeviceStatus.Critical)
        {
            alarmDetails.Add(new LibraryAlarm(
                DeviceId,
                smokeStatus,
                $"Smoke level is {smokeStatus}: {frame.SmokeLevelPpm} ppm.",
                _lastGoodUtc.Value));
        }

        var snapshot = new LibrarySnapshot(
            _lastGoodUtc,
            false,
            new[] { readings.Max(reading => reading.Status), smokeStatus }.Max(),
            Array.AsReadOnly(readings),
            Array.AsReadOnly(alarmDetails.Select(alarm => alarm.Message).ToArray()))
        {
            AlarmDetails = Array.AsReadOnly(alarmDetails.ToArray()),
            SmokeLevelPpm = frame.SmokeLevelPpm
        };

        return PublishSnapshot(snapshot);
    }

    private LibrarySnapshot PublishOffline(string reason)
    {
        var offlineAlarm = new LibraryAlarm(
            DeviceId,
            DeviceStatus.Offline,
            reason,
            DateTime.UtcNow);
        var snapshot = new LibrarySnapshot(
            _lastGoodUtc,
            true,
            DeviceStatus.Offline,
            Current.Readings,
            [reason])
        {
            AlarmDetails = [offlineAlarm],
            SmokeLevelPpm = Current.SmokeLevelPpm
        };

        return PublishSnapshot(snapshot);
    }

    private LibrarySnapshot PublishSnapshot(LibrarySnapshot snapshot)
    {
        Current = snapshot;
        _messageBus.Publish(
            new TelemetryUpdatedMessage(CreateTelemetry(snapshot)));

        // A stale sample cannot confirm that an active alarm has cleared.
        if (snapshot.IsStale)
        {
            return snapshot;
        }

        LibraryAlarm[] alarms = snapshot.AlarmDetails
            .Where(alarm =>
                alarm.Severity is DeviceStatus.Warning or DeviceStatus.Critical)
            .ToArray();

        Dictionary<string, LibraryAlarm> currentAlarms = alarms
            .ToDictionary(
                alarm => $"{alarm.DeviceId}|{alarm.Severity}",
                StringComparer.Ordinal);

        LibraryAlarm[] newAlarms;
        LibraryAlarm[] clearedAlarms;
        lock (_alarmSync)
        {
            newAlarms = currentAlarms
                .Where(pair => !_activeAlarms.ContainsKey(pair.Key))
                .Select(pair => pair.Value)
                .ToArray();
            clearedAlarms = _activeAlarms
                .Where(pair => !currentAlarms.ContainsKey(pair.Key))
                .Select(pair => pair.Value)
                .ToArray();
            _activeAlarms.Clear();
            foreach ((string key, LibraryAlarm alarm) in currentAlarms)
            {
                _activeAlarms.Add(key, alarm);
            }
        }

        foreach (LibraryAlarm alarm in clearedAlarms)
        {
            _messageBus.Publish(new AlarmClearedMessage(
                DeviceId,
                DeviceName,
                alarm.DeviceId,
                alarm.Message,
                DateTime.Now,
                $"{alarm.DeviceId}|{alarm.Severity}"));
        }

        foreach (LibraryAlarm alarm in newAlarms)
        {
            _messageBus.Publish(new AlarmRaisedMessage
            {
                AlarmId = $"{alarm.DeviceId}|{alarm.Severity}",
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Severity = alarm.Severity.ToString(),
                Description = $"{alarm.DeviceId}: {alarm.Message}",
                Timestamp = alarm.TimestampUtc.ToLocalTime()
            });
        }

        return snapshot;
    }

    public CommandResultMessage HandleCommand(DeviceCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);

        string result;
        lock (_sync)
        {
            if (_state is null || Current.IsStale)
            {
                return CreateCommandResult(
                    command,
                    false,
                    "Failure: Gideon's Library is offline.");
            }

            if (!_roomControls.TryExecuteCommand(command.CommandName, out result))
            {
                return CreateCommandResult(
                    command,
                    false,
                    $"Failure: Unknown Library command '{command.CommandName}'.");
            }
        }

        _messageBus.Publish(new TelemetryUpdatedMessage(GetTelemetry()));
        return CreateCommandResult(command, true, result);
    }

    private DeviceTelemetry CreateTelemetry(LibrarySnapshot snapshot)
    {
        string capacity = FormatReading("LIB-M01");
        string integrity = FormatReading("LIB-M03");
        string corrupted = FormatReading("LIB-M04");

        string smokeStatus = snapshot.IsStale ? "Unavailable" : SmokeThresholds.GetStatus(snapshot.SmokeLevelPpm).ToString();
        string smokeValue = snapshot.IsStale ? "Unavailable" : snapshot.SmokeLevelPpm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string smokeSummary = snapshot.IsStale ? "Unavailable" : $"{smokeValue} ppm ({smokeStatus})";

        return new DeviceTelemetry
        {
            DeviceId = DeviceId,
            DeviceName = DeviceName,
            Status = snapshot.Status,
            Summary =
                $"Archive Capacity: {capacity} | " +
                $"Integrity: {integrity} | " +
                $"Corrupted Records: {corrupted} | " +
                $"Smoke: {smokeSummary} | " +
                $"Door: {_roomControls.DoorState} | " +
                $"Lighting: {(_roomControls.LightingOn ? "On" : "Off")}",
            Metrics = snapshot.Readings
                .Select(reading =>
                {
                    decimal? gauge = decimal.TryParse(
                        reading.Value,
                        System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out decimal numericValue) &&
                        reading.Unit == "%"
                            ? numericValue
                            : null;

                    return new TelemetryMetric(
                        reading.Name,
                        reading.Value,
                        reading.Unit,
                        gauge,
                        snapshot.IsStale ? DeviceStatus.Offline : reading.Status);
                })
                .Concat(new TelemetryMetric[]
                {
                    new(
                        "Smoke level",
                        smokeValue,
                        snapshot.IsStale ? string.Empty : "ppm",
                        null,
                        snapshot.IsStale
                            ? DeviceStatus.Offline
                            : SmokeThresholds.GetStatus(snapshot.SmokeLevelPpm)),
                    new(
                        "Smoke status",
                        smokeStatus,
                        string.Empty,
                        null,
                        snapshot.IsStale
                            ? DeviceStatus.Offline
                            : SmokeThresholds.GetStatus(snapshot.SmokeLevelPpm))
                })
                .Concat(_roomControls.CreateMetrics(
                    snapshot.IsStale ? DeviceStatus.Offline : snapshot.Status))
                .ToArray(),
            Timestamp = snapshot.DataAsOfUtc?.ToLocalTime() ?? DateTime.Now
        };

        string FormatReading(string deviceId)
        {
            MonitorReading? reading = snapshot.Readings
                .FirstOrDefault(candidate => candidate.DeviceId == deviceId);
            return reading is null
                ? "Unavailable"
                : $"{reading.Value}{(string.IsNullOrEmpty(reading.Unit) ? string.Empty : $" {reading.Unit}")}";
        }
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
}