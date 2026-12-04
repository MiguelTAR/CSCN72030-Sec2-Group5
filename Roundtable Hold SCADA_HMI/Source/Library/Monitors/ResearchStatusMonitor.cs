using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;

public sealed class ResearchStatusMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M06";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        DeviceStatus status = state.ResearchStatus is ResearchActivity.Delayed or ResearchActivity.Suspended
            ? DeviceStatus.Warning
            : DeviceStatus.Normal;
        string? reason = status == DeviceStatus.Normal
            ? null
            : $"Research is {state.ResearchStatus}";

        return new(
            DeviceId,
            "Research activity",
            state.ResearchStatus.ToString(),
            "state",
            status,
            reason,
            timestampUtc);
    }
}
