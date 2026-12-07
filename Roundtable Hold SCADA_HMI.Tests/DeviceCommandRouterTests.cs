using Microsoft.Data.Sqlite;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;
using Roundtable_Hold_SCADA_HMI.Source.Persistence;

namespace RoundtableHold.Tests;

public sealed class DeviceCommandRouterTests
{
    [Fact]
    public async Task BusCommandRoutesToTargetAndPersistsIssuedAndResultEvents()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));

        try
        {
            await using SQLiteEventRepository repository =
                new(Path.Combine(directoryPath, "events.db"));
            RoundTableMessageBus messageBus = new();
            FakeCommandTarget target = new("FORGE-001");
            CommandResultMessage? response = null;

            using IDisposable commandAudit = messageBus.Subscribe<DeviceCommandMessage>(
                message =>
                {
                    repository.QueueCommand(message);
                });
            using IDisposable resultAudit = messageBus.Subscribe<CommandResultMessage>(
                result =>
                {
                    repository.QueueCommandResult(result);
                });
            using IDisposable responseSubscription =
                messageBus.Subscribe<CommandResultMessage>(result => response = result);
            using DeviceCommandRouter router = new(messageBus, [target]);

            DeviceCommandMessage command = new()
            {
                TargetDeviceId = target.DeviceId,
                CommandName = "Start Production",
                Timestamp = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc)
            };
            messageBus.Publish(command);

            Assert.Equal("Start Production", target.LastCommand?.CommandName);
            Assert.NotNull(response);
            Assert.Equal(target.DeviceId, response.DeviceId);
            Assert.Equal("Start Production", response.CommandName);
            Assert.True(response.Success);
            Assert.Equal("Production started.", response.ResultMessage);

            await WaitForQueuedEventsAsync(repository);
            IReadOnlyList<EventHistoryRecord> records =
                await repository.GetEventsAsync(new(
                    null,
                    null,
                    "Command",
                    target.DeviceId,
                    string.Empty,
                    10));

            Assert.Equal(2, records.Count);
            Assert.Contains(records, record =>
                record.Status == "Issued" &&
                record.Message == "Start Production: Issued: Command issued");
            Assert.Contains(records, record =>
                record.Status == "Succeeded" &&
                record.Message == "Start Production: Succeeded: Production started.");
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

    private sealed class FakeCommandTarget(string deviceId) : IDeviceCommandTarget
    {
        public string DeviceId { get; } = deviceId;
        public DeviceCommandMessage? LastCommand { get; private set; }

        public CommandResultMessage HandleCommand(DeviceCommandMessage command)
        {
            LastCommand = command;
            return new CommandResultMessage
            {
                DeviceId = DeviceId,
                CommandName = command.CommandName,
                Success = true,
                ResultMessage = "Production started.",
                Timestamp = command.Timestamp
            };
        }
    }
}
