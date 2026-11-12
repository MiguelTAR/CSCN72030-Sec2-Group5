using System.Globalization;

namespace GideonLibrary.Monitors;

public class ArchiveCapacityMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M01";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        var value = state.CapacityPercent;
        var status = value >= 95 ? LibraryStatus.Critical
            : value >= 80 ? LibraryStatus.Warning : LibraryStatus.Normal;
        var reason = status == LibraryStatus.Normal ? null : $"Archive is {value}% full";
        return new(DeviceId, "Archive capacity", value.ToString("0.##", CultureInfo.InvariantCulture), "%", status, reason, timestampUtc);
    }
}
