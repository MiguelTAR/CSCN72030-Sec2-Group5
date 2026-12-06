using Roundtable_Hold_SCADA_HMI.Source.Chamber;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.GrandHall;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Library;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace RoundtableHold.Tests;

public sealed class RoomControlsAndLogisticsTests
{
    [Fact]
    public async Task DoorAndLightingControlsAreUnavailableInForgeAndAvailableInOtherRooms()
    {
        RoundTableMessageBus messageBus = new();
        // forge-original-test: this branch's own Forge, through its adapter.
        ForgeBusAdapter forge = new(messageBus);
        ChamberModule chamber = new(messageBus);
        GrandHallModule hall = new(messageBus);
        string libraryPath = CreateLibraryCsv(
            ("INIT", 20),
            ("UPDATE", 35));
        GideonLibrarySystem library = new(messageBus, libraryPath);
        List<CommandResultMessage> commandResults = [];
        using IDisposable resultSubscription =
            messageBus.Subscribe<CommandResultMessage>(commandResults.Add);
        using DeviceCommandRouter commandRouter =
            new(messageBus, [forge, chamber, library, hall]);

        try
        {
            forge.Initialize();
            chamber.Initialize();
            hall.Initialize();
            library.Initialize();
            library.Tick();
            forge.StartMonitoring();
            chamber.StartMonitoring();
            hall.StartMonitoring();

            await WaitForValidTelemetryAsync(forge, chamber, hall);

            Assert.DoesNotContain(
                forge.GetTelemetry().Metrics,
                metric => metric.Name is "Door" or "Lighting");

            foreach (string command in new[] { "Open Door", "Lights Off" })
            {
                messageBus.Publish(CreateCommand(forge.DeviceId, command));
                Assert.False(Assert.Single(commandResults).Success);
                commandResults.Clear();
            }

            foreach (var room in new (string DeviceId, Func<DeviceTelemetry> Telemetry)[]
            {
                (chamber.DeviceId, chamber.GetTelemetry),
                (hall.DeviceId, hall.GetTelemetry),
                (library.DeviceId, library.GetTelemetry)
            })
            {
                foreach (string command in new[] { "Open Door", "Lights Off" })
                {
                    messageBus.Publish(CreateCommand(room.DeviceId, command));
                    Assert.Equal(room.DeviceId, Assert.Single(commandResults).DeviceId);
                    Assert.True(commandResults[^1].Success);
                    commandResults.Clear();
                }

                Assert.Equal("Open", GetMetric(room.Telemetry(), "Door").Value);
                Assert.Equal("Off", GetMetric(room.Telemetry(), "Lighting").Value);
            }

            foreach (string command in new[] { "Close Door", "Lights On" })
            {
                messageBus.Publish(CreateCommand(hall.DeviceId, command));
                Assert.Equal(hall.DeviceId, Assert.Single(commandResults).DeviceId);
                Assert.True(commandResults[^1].Success);
                commandResults.Clear();
            }

            Assert.Equal("Closed", GetMetric(hall.GetTelemetry(), "Door").Value);
            Assert.Equal("On", GetMetric(hall.GetTelemetry(), "Lighting").Value);
        }
        finally
        {
            forge.StopMonitoring();
            chamber.StopMonitoring();
            hall.StopMonitoring();
            library.StopMonitoring();
            DeleteLibraryCsv(libraryPath);
        }
    }

    [Fact]
    public void LibrarySmokeAlarmRaisesAtThresholdAndClearsWhenNormal()
    {
        RoundTableMessageBus messageBus = new();
        List<AlarmRaisedMessage> raisedAlarms = [];
        List<AlarmClearedMessage> clearedAlarms = [];
        using IDisposable raisedSubscription =
            messageBus.Subscribe<AlarmRaisedMessage>(raisedAlarms.Add);
        using IDisposable clearedSubscription =
            messageBus.Subscribe<AlarmClearedMessage>(clearedAlarms.Add);
        string csvPath = CreateLibraryCsv(
            ("INIT", 20),
            ("UPDATE", 95),
            ("UPDATE", 175),
            ("UPDATE", 25));
        GideonLibrarySystem library = new(messageBus, csvPath);

        try
        {
            library.Initialize();
            library.Tick();
            library.Tick();
            library.Tick();

            Assert.Contains(raisedAlarms, alarm =>
                alarm.DeviceId == library.DeviceId &&
                alarm.Description.Contains("Smoke level is Warning", StringComparison.Ordinal));
            Assert.Contains(raisedAlarms, alarm =>
                alarm.DeviceId == library.DeviceId &&
                alarm.Description.Contains("Smoke level is Critical", StringComparison.Ordinal));

            library.Tick();

            Assert.Contains(clearedAlarms, alarm =>
                alarm.DeviceId == library.DeviceId &&
                alarm.Description.Contains("Smoke level is Critical", StringComparison.Ordinal));
            Assert.Contains(clearedAlarms, cleared =>
                raisedAlarms.Any(raised => raised.AlarmId == cleared.AlarmId));
            Assert.Equal("Normal", GetMetric(library.GetTelemetry(), "Smoke status").Value);
        }
        finally
        {
            library.StopMonitoring();
            DeleteLibraryCsv(csvPath);
        }
    }

    private static async Task WaitForValidTelemetryAsync(
        params IDeviceModule[] modules)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (modules.Any(module => module.Status == DeviceStatus.Offline) &&
               DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.All(modules, module => Assert.NotEqual(DeviceStatus.Offline, module.Status));
    }

    private static DeviceCommandMessage CreateCommand(string deviceId, string name) =>
        new()
        {
            TargetDeviceId = deviceId,
            CommandName = name
        };

    private static TelemetryMetric GetMetric(DeviceTelemetry telemetry, string name) =>
        Assert.Single(telemetry.Metrics, metric => metric.Name == name);

    private static string CreateLibraryCsv(params (string Type, int SmokePpm)[] readings)
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            $"{Guid.NewGuid():N}.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string rows = string.Join(
            Environment.NewLine,
            readings.Select(reading => reading.Type == "INIT"
                ? $"{reading.Type},1340,7,72,92,Active,Successful,true,{reading.SmokePpm}"
                : $"{reading.Type},0,0,0,0,Active,Successful,true,{reading.SmokePpm}"));
        File.WriteAllText(
            path,
            "RowType,RecordValue,CorruptedValue,CapacityValue,IntegrityValue,ResearchStatus,BackupStatus,SourceAvailable,SmokePpm" +
            Environment.NewLine +
            rows);
        return path;
    }

    private static void DeleteLibraryCsv(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
