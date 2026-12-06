using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library;

public enum ResearchActivity { Active, Delayed, Completed, Suspended }
public enum BackupCondition { Successful, Failed, Outdated, None }

public sealed record MonitorReading(
    string DeviceId,
    string Name,
    string Value,
    string Unit,
    DeviceStatus Status,
    string? Reason,
    DateTime TimestampUtc);

public sealed record LibraryAlarm(
    string DeviceId,
    DeviceStatus Severity,
    string Message,
    DateTime TimestampUtc);

public sealed record LibrarySnapshot(
    DateTime? DataAsOfUtc,
    bool IsStale,
    DeviceStatus Status,
    IReadOnlyList<MonitorReading> Readings,
    IReadOnlyList<string> Alarms)
{
    public IReadOnlyList<LibraryAlarm> AlarmDetails { get; init; } =
        Array.Empty<LibraryAlarm>();
    public int SmokeLevelPpm { get; init; }
}

public sealed record LibraryFrame(
    int RecordValue,
    int CorruptedValue,
    decimal CapacityValue,
    decimal IntegrityValue,
    ResearchActivity ResearchStatus,
    BackupCondition BackupStatus,
    bool SourceAvailable,
    int SmokeLevelPpm = 0);

public sealed record LibraryState(
    int RecordCount,
    int CorruptedCount,
    decimal CapacityPercent,
    decimal IntegrityPercent,
    ResearchActivity ResearchStatus,
    BackupCondition BackupStatus);

public interface ILibraryMonitor
{
    string DeviceId { get; }
    MonitorReading ReadSample(LibraryState state, DateTime timestampUtc);
}
