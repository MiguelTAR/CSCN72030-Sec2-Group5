using Microsoft.Data.Sqlite;
using Roundtable_Hold_SCADA_HMI.Source.Chamber;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;
using Roundtable_Hold_SCADA_HMI.Source.Persistence;

namespace RoundtableHold.Tests;

// Tests for the Forge as the dashboard sees it: commands in through the
// message bus, results and alarms out through the bus, and events in SQLite.
public sealed class ForgeBusAdapterTests
{
    private const string ForgeId = "FORGE-001";

    // Makes the Forge and connects it to master's command router, like Program.cs does.
    private static ForgeBusAdapter NewForge(RoundTableMessageBus bus)
    {
        ForgeBusAdapter forge = new(bus);
        _ = new DeviceCommandRouter(bus, [forge]);
        return forge;
    }

    // Sends one command through the bus and returns the Forge's reply.
    private static CommandResultMessage Send(
        RoundTableMessageBus bus,
        string commandName,
        string? parameter = null)
    {
        CommandResultMessage? reply = null;
        using IDisposable subscription =
            bus.Subscribe<CommandResultMessage>(result => reply = result);

        bus.Publish(new DeviceCommandMessage
        {
            TargetDeviceId = ForgeId,
            CommandName = commandName,
            Parameter = parameter
        });

        Assert.NotNull(reply);
        Assert.Equal(ForgeId, reply.DeviceId);
        Assert.Equal(commandName, reply.CommandName);
        return reply;
    }

    // Puts readings into the forge through the adapter, so alarms get published.
    private static void SetReadings(ForgeBusAdapter adapter, int temperature, int fuel, int health)
    {
        adapter.RunCommand(forge =>
        {
            forge.Temperature = temperature;
            forge.Fuel_level = fuel;
            forge.Equipment_health = health;
            forge.CheckStatus();
            return string.Empty;
        });
    }

    // ---------- Valid commands ----------

    [Fact]
    public void ValidTargetTemperatureSucceeds()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage reply = Send(bus, "SetTarget", "600");

        Assert.True(reply.Success);
        Assert.Equal("Temperature set to 600C.", reply.ResultMessage);
    }

    [Fact]
    public void ValidLimitCommandsSucceed()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage temperature = Send(bus, "SetTemperatureLimits", "820,880");
        CommandResultMessage fuel = Send(bus, "SetFuelLimits", "40, 20");
        CommandResultMessage health = Send(bus, "SetHealthLimits", "60,40");

        Assert.True(temperature.Success);
        Assert.Equal("Temperature limits set: Warning above 820C, Critical at 880C.", temperature.ResultMessage);
        Assert.True(fuel.Success);
        Assert.Equal("Fuel limits set: Warning at 40%, Critical below 20%.", fuel.ResultMessage);
        Assert.True(health.Success);
        Assert.Equal("Health limits set: Warning at 60%, Critical at 40%.", health.ResultMessage);
    }

    [Fact]
    public void MasterDashboardButtonNamesWork()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);
        SetReadings(adapter, 700, 99, 100);

        Assert.Equal("Temperature set to 800C.", Send(bus, "Set Target Temperature", "800").ResultMessage);
        Assert.Equal("Temperature set to 810C.", Send(bus, "Increase Temperature").ResultMessage);
        Assert.Equal("Temperature set to 800C.", Send(bus, "Decrease Temperature").ResultMessage);
        Assert.Equal("Production started.", Send(bus, "Start Production").ResultMessage);
        Assert.Equal("Production paused.", Send(bus, "Pause Production").ResultMessage);
        Assert.Equal("Production stopped.", Send(bus, "Stop Production").ResultMessage);
        Assert.Equal("EMERGENCY SHUTDOWN: forge stopped.", Send(bus, "Emergency Stop").ResultMessage);
        Assert.Equal("Emergency cleared. Forge is stopped and ready.", Send(bus, "Reset Emergency").ResultMessage);
        Assert.True(Send(bus, "Add Iron", "5").Success);
    }

    [Fact]
    public void IncreaseIsRefusedAtTheCriticalLimit()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);
        SetReadings(adapter, 700, 99, 100);
        Send(bus, "Set Target Temperature", "840");

        CommandResultMessage reply = Send(bus, "Increase Temperature");

        Assert.False(reply.Success);
        Assert.Equal("Invalid temperature: must be below 850.", reply.ResultMessage);
    }

    // ---------- Invalid commands ----------

    [Fact]
    public void NonNumberTargetIsRejected()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage reply = Send(bus, "SetTarget", "abc");

        Assert.False(reply.Success);
        Assert.Equal("Invalid temperature: enter a whole number.", reply.ResultMessage);
    }

    [Fact]
    public void OutOfRangeTargetIsRejected()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage tooHot = Send(bus, "SetTarget", "2000");
        CommandResultMessage belowZero = Send(bus, "SetTarget", "-5");

        Assert.False(tooHot.Success);
        Assert.Equal("Invalid temperature: must be below 850.", tooHot.ResultMessage);
        Assert.False(belowZero.Success);
        Assert.Equal("Invalid temperature: cannot be below 0.", belowZero.ResultMessage);
    }

    [Fact]
    public void UnknownCommandIsRejected()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage reply = Send(bus, "Fly");

        Assert.False(reply.Success);
        Assert.Equal("Unknown command: Fly", reply.ResultMessage);
    }

    [Fact]
    public void BadLimitParametersAreRejected()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage notNumbers = Send(bus, "SetTemperatureLimits", "abc");
        CommandResultMessage oneNumber = Send(bus, "SetFuelLimits", "40");
        CommandResultMessage missing = Send(bus, "SetHealthLimits");
        CommandResultMessage wrongOrder = Send(bus, "SetTemperatureLimits", "900,850");
        CommandResultMessage outOfRange = Send(bus, "SetFuelLimits", "150,20");

        Assert.All(
            new[] { notNumbers, oneNumber, missing },
            reply =>
            {
                Assert.False(reply.Success);
                Assert.Equal("Invalid limits: type two numbers like 800,850 (warning, then critical).", reply.ResultMessage);
            });
        Assert.False(wrongOrder.Success);
        Assert.Equal("Invalid limits: warning must be lower than critical.", wrongOrder.ResultMessage);
        Assert.False(outOfRange.Success);
        Assert.Equal("Invalid limits: fuel limits must be between 0 and 100%.", outOfRange.ResultMessage);
    }

    // ---------- Alarms on the bus ----------

    [Fact]
    public void WarningCriticalAndClearAreAllPublishedWithTheirSeverity()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);
        List<AlarmRaisedMessage> alarms = new();
        List<AlarmClearedMessage> cleared = new();
        using IDisposable subscription = bus.Subscribe<AlarmRaisedMessage>(alarms.Add);
        using IDisposable clearedSubscription = bus.Subscribe<AlarmClearedMessage>(cleared.Add);

        SetReadings(adapter, 803, 99, 100);
        SetReadings(adapter, 860, 99, 100);
        SetReadings(adapter, 700, 99, 100);

        Assert.Collection(
            alarms,
            alarm =>
            {
                Assert.Equal("Warning", alarm.Severity);
                Assert.Contains("WARNING: Temperature at 803C", alarm.Description);
            },
            alarm =>
            {
                Assert.Equal("Critical", alarm.Severity);
                Assert.Contains("CRITICAL: Temperature at 860C", alarm.Description);
            });
        Assert.All(alarms, alarm => Assert.Equal(ForgeId, alarm.DeviceId));

        // Going back to normal is a separate "alarm cleared" message, not another raised alarm.
        AlarmClearedMessage clear = Assert.Single(cleared);
        Assert.Equal(ForgeId, clear.DeviceId);
        Assert.Equal("Temperature", clear.AlarmName);
        Assert.Equal("FORGE-001:Temperature", clear.AlarmId);
        Assert.Contains("CLEARED: Temperature back to normal at 700C", clear.Description);
    }

    [Fact]
    public void SmokeAlarmIsRaisedAndClearedOnTheBus()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);
        List<AlarmRaisedMessage> alarms = new();
        List<AlarmClearedMessage> cleared = new();
        using IDisposable subscription = bus.Subscribe<AlarmRaisedMessage>(alarms.Add);
        using IDisposable clearedSubscription = bus.Subscribe<AlarmClearedMessage>(cleared.Add);

        SetSmoke(adapter, 165);
        SetSmoke(adapter, 20);

        AlarmRaisedMessage raised = Assert.Single(alarms);
        Assert.Equal("Critical", raised.Severity);
        Assert.Contains("CRITICAL: Smoke at 165 ppm", raised.Description);
        Assert.Equal("Smoke", Assert.Single(cleared).AlarmName);
    }

    [Fact]
    public void AddIronCommandValidAndInvalid()
    {
        RoundTableMessageBus bus = new();
        _ = NewForge(bus);

        CommandResultMessage valid = Send(bus, "AddIron", "4");
        CommandResultMessage notNumber = Send(bus, "AddIron", "abc");
        CommandResultMessage zero = Send(bus, "AddIron", "0");

        Assert.True(valid.Success);
        Assert.Equal("Iron received: 4 units. Stock is now 34 units (850 kg).", valid.ResultMessage);
        Assert.False(notNumber.Success);
        Assert.Equal("Invalid delivery: enter a whole number of units.", notNumber.ResultMessage);
        Assert.False(zero.Success);
        Assert.Equal("Invalid delivery: must be at least 1 unit of iron.", zero.ResultMessage);
    }

    [Fact]
    public void ChamberIronDeliveryIsAddedOnce()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);
        InventoryDeliveryCompletedMessage delivery = new(Guid.NewGuid(), "CHAMBER-001", 5, DateTime.Now);

        bus.Publish(delivery);
        bus.Publish(delivery);
        bus.Publish(new InventoryDeliveryCompletedMessage(Guid.NewGuid(), "LIBRARY-001", 5, DateTime.Now));

        // Started with 30; only the first Chamber delivery counts.
        Assert.Equal("35", IronUnits(adapter));
    }

    [Fact]
    public async Task ChamberConveyorDeliveryRefillsTheForge()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter forge = NewForge(bus);
        ChamberModule chamber = new(bus);

        try
        {
            chamber.Initialize();
            chamber.StartMonitoring();

            // Wait for the Chamber to read its first CSV row (it refuses commands while offline).
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (chamber.GetTelemetry().Status == DeviceStatus.Offline && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            Assert.True(chamber.HandleCommand(new DeviceCommandMessage
            {
                TargetDeviceId = chamber.DeviceId,
                CommandName = "Receive Delivery"
            }).Success);
            Assert.True(chamber.HandleCommand(new DeviceCommandMessage
            {
                TargetDeviceId = chamber.DeviceId,
                CommandName = "Start Conveyor"
            }).Success);
            Assert.True(chamber.ProcessNextDelivery());

            // The Forge started with 30 units; the Chamber delivers 10.
            Assert.Equal("40", IronUnits(forge));
        }
        finally
        {
            chamber.StopMonitoring();
            chamber.HandleCommand(new DeviceCommandMessage
            {
                TargetDeviceId = chamber.DeviceId,
                CommandName = "Stop Conveyor"
            });
        }
    }

    private static string IronUnits(ForgeBusAdapter adapter) =>
        adapter.RunCommand(forge => forge.Iron_units.ToString());

    private static void SetSmoke(ForgeBusAdapter adapter, int smoke)
    {
        adapter.RunCommand(forge =>
        {
            forge.Temperature = 700;
            forge.Fuel_level = 99;
            forge.Equipment_health = 100;
            forge.Smoke_level = smoke;
            forge.CheckStatus();
            return string.Empty;
        });
    }

    [Fact]
    public void LimitCommandThatChangesStatusPublishesAnAlarm()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);
        SetReadings(adapter, 780, 99, 100);
        List<AlarmRaisedMessage> alarms = new();
        using IDisposable subscription = bus.Subscribe<AlarmRaisedMessage>(alarms.Add);

        Send(bus, "SetTemperatureLimits", "750,900");

        AlarmRaisedMessage alarm = Assert.Single(alarms);
        Assert.Equal("Warning", alarm.Severity);
        Assert.Contains("WARNING: Temperature at 780C", alarm.Description);
    }

    [Fact]
    public void ActiveAlarmsShowInTelemetryAndClear()
    {
        RoundTableMessageBus bus = new();
        ForgeBusAdapter adapter = NewForge(bus);

        SetReadings(adapter, 860, 99, 100);
        Assert.Contains(
            adapter.GetTelemetry().Metrics,
            metric => metric.Name == "Active alarms" && metric.Value == "1 (Temperature)");

        SetReadings(adapter, 700, 99, 100);
        Assert.Contains(
            adapter.GetTelemetry().Metrics,
            metric => metric.Name == "Active alarms" && metric.Value == "None");
    }

    // ---------- SQLite ----------

    [Fact]
    public async Task ForgeAlarmsClearsAndCommandsAreSavedInSqlite()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));

        try
        {
            await using SQLiteEventRepository repository =
                new(Path.Combine(directoryPath, "events.db"));
            RoundTableMessageBus bus = new();

            // Same wiring as DashboardForm: every alarm, command and result is queued for SQLite.
            using IDisposable alarmAudit = bus.Subscribe<AlarmRaisedMessage>(alarm => repository.QueueAlarm(alarm));
            using IDisposable clearedAudit = bus.Subscribe<AlarmClearedMessage>(alarm => repository.QueueAlarmCleared(alarm));
            using IDisposable commandAudit = bus.Subscribe<DeviceCommandMessage>(command => repository.QueueCommand(command));
            using IDisposable resultAudit = bus.Subscribe<CommandResultMessage>(result => repository.QueueCommandResult(result));

            ForgeBusAdapter adapter = NewForge(bus);
            SetReadings(adapter, 803, 99, 100);
            SetReadings(adapter, 860, 99, 100);
            SetReadings(adapter, 700, 99, 100);
            Send(bus, "SetFuelLimits", "40,20");
            Send(bus, "SetTarget", "abc");

            await WaitForQueuedEventsAsync(repository);

            IReadOnlyList<EventHistoryRecord> alarms = await repository.GetEventsAsync(
                new(null, null, "Alarm", ForgeId, string.Empty, 50));
            Assert.Contains(alarms, record => record.Status == "Warning" && record.Message.Contains("WARNING: Temperature at 803C"));
            Assert.Contains(alarms, record => record.Status == "Critical" && record.Message.Contains("CRITICAL: Temperature at 860C"));
            Assert.Contains(alarms, record => record.Status == "Cleared" && record.Message.Contains("CLEARED: Temperature back to normal"));

            IReadOnlyList<EventHistoryRecord> commands = await repository.GetEventsAsync(
                new(null, null, "Command", ForgeId, string.Empty, 50));
            Assert.Contains(commands, record => record.Status == "Issued" && record.Message == "SetFuelLimits: Issued: Parameter: 40,20");
            Assert.Contains(commands, record => record.Status == "Succeeded" && record.Message.StartsWith("SetFuelLimits: Succeeded: Fuel limits set"));
            Assert.Contains(commands, record => record.Status == "Failed" && record.Message == "SetTarget: Failed: Invalid temperature: enter a whole number.");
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

    private static async Task WaitForQueuedEventsAsync(SQLiteEventRepository repository)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (repository.PendingEventCount > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(0, repository.PendingEventCount);
    }
}
