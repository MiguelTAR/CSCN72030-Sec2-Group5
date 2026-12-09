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
}
