using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Library;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace RoundtableHold.Tests;

public sealed class LibrarySystemTests : IDisposable
{
    private readonly string path = Path.GetTempFileName();
    private readonly RoundTableMessageBus bus = new();

    private GideonLibrarySystem Start(string initial, params string[] updates)
    {
        File.WriteAllLines(path, [LibraryCsvTests.Header, initial, .. updates]);
        var library = new GideonLibrarySystem(bus, path);
        library.Initialize();
        library.Tick();
        return library;
    }

    public void Dispose() => File.Delete(path);

    [Fact]
    public void BadUpdateKeepsLastGoodRecordCountUntilRecovery()
    {
        var library = Start(LibraryCsvTests.Initial, "UPDATE,broken", LibraryCsvTests.Update);
        var offline = library.Tick();
        Assert.True(offline.IsStale);
        Assert.Equal(DeviceStatus.Offline, offline.Status);
        Assert.Equal("100", offline.Readings.Single(r => r.DeviceId == "LIB-M02").Value);
        var recovered = library.Tick();
        Assert.False(recovered.IsStale);
        Assert.Equal("101", recovered.Readings.Single(r => r.DeviceId == "LIB-M02").Value);
    }

    [Fact]
    public void ArchiveWarningIsRaisedOnceAndClearedWhenCapacityDrops()
    {
        var raised = new List<AlarmRaisedMessage>();
        var cleared = new List<AlarmClearedMessage>();
        using var raises = bus.Subscribe<AlarmRaisedMessage>(raised.Add);
        using var clears = bus.Subscribe<AlarmClearedMessage>(cleared.Add);
        var library = Start(LibraryCsvTests.Initial,
            "UPDATE,0,0,30,0,Active,Successful,true,20",
            LibraryCsvTests.Update,
            "UPDATE,0,0,-5,0,Active,Successful,true,20");
        library.Tick();
        library.Tick();
        Assert.Equal("LIB-M01|Warning", Assert.Single(raised).AlarmId);
        Assert.Empty(cleared);
        library.Tick();
        Assert.Equal("LIB-M01|Warning", Assert.Single(cleared).AlarmId);
    }

    [Fact]
    public void OfflineLibraryKeepsDoorClosed()
    {
        var library = Start(LibraryCsvTests.Initial, "UPDATE,0,0,0,0,Active,Successful,false,20");
        library.Tick();
        var result = library.HandleCommand(new DeviceCommandMessage { TargetDeviceId = library.DeviceId, CommandName = "Open Door" });
        Assert.False(result.Success);
        Assert.Contains("offline", result.ResultMessage);
        Assert.Equal("Closed", library.GetTelemetry().Metrics.Single(m => m.Name == "Door").Value);
    }

    [Fact]
    public void UnknownCommandLeavesDoorAndLightingUnchanged()
    {
        var library = Start(LibraryCsvTests.Initial, LibraryCsvTests.Update);
        var before = library.GetTelemetry();
        var result = library.HandleCommand(new DeviceCommandMessage { TargetDeviceId = library.DeviceId, CommandName = "Unknown action" });
        Assert.False(result.Success);
        Assert.Contains("Unknown Library command", result.ResultMessage);
        var after = library.GetTelemetry();
        foreach (string name in new[] { "Door", "Lighting" })
            Assert.Equal(before.Metrics.Single(m => m.Name == name).Value, after.Metrics.Single(m => m.Name == name).Value);
    }

    [Fact]
    public void LosingInputDoesNotClearAnActiveArchiveAlarm()
    {
        var cleared = new List<AlarmClearedMessage>();
        using var subscription = bus.Subscribe<AlarmClearedMessage>(cleared.Add);
        var library = Start(LibraryCsvTests.Initial,
            "UPDATE,0,0,30,0,Active,Successful,true,20",
            "UPDATE,0,0,0,0,Active,Successful,false,20",
            "UPDATE,0,0,-5,0,Active,Successful,true,20");
        library.Tick();
        Assert.True(library.Tick().IsStale);
        Assert.Empty(cleared);
        library.Tick();
        Assert.Equal("LIB-M01|Warning", Assert.Single(cleared).AlarmId);
    }

    [Fact]
    public void OfflineMonitorValuesKeepTheirLastReadingAndShowOffline()
    {
        var library = Start(LibraryCsvTests.Initial, "UPDATE,0,0,0,0,Active,Successful,false,20");
        library.Tick();
        var telemetry = library.GetTelemetry();
        foreach (var reading in library.Current.Readings)
        {
            var metric = telemetry.Metrics.Single(m => m.Name == reading.Name);
            Assert.Equal(reading.Value, metric.Value);
            Assert.Equal(DeviceStatus.Offline, metric.Status);
        }
    }

    [Fact]
    public void SmokeIsUnavailableUntilThereIsAReading()
    {
        var library = new GideonLibrarySystem(bus, path);
        var telemetry = library.GetTelemetry();
        Assert.Contains("Smoke: Unavailable", telemetry.Summary);
        Assert.Equal("Unavailable", telemetry.Metrics.Single(m => m.Name == "Smoke status").Value);
        var level = telemetry.Metrics.Single(m => m.Name == "Smoke level");
        Assert.Equal("Unavailable", level.Value);
        Assert.Equal(string.Empty, level.Unit);
    }

    [Fact]
    public void DoorCommandsWorkAgainAfterLibraryInputRecovers()
    {
        var library = Start(LibraryCsvTests.Initial,
            "UPDATE,0,0,0,0,Active,Successful,false,20",
            LibraryCsvTests.Update);
        var command = new DeviceCommandMessage
        {
            TargetDeviceId = library.DeviceId,
            CommandName = "Open Door"
        };

        Assert.True(library.Tick().IsStale);
        Assert.False(library.HandleCommand(command).Success);

        Assert.False(library.Tick().IsStale);
        var result = library.HandleCommand(command);
        Assert.True(result.Success);
        Assert.Equal("Door opened.", result.ResultMessage);
        Assert.Equal("Open", library.GetTelemetry().Metrics.Single(metric => metric.Name == "Door").Value);
    }
}
