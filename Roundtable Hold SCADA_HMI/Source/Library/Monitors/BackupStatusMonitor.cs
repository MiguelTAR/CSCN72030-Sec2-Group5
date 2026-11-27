using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;

public sealed class BackupStatusMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M05";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        DeviceStatus status = state.BackupStatus switch
        {
            BackupCondition.Failed => DeviceStatus.Critical,
            BackupCondition.Outdated or BackupCondition.None => DeviceStatus.Warning,
            _ => DeviceStatus.Normal
        };
        string? reason = status == DeviceStatus.Normal
            ? null
            : $"Backup status: {state.BackupStatus}";

        return new(
            DeviceId,
            "Backup status",
            state.BackupStatus.ToString(),
            "state",
            status,
            reason,
            timestampUtc);
    }
}
