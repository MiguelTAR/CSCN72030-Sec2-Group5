namespace GideonLibrary;

public enum LibraryStatus { Normal, Warning, Critical, Offline }
public enum ResearchActivity { Active, Delayed, Completed, Suspended }
public enum BackupCondition { Successful, Failed, Outdated, None }

public record MonitorReading(string DeviceId, string Name, string Value, string Unit,
    LibraryStatus Status, string? Reason, DateTime TimestampUtc);

// Keep the alarm's source and severity so the dashboard can label it correctly.
public record LibraryAlarm(string DeviceId, LibraryStatus Severity, string Message,
    DateTime TimestampUtc);

public record LibrarySnapshot(DateTime? DataAsOfUtc, bool IsStale, LibraryStatus Status,
    IReadOnlyList<MonitorReading> Readings, IReadOnlyList<string> Alarms)
{
    public IReadOnlyList<LibraryAlarm> AlarmDetails { get; init; } = Array.Empty<LibraryAlarm>();
}

// INIT gives starting values. UPDATE gives changes to the numbers.
public record LibraryFrame(int RecordValue, int CorruptedValue, decimal CapacityValue,
    decimal IntegrityValue, ResearchActivity ResearchStatus, BackupCondition BackupStatus,
    bool SourceAvailable);

public record LibraryState(int RecordCount, int CorruptedCount, decimal CapacityPercent,
    decimal IntegrityPercent, ResearchActivity ResearchStatus, BackupCondition BackupStatus);

public interface ILibraryMonitor
{
    string DeviceId { get; }
    MonitorReading ReadSample(LibraryState state, DateTime timestampUtc);
}
