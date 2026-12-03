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
    public async Task DoorAndLightingControlsAreUnavailableInForgeAndAvailableInGrandHall()
    {
        RoundTableMessageBus messageBus = new();
        ForgeSystem forge = new(messageBus);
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
            forge.Dispose();
            chamber.StopMonitoring();
            hall.StopMonitoring();
            library.StopMonitoring();
            DeleteLibraryCsv(libraryPath);
        }
    }

    [Fact]
    public async Task FurnaceTemperatureAndProductionCommandsRouteAndReportFeedback()
    {
        RoundTableMessageBus messageBus = new();
        ForgeSystem forge = new(messageBus);
        List<CommandResultMessage> commandResults = [];
        using IDisposable resultSubscription =
            messageBus.Subscribe<CommandResultMessage>(commandResults.Add);
        using DeviceCommandRouter commandRouter = new(messageBus, [forge]);

        try
        {
            forge.Initialize();
            forge.StartMonitoring();
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (forge.Temperature != 22 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            Assert.Equal(22, forge.Temperature);

            messageBus.Publish(new DeviceCommandMessage
            {
                TargetDeviceId = forge.DeviceId,
                CommandName = "Set Target Temperature",
                Parameter = "800"
            });
            Assert.True(Assert.Single(commandResults).Success);
            Assert.Equal("800", GetMetric(forge.GetTelemetry(), "Target temperature").Value);

            commandResults.Clear();
            messageBus.Publish(CreateCommand(forge.DeviceId, "Increase Temperature"));
            Assert.True(Assert.Single(commandResults).Success);
            Assert.Equal("810", GetMetric(forge.GetTelemetry(), "Target temperature").Value);

            commandResults.Clear();
            messageBus.Publish(CreateCommand(forge.DeviceId, "Decrease Temperature"));
            Assert.True(Assert.Single(commandResults).Success);
            Assert.Equal("800", GetMetric(forge.GetTelemetry(), "Target temperature").Value);

            commandResults.Clear();
            messageBus.Publish(new DeviceCommandMessage
            {
                TargetDeviceId = forge.DeviceId,
                CommandName = "Set Target Temperature",
                Parameter = "1001"
            });
            Assert.False(Assert.Single(commandResults).Success);
            Assert.Equal("800", GetMetric(forge.GetTelemetry(), "Target temperature").Value);

            commandResults.Clear();
            messageBus.Publish(CreateCommand(forge.DeviceId, "Start Production"));
            Assert.True(Assert.Single(commandResults).Success);
            Assert.Equal("Running", GetMetric(forge.GetTelemetry(), "Production").Value);

            commandResults.Clear();
            messageBus.Publish(CreateCommand(forge.DeviceId, "Stop Production"));
            Assert.True(Assert.Single(commandResults).Success);
            Assert.Equal("Stopped", GetMetric(forge.GetTelemetry(), "Production").Value);
        }
        finally
        {
            forge.Dispose();
        }
    }

    [Fact]
    public async Task StopAndEmergencyStopPauseForgeTelemetryUntilProductionRestarts()
    {
        RoundTableMessageBus messageBus = new();
        ForgeSystem forge = new(messageBus);
        int forgeTelemetryCount = 0;
        using IDisposable telemetrySubscription =
            messageBus.Subscribe<TelemetryUpdatedMessage>(message =>
            {
                if (message.Telemetry.DeviceId == forge.DeviceId)
                {
                    Interlocked.Increment(ref forgeTelemetryCount);
                }
            });
        using DeviceCommandRouter commandRouter = new(messageBus, [forge]);

        try
        {
            forge.Initialize();
            forge.StartMonitoring();
            await WaitForTemperatureAsync(forge, 22);

            messageBus.Publish(CreateCommand(forge.DeviceId, "Stop Production"));
            Assert.Equal("Stopped", GetMetric(forge.GetTelemetry(), "Production").Value);

            int stoppedTemperature = forge.Temperature;
            int stoppedInventory = forge.IronInventory;
            int telemetryCountAfterStop = forgeTelemetryCount;
            await Task.Delay(TimeSpan.FromMilliseconds(3200));

            Assert.Equal(stoppedTemperature, forge.Temperature);
            Assert.Equal(stoppedInventory, forge.IronInventory);
            Assert.Equal(telemetryCountAfterStop, forgeTelemetryCount);

            messageBus.Publish(CreateCommand(forge.DeviceId, "Start Production"));
            await WaitForTemperatureChangeAsync(forge, stoppedTemperature);
            Assert.True(forge.IronInventory < stoppedInventory);

            messageBus.Publish(CreateCommand(forge.DeviceId, "Emergency Stop"));
            Assert.Equal(
                "Emergency stopped",
                GetMetric(forge.GetTelemetry(), "Production").Value);

            int emergencyTemperature = forge.Temperature;
            int emergencyInventory = forge.IronInventory;
            int telemetryCountAfterEmergency = forgeTelemetryCount;
            await Task.Delay(TimeSpan.FromMilliseconds(3200));

            Assert.Equal(emergencyTemperature, forge.Temperature);
            Assert.Equal(emergencyInventory, forge.IronInventory);
            Assert.Equal(telemetryCountAfterEmergency, forgeTelemetryCount);

            messageBus.Publish(CreateCommand(forge.DeviceId, "Start Production"));
            await WaitForTemperatureChangeAsync(forge, emergencyTemperature);
            Assert.Equal("Running", GetMetric(forge.GetTelemetry(), "Production").Value);
        }
        finally
        {
            forge.Dispose();
        }
    }

    [Fact]
    public async Task ChamberDeliveryUpdatesForgeInventoryOnlyOnceAndReportsLowStockByWeight()
    {
        RoundTableMessageBus messageBus = new();
        ForgeSystem forge = new(messageBus);
        ChamberModule chamber = new(messageBus);
        List<InventoryDeliveryCompletedMessage> deliveries = [];
        using IDisposable deliverySubscription =
            messageBus.Subscribe<InventoryDeliveryCompletedMessage>(deliveries.Add);
        forge.Config.InitialIronInventory = 3;

        try
        {
            forge.Initialize();
            chamber.Initialize();
            forge.StartMonitoring();
            chamber.StartMonitoring();

            await WaitForValidTelemetryAsync(forge, chamber);

            Assert.Equal(3, forge.IronInventory);
            Assert.Equal("75", GetMetric(forge.GetTelemetry(), "Iron weight").Value);
            Assert.Equal(DeviceStatus.Warning, GetMetric(forge.GetTelemetry(), "Iron weight").Status);

            Assert.True(chamber.HandleCommand(
                CreateCommand(chamber.DeviceId, "Receive Delivery")).Success);
            Assert.True(chamber.HandleCommand(
                CreateCommand(chamber.DeviceId, "Start Conveyor")).Success);
            Assert.True(chamber.ProcessNextDelivery());
            Assert.False(chamber.ProcessNextDelivery());

            Assert.Single(deliveries);
            Assert.Equal(1, chamber.DeliveriesCompleted);
            Assert.Equal(13, forge.IronInventory);
            Assert.Equal("325", GetMetric(forge.GetTelemetry(), "Iron weight").Value);

            messageBus.Publish(deliveries[0]);
            Assert.Equal(13, forge.IronInventory);
        }
        finally
        {
            forge.Dispose();
            chamber.StopMonitoring();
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

    [Fact]
    public async Task ForgeSmokeAlarmRaisesAtThresholdAndClearsWhenNormal()
    {
        RoundTableMessageBus messageBus = new();
        List<AlarmRaisedMessage> raisedAlarms = [];
        List<AlarmClearedMessage> clearedAlarms = [];
        using IDisposable raisedSubscription =
            messageBus.Subscribe<AlarmRaisedMessage>(raisedAlarms.Add);
        using IDisposable clearedSubscription =
            messageBus.Subscribe<AlarmClearedMessage>(clearedAlarms.Add);
        ForgeSystem forge = new(messageBus);

        try
        {
            forge.Initialize();
            forge.StartMonitoring();
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (forge.Temperature != 22 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            Assert.Equal(22, forge.Temperature);

            forge.ReadNextRow();
            forge.ReadNextRow();
            forge.ReadNextRow();

            Assert.Contains(raisedAlarms, alarm =>
                alarm.DeviceId == forge.DeviceId &&
                alarm.Description.Contains("Smoke level is Critical", StringComparison.Ordinal));

            forge.ReadNextRow();

            Assert.Contains(clearedAlarms, alarm =>
                alarm.DeviceId == forge.DeviceId &&
                alarm.Description.Contains("Smoke level normalized", StringComparison.Ordinal));
            Assert.Contains(clearedAlarms, cleared =>
                raisedAlarms.Any(raised => raised.AlarmId == cleared.AlarmId));
            Assert.Equal("Normal", GetMetric(forge.GetTelemetry(), "Smoke status").Value);
        }
        finally
        {
            forge.Dispose();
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

    private static async Task WaitForTemperatureAsync(
        ForgeSystem forge,
        int expectedTemperature)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (forge.Temperature != expectedTemperature &&
               DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(expectedTemperature, forge.Temperature);
    }

    private static async Task WaitForTemperatureChangeAsync(
        ForgeSystem forge,
        int previousTemperature)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (forge.Temperature == previousTemperature &&
               DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.NotEqual(previousTemperature, forge.Temperature);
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
