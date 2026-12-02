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
        public string DirectoryPath { get; } =
            Path.Combine(Path.GetTempPath(), "RoundtableHold.Tests", Guid.NewGuid().ToString("N"));

        public SQLiteEventRepository Repository { get; }

        public TemporaryDatabase()
        {
            Repository = new SQLiteEventRepository(
                Path.Combine(DirectoryPath, "events.db"));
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
