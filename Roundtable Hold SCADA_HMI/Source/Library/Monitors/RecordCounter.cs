using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;

public sealed class RecordCounter : ILibraryMonitor
{
    public string DeviceId => "LIB-M02";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc) =>
        new(
            DeviceId,
            "Archive records",
            state.RecordCount.ToString(),
            "records",
            DeviceStatus.Normal,
            null,
            timestampUtc);
}
