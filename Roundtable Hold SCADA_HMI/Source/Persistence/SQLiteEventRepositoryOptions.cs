namespace Roundtable_Hold_SCADA_HMI.Source.Persistence;

public sealed class SQLiteEventRepositoryOptions
{
    public string? BackupDirectory { get; init; }

    public TimeSpan? EventRetention { get; init; }

    public TimeSpan? BackupRetention { get; init; }

    public TimeSpan BackupInterval { get; init; } = TimeSpan.FromDays(7);

    public TimeSpan MaintenanceInterval { get; init; } = TimeSpan.FromDays(1);

    internal void Validate()
    {
        if (BackupDirectory is not null && string.IsNullOrWhiteSpace(BackupDirectory))
        {
            throw new ArgumentException(
                "The backup directory cannot be empty.",
                nameof(BackupDirectory));
        }

        if (EventRetention is TimeSpan eventRetention &&
            eventRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EventRetention),
                "Event retention must be greater than zero.");
        }

        if (BackupRetention is TimeSpan backupRetention &&
            backupRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BackupRetention),
                "Backup retention must be greater than zero.");
        }

        if (BackupRetention.HasValue && BackupDirectory is null)
        {
            throw new ArgumentException(
                "Backup retention requires a backup directory.",
                nameof(BackupRetention));
        }

        if (BackupInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BackupInterval),
                "The backup interval must be greater than zero.");
        }

        if (MaintenanceInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaintenanceInterval),
                "The maintenance interval must be greater than zero.");
        }
    }
}
