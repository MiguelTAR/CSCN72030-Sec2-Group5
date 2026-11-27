using System.Globalization;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;

public sealed class ArchiveCapacityMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M01";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        decimal value = state.CapacityPercent;
        DeviceStatus status = value >= 95
            ? DeviceStatus.Critical
            : value >= 80
                ? DeviceStatus.Warning
                : DeviceStatus.Normal;
        string? reason = status == DeviceStatus.Normal
            ? null
            : $"Archive is {value}% full";

        return new(
            DeviceId,
            "Archive capacity",
            value.ToString("0.##", CultureInfo.InvariantCulture),
            "%",
            status,
            reason,
            timestampUtc);
    }
}
