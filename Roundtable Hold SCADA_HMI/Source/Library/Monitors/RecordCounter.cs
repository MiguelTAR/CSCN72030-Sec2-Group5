namespace GideonLibrary.Monitors;

public class RecordCounter : ILibraryMonitor
{
    public string DeviceId => "LIB-M02";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc) =>
        new(DeviceId, "Archive records", state.RecordCount.ToString(), "records",
            LibraryStatus.Normal, null, timestampUtc);
}
