namespace Roundtable_Hold_SCADA_HMI.Source.Persistence
{
    public sealed record EventHistoryFilter(
        DateTime? FromInclusive,
        DateTime? ToExclusive,
        string EventType,
        string DeviceId,
        string SearchText,
        int Limit = 200);

    public sealed record EventHistoryRecord(
        DateTime Timestamp,
        string Source,
        string Type,
        string Status,
        string Message);

    public sealed record ActiveAlarmRecord(
        string AlarmId,
        string DeviceId,
        string DeviceName,
        DateTime Timestamp,
        string Severity,
        string Message,
        bool IsAcknowledged);

    public sealed record DatabaseStatistics(
        string FilePath,
        long FileSizeBytes,
        long TelemetryRecordCount,
        long AlarmRecordCount,
        long CommandRecordCount)
    {
        public long TotalRecordCount =>
            TelemetryRecordCount + AlarmRecordCount + CommandRecordCount;
    }
}
