using System.Globalization;

namespace GideonLibrary.Monitors;

public class IntegrityMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M03";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        var value = state.IntegrityPercent;
        var status = value < 70 ? LibraryStatus.Critical
            : value < 90 ? LibraryStatus.Warning : LibraryStatus.Normal;
        var reason = status == LibraryStatus.Normal ? null : $"Knowledge integrity is {value}%";
        return new(DeviceId, "Knowledge integrity", value.ToString("0.##", CultureInfo.InvariantCulture), "%", status, reason, timestampUtc);
    }
}
