using Microsoft.Data.Sqlite;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Library;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Persistence;

namespace RoundtableHold.Tests;

public sealed class LibraryHistoryTests
{
    [Fact]
    public async Task OpeningTheDoorSavesTheRequestAndResult()
    {
        var directory = Directory.CreateTempSubdirectory();
        string csv = Path.Combine(directory.FullName, "library.csv");
        string database = Path.Combine(directory.FullName, "events.db");
        try
        {
            File.WriteAllLines(csv, [LibraryCsvTests.Header, LibraryCsvTests.Initial, LibraryCsvTests.Update]);
            var bus = new RoundTableMessageBus();
            var library = new GideonLibrarySystem(bus, csv);
            library.Initialize();
            library.Tick();

            await using (var writer = new SQLiteEventRepository(database))
            {
                using var requests = bus.Subscribe<DeviceCommandMessage>(request => { writer.QueueCommand(request); });
                using var results = bus.Subscribe<CommandResultMessage>(result => { writer.QueueCommandResult(result); });
                using var router = new DeviceCommandRouter(bus, [library]);
                bus.Publish(new DeviceCommandMessage { TargetDeviceId = library.DeviceId, CommandName = "Open Door" });
            }

            await using var reader = new SQLiteEventRepository(database);
            var rows = await reader.GetEventsAsync(new(null, null, "Command", library.DeviceId, string.Empty, 10));
            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, row => row.Status == "Issued" && row.Message.Contains("Open Door"));
            Assert.Contains(rows, row => row.Status == "Succeeded" && row.Message.Contains("Door opened."));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }
}
