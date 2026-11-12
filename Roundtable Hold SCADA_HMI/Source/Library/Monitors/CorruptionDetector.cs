namespace GideonLibrary.Monitors;

public class CorruptionDetector : ILibraryMonitor
{
    public string DeviceId => "LIB-M04";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        decimal fraction = state.RecordCount == 0 ? 0
            : 100m * state.CorruptedCount / state.RecordCount;
        var status = fraction >= 5 ? LibraryStatus.Critical
            : fraction >= 1 ? LibraryStatus.Warning : LibraryStatus.Normal;
        var reason = status == LibraryStatus.Normal ? null
            : $"{state.CorruptedCount} corrupted records ({fraction:0.##}% of archive)";
        return new(DeviceId, "Corrupted records", state.CorruptedCount.ToString(), "records",
            status, reason, timestampUtc);
    }
}
