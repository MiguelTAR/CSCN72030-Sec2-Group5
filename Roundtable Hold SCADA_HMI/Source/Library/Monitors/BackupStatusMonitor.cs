namespace GideonLibrary.Monitors;

public class BackupStatusMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M05";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        var status = state.BackupStatus switch
        {
            BackupCondition.Failed => LibraryStatus.Critical,
            BackupCondition.Outdated or BackupCondition.None => LibraryStatus.Warning,
            _ => LibraryStatus.Normal
        };
        return new(DeviceId, "Backup status", state.BackupStatus.ToString(), "state", status,
            status == LibraryStatus.Normal ? null : $"Backup status: {state.BackupStatus}", timestampUtc);
    }
}
