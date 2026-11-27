using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library;

public sealed class GideonLibrarySystem : IDeviceModule
{
    private readonly IMessageBus _messageBus;
    private readonly LibraryCsvSource _csv;
    private readonly HashSet<string> _activeAlarmKeys = new();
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
        return CreateTelemetry(Current);
    }

    public LibrarySnapshot Tick()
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
        LibraryAlarm[] alarmDetails = readings
            .Where(reading => reading.Reason != null)
            .Select(reading => new LibraryAlarm(
                reading.DeviceId,
                reading.Status,
                reading.Reason!,
                reading.TimestampUtc))
            .ToArray();

        var snapshot = new LibrarySnapshot(
            _lastGoodUtc,
            false,
            readings.Max(reading => reading.Status),
            Array.AsReadOnly(readings),
            Array.AsReadOnly(alarmDetails.Select(alarm => alarm.Message).ToArray()))
        {
            AlarmDetails = Array.AsReadOnly(alarmDetails)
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
            AlarmDetails = [offlineAlarm]
        };

        return PublishSnapshot(snapshot);
    }

    private LibrarySnapshot PublishSnapshot(LibrarySnapshot snapshot)
    {
        Current = snapshot;
        _messageBus.Publish(
            new TelemetryUpdatedMessage(CreateTelemetry(snapshot)));

        LibraryAlarm[] alarms = snapshot.AlarmDetails
            .Where(alarm =>
                alarm.Severity is DeviceStatus.Warning or DeviceStatus.Critical)
            .ToArray();

        HashSet<string> currentAlarmKeys = alarms
            .Select(alarm => $"{alarm.DeviceId}|{alarm.Severity}|{alarm.Message}")
            .ToHashSet(StringComparer.Ordinal);

        LibraryAlarm[] newAlarms;
        lock (_alarmSync)
        {
            newAlarms = alarms
                .Where(alarm =>
                    !_activeAlarmKeys.Contains(
                        $"{alarm.DeviceId}|{alarm.Severity}|{alarm.Message}"))
                .ToArray();

            _activeAlarmKeys.Clear();
            _activeAlarmKeys.UnionWith(currentAlarmKeys);
        }

        foreach (LibraryAlarm alarm in newAlarms)
        {
            _messageBus.Publish(new AlarmRaisedMessage
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Severity = alarm.Severity.ToString(),
                Description = $"{alarm.DeviceId}: {alarm.Message}",
                Timestamp = alarm.TimestampUtc.ToLocalTime()
            });
        }

        return snapshot;
    }

    private DeviceTelemetry CreateTelemetry(LibrarySnapshot snapshot)
    {
        string capacity = FormatReading("LIB-M01");
        string integrity = FormatReading("LIB-M03");
        string corrupted = FormatReading("LIB-M04");

        return new DeviceTelemetry
        {
            DeviceId = DeviceId,
            DeviceName = DeviceName,
            Status = snapshot.Status,
            Summary =
                $"Archive Capacity: {capacity} | " +
                $"Integrity: {integrity} | " +
                $"Corrupted Records: {corrupted}",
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
                        reading.Status);
                })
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
}
