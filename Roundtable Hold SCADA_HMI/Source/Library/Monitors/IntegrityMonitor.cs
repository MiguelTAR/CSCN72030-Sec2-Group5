using System.Globalization;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;

public sealed class IntegrityMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M03";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        decimal value = state.IntegrityPercent;
        DeviceStatus status = value < 70
            ? DeviceStatus.Critical
            : value < 90
                ? DeviceStatus.Warning
                : DeviceStatus.Normal;
        string? reason = status == DeviceStatus.Normal
            ? null
            : $"Knowledge integrity is {value}%";

        return new(
            DeviceId,
            "Knowledge integrity",
            value.ToString("0.##", CultureInfo.InvariantCulture),
            "%",
            status,
            reason,
            timestampUtc);
    }
}
