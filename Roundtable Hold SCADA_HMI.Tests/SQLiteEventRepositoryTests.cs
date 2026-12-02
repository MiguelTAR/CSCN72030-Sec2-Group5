using Microsoft.Data.Sqlite;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;
using Roundtable_Hold_SCADA_HMI.Source.Persistence;

namespace RoundtableHold.Tests;

public sealed class SQLiteEventRepositoryTests
{
    [Fact]
    public async Task GetStatisticsCreatesDatabaseAndAllEventTables()
    {
        await using TemporaryDatabase database = new();

        DatabaseStatistics statistics =
            await database.Repository.GetStatisticsAsync();

        Assert.True(File.Exists(database.Repository.DatabaseFilePath));
        Assert.Equal(0, statistics.TelemetryRecordCount);
        Assert.Equal(0, statistics.AlarmRecordCount);
        Assert.Equal(0, statistics.CommandRecordCount);
        Assert.Equal(0, statistics.TotalRecordCount);
        Assert.Equal(2, await ReadSchemaVersionAsync(database.Repository.DatabaseFilePath));
    }

    [Fact]
    public async Task WeeklyMaintenanceBacksUpBeforePruningAndRemovesExpiredBackups()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));
        string backupDirectory = Path.Combine(directoryPath, "Database", "backup");
        Directory.CreateDirectory(backupDirectory);
        string expiredBackup = Path.Combine(
            backupDirectory,
            "events-20000101-000000000000000Z.db");
        await File.WriteAllTextAsync(expiredBackup, "expired");
        File.SetLastWriteTimeUtc(expiredBackup, DateTime.UtcNow.AddDays(-31));
        SQLiteEventRepositoryOptions options = new()
        {
            BackupDirectory = backupDirectory,
            EventRetention = TimeSpan.FromDays(30),
            BackupRetention = TimeSpan.FromDays(30),
            BackupInterval = TimeSpan.FromDays(7),
            MaintenanceInterval = TimeSpan.FromDays(7)
        };

        await using TemporaryDatabase database = new(directoryPath, options);
        SQLiteEventRepository repository = database.Repository;
        await repository.GetStatisticsAsync();
        string initialBackup = Assert.Single(
            Directory.GetFiles(backupDirectory, "events-*.db"));
        await repository.RunMaintenanceNowAsync();
        Assert.Single(Directory.GetFiles(backupDirectory, "events-*.db"));
        File.SetLastWriteTimeUtc(initialBackup, DateTime.UtcNow.AddDays(-8));

        DateTime now = DateTime.UtcNow;
        Assert.True(repository.QueueTelemetry(CreateTelemetry(
            "FORGE-001",
            "Expired telemetry",
            now.AddDays(-31))));
        Assert.True(repository.QueueTelemetry(CreateTelemetry(
            "FORGE-001",
            "Recent telemetry",
            now)));
        await WaitForQueuedEventsAsync(repository);
        await repository.RunMaintenanceNowAsync();

        IReadOnlyList<EventHistoryRecord> events =
            await repository.GetEventsAsync(new(
                null,
                null,
                "Telemetry",
                string.Empty,
                string.Empty,
                10));
        string[] backups = Directory.GetFiles(backupDirectory, "events-*.db");
        string latestBackup = backups
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .First();
        await using SqliteConnection backupConnection = new(
            new SqliteConnectionStringBuilder
            {
                DataSource = latestBackup,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
        await backupConnection.OpenAsync();
        using SqliteCommand backupCountCommand = backupConnection.CreateCommand();
        backupCountCommand.CommandText = "SELECT COUNT(*) FROM TelemetryEvents;";
        long backupEventCount = (long)(await backupCountCommand.ExecuteScalarAsync())!;

        Assert.Single(events);
        Assert.Equal("Recent telemetry", events[0].Message);
        Assert.Equal(2, backupEventCount);
        Assert.DoesNotContain(expiredBackup, backups);
        Assert.Equal(2, backups.Length);
        Assert.Null(repository.LastMaintenanceError);
        Assert.True(repository.LastBackupUtc > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task BackupFailureWarnsButDatabaseAndEventWriterRemainAvailable()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));
        string backupPathIsFile = Path.Combine(directoryPath, "Database", "backup");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPathIsFile)!);
        await File.WriteAllTextAsync(backupPathIsFile, "not a directory");
        SQLiteEventRepositoryOptions options = new()
        {
            BackupDirectory = backupPathIsFile,
            EventRetention = TimeSpan.FromDays(30),
            BackupRetention = TimeSpan.FromDays(30),
            BackupInterval = TimeSpan.FromDays(7),
            MaintenanceInterval = TimeSpan.FromDays(7)
        };

        await using TemporaryDatabase database = new(directoryPath, options);
        SQLiteEventRepository repository = database.Repository;
        await repository.GetStatisticsAsync();

        Assert.True(repository.IsOnline);
        Assert.NotNull(repository.LastMaintenanceError);
        Assert.True(repository.QueueTelemetry(CreateTelemetry(
            "FORGE-001",
            "Still recording",
            DateTime.UtcNow)));
        await WaitForQueuedEventsAsync(repository);

        DatabaseStatistics statistics = await repository.GetStatisticsAsync();
        Assert.True(repository.IsOnline);
        Assert.Equal(1, statistics.TelemetryRecordCount);
    }

    [Fact]
    public async Task RepositoryRejectsDatabaseWithNewerSchemaVersion()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directoryPath);
        string databasePath = Path.Combine(directoryPath, "events.db");

        try
        {
            await using (SqliteConnection connection = new(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadWriteCreate
                }.ToString()))
            {
                await connection.OpenAsync();
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "PRAGMA user_version = 3;";
                await command.ExecuteNonQueryAsync();
            }

            await using SQLiteEventRepository repository = new(databasePath);
            await Assert.ThrowsAsync<InvalidDataException>(
                () => repository.GetStatisticsAsync());

            Assert.Equal(3, await ReadSchemaVersionAsync(databasePath));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task VersionOneMigrationRetainsAlarmsAsHistoricalRecords()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directoryPath);
        string databasePath = Path.Combine(directoryPath, "events.db");

        try
        {
            await using (SqliteConnection connection = new(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadWriteCreate
                }.ToString()))
            {
                await connection.OpenAsync();
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE TelemetryEvents (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Timestamp TEXT NOT NULL,
                        DeviceId TEXT NOT NULL,
                        DeviceName TEXT NOT NULL,
                        Status TEXT NOT NULL,
                        Summary TEXT NOT NULL
                    );
                    CREATE TABLE AlarmEvents (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Timestamp TEXT NOT NULL,
                        DeviceId TEXT NOT NULL,
                        Severity TEXT NOT NULL,
                        Message TEXT NOT NULL
                    );
                    CREATE TABLE CommandEvents (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Timestamp TEXT NOT NULL,
                        DeviceId TEXT NOT NULL,
                        CommandName TEXT NOT NULL,
                        Result TEXT NOT NULL
                    );
                    INSERT INTO AlarmEvents (Timestamp, DeviceId, Severity, Message)
                    VALUES ('2026-12-01T10:00:00.0000000Z', 'HALL-001',
                        'Critical', 'Previous smoke alarm.');
                    PRAGMA user_version = 1;
                    """;
                await command.ExecuteNonQueryAsync();
            }

            await using SQLiteEventRepository repository = new(databasePath);
            DatabaseStatistics statistics = await repository.GetStatisticsAsync();
            IReadOnlyList<EventHistoryRecord> events =
                await repository.GetEventsAsync(new(
                    null,
                    null,
                    "Alarm",
                    string.Empty,
                    string.Empty,
                    10));

            Assert.Equal(2, await ReadSchemaVersionAsync(databasePath));
            Assert.Equal(1, statistics.AlarmRecordCount);
            Assert.Equal("Previous smoke alarm.", Assert.Single(events).Message);
            Assert.Empty(await repository.GetActiveAlarmsAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task QueuedTelemetryAlarmAndCommandEventsPersist()
    {
        await using TemporaryDatabase database = new();
        SQLiteEventRepository repository = database.Repository;
        DateTime timestamp = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        Assert.True(repository.QueueTelemetry(new DeviceTelemetry
        {
            DeviceId = "FORGE-001",
            DeviceName = "Forge",
            Status = DeviceStatus.Warning,
            Summary = "Temperature: 803C",
            Timestamp = timestamp
        }));
        Assert.True(repository.QueueAlarm(new AlarmRaisedMessage
        {
            DeviceId = "HALL-001",
            DeviceName = "Grand Hall",
            Severity = "Critical",
            Description = "Smoke reached 180 ppm.",
            Timestamp = timestamp.AddMinutes(1)
        }));
        Assert.True(repository.QueueAlarmCleared(new AlarmClearedMessage(
            "HALL-001",
            "Grand Hall",
            "Smoke threshold",
            "Smoke returned to normal.",
            timestamp.AddMinutes(2))));
        Assert.True(repository.QueueCommand(new DeviceCommandMessage
        {
            TargetDeviceId = "FORGE-001",
            CommandName = "Set Target Temperature",
            Parameter = "750",
            Timestamp = timestamp.AddMinutes(3)
        }));
        Assert.True(repository.QueueCommandResult(new CommandResultMessage
        {
            DeviceId = "FORGE-001",
            CommandName = "Set Target Temperature",
            Success = true,
            ResultMessage = "Target temperature set to 750 C.",
            Timestamp = timestamp.AddMinutes(4)
        }));

        await WaitForQueuedEventsAsync(repository);
        IReadOnlyList<EventHistoryRecord> events =
            await repository.GetEventsAsync(new(
                null,
                null,
                "All",
                string.Empty,
                string.Empty,
                20));
        DatabaseStatistics statistics = await repository.GetStatisticsAsync();

        Assert.Equal(5, events.Count);
        Assert.Contains(events, record =>
            record.Type == "Telemetry" &&
            record.Source == "FORGE-001" &&
            record.Status == "Warning" &&
            record.Message == "Temperature: 803C");
        Assert.Contains(events, record =>
            record.Type == "Alarm" &&
            record.Source == "HALL-001" &&
            record.Status == "Critical" &&
            record.Message == "Smoke reached 180 ppm.");
        Assert.Contains(events, record =>
            record.Type == "Alarm" &&
            record.Status == "Cleared" &&
            record.Message == "Smoke threshold: Smoke returned to normal.");
        Assert.Contains(events, record =>
            record.Type == "Command" &&
            record.Status == "Issued" &&
            record.Message == "Set Target Temperature: Issued: Parameter: 750");
        Assert.Contains(events, record =>
            record.Type == "Command" &&
            record.Status == "Succeeded" &&
            record.Message ==
                "Set Target Temperature: Succeeded: Target temperature set to 750 C.");
        Assert.Equal(1, statistics.TelemetryRecordCount);
        Assert.Equal(2, statistics.AlarmRecordCount);
        Assert.Equal(2, statistics.CommandRecordCount);
        Assert.Equal(5, statistics.TotalRecordCount);
    }

    [Fact]
    public async Task AlarmAcknowledgmentAndResolutionAreTrackedIndependently()
    {
        await using TemporaryDatabase database = new();
        SQLiteEventRepository repository = database.Repository;
        DateTime timestamp = DateTime.UtcNow;
        const string alarmId = "HALL-001:smoke";

        Assert.True(repository.QueueAlarm(new AlarmRaisedMessage
        {
            AlarmId = alarmId,
            DeviceId = "HALL-001",
            DeviceName = "Grand Hall",
            Severity = "Critical",
            Description = "Smoke reached 180 ppm.",
            Timestamp = timestamp
        }));
        await WaitForQueuedEventsAsync(repository);

        ActiveAlarmRecord activeAlarm =
            Assert.Single(await repository.GetActiveAlarmsAsync());
        Assert.Equal(alarmId, activeAlarm.AlarmId);
        Assert.Equal("Critical", activeAlarm.Severity);
        Assert.False(activeAlarm.IsAcknowledged);

        Assert.True(repository.QueueAlarmAcknowledged(new AlarmAcknowledgedMessage(
            alarmId,
            "HALL-001",
            timestamp.AddMinutes(1))));
        Assert.True(repository.QueueAlarmAcknowledged(new AlarmAcknowledgedMessage(
            alarmId,
            "HALL-001",
            timestamp.AddMinutes(2))));
        await WaitForQueuedEventsAsync(repository);

        activeAlarm = Assert.Single(await repository.GetActiveAlarmsAsync());
        Assert.Equal("Critical", activeAlarm.Severity);
        Assert.True(activeAlarm.IsAcknowledged);

        Assert.True(repository.QueueAlarmCleared(new AlarmClearedMessage(
            "HALL-001",
            "Grand Hall",
            "Smoke threshold",
            "Smoke returned to normal.",
            timestamp.AddMinutes(3),
            alarmId)));
        await WaitForQueuedEventsAsync(repository);

        Assert.Empty(await repository.GetActiveAlarmsAsync());
        IReadOnlyList<EventHistoryRecord> events =
            await repository.GetEventsAsync(new(
                null,
                null,
                "Alarm",
                "HALL-001",
                string.Empty,
                10));

        Assert.Equal(
            ["Cleared", "Acknowledged", "Critical"],
            events.Select(record => record.Status));
        Assert.Equal(3, (await repository.GetStatisticsAsync()).AlarmRecordCount);
    }

    [Fact]
    public async Task EventHistoryFiltersByTypeDeviceDateAndSearchAndSortsNewestFirst()
    {
        await using TemporaryDatabase database = new();
        SQLiteEventRepository repository = database.Repository;
        DateTime start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        Assert.True(repository.QueueTelemetry(CreateTelemetry(
            "FORGE-001",
            "Forge temperature",
            start)));
        Assert.True(repository.QueueAlarm(new AlarmRaisedMessage
        {
            DeviceId = "HALL-001",
            DeviceName = "Grand Hall",
            Severity = "Warning",
            Description = "Smoke warning raised.",
            Timestamp = start.AddMinutes(1)
        }));
        Assert.True(repository.QueueTelemetry(CreateTelemetry(
            "HALL-001",
            "Hall occupancy",
            start.AddMinutes(2))));
        await WaitForQueuedEventsAsync(repository);

        IReadOnlyList<EventHistoryRecord> newest =
            await repository.GetEventsAsync(new(
                null,
                null,
                "All",
                string.Empty,
                string.Empty,
                2));
        IReadOnlyList<EventHistoryRecord> filtered =
            await repository.GetEventsAsync(new(
                start.AddMinutes(1),
                start.AddMinutes(3),
                "Telemetry",
                "HALL-001",
                string.Empty,
                10));
        IReadOnlyList<EventHistoryRecord> searched =
            await repository.GetEventsAsync(new(
                null,
                null,
                "Alarm",
                string.Empty,
                "Smoke warning",
                10));

        Assert.Equal(2, newest.Count);
        Assert.True(newest[0].Timestamp > newest[1].Timestamp);
        Assert.Single(filtered);
        Assert.Equal("HALL-001", filtered[0].Source);
        Assert.Equal("Hall occupancy", filtered[0].Message);
        Assert.Single(searched);
        Assert.Equal("Smoke warning raised.", searched[0].Message);
    }

    private static DeviceTelemetry CreateTelemetry(
        string deviceId,
        string summary,
        DateTime timestamp) =>
        new()
        {
            DeviceId = deviceId,
            DeviceName = deviceId,
            Status = DeviceStatus.Normal,
            Summary = summary,
            Timestamp = timestamp
        };

    private static async Task<long> ReadSchemaVersionAsync(string databaseFilePath)
    {
        await using SqliteConnection connection = new(
            new SqliteConnectionStringBuilder
            {
                DataSource = databaseFilePath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
        await connection.OpenAsync();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task WaitForQueuedEventsAsync(
        SQLiteEventRepository repository)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (repository.PendingEventCount > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(0, repository.PendingEventCount);
    }

    private sealed class TemporaryDatabase : IAsyncDisposable
    {
        public string DirectoryPath { get; }

        public SQLiteEventRepository Repository { get; }

        public TemporaryDatabase(SQLiteEventRepositoryOptions? options = null)
            : this(
                Path.Combine(Path.GetTempPath(), "RoundtableHold.Tests", Guid.NewGuid().ToString("N")),
                options)
        {
        }

        public TemporaryDatabase(
            string directoryPath,
            SQLiteEventRepositoryOptions? options = null)
        {
            DirectoryPath = directoryPath;
            Repository = new SQLiteEventRepository(
                Path.Combine(DirectoryPath, "events.db"),
                options);
        }

        public async ValueTask DisposeAsync()
        {
            await Repository.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(DirectoryPath))
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
    }
}
