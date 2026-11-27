using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;

public sealed class CorruptionDetector : ILibraryMonitor
{
    public string DeviceId => "LIB-M04";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        decimal fraction = state.RecordCount == 0
            ? 0
            : 100m * state.CorruptedCount / state.RecordCount;
        DeviceStatus status = fraction >= 5
            ? DeviceStatus.Critical
            : fraction >= 1
                ? DeviceStatus.Warning
                : DeviceStatus.Normal;
        string? reason = status == DeviceStatus.Normal
            ? null
            : $"{state.CorruptedCount} corrupted records ({fraction:0.##}% of archive)";

        return new(
            DeviceId,
            "Corrupted records",
            state.CorruptedCount.ToString(),
            "records",
            status,
            reason,
            timestampUtc);
    }
}
