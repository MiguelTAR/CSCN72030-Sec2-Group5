namespace Roundtable_Hold_SCADA_HMI.Source.Models;

internal static class SmokeThresholds
{
    public const int WarningPpm = 80;
    public const int CriticalPpm = 150;

    public static DeviceStatus GetStatus(int smokeLevelPpm) =>
        smokeLevelPpm >= CriticalPpm
            ? DeviceStatus.Critical
            : smokeLevelPpm > WarningPpm
                ? DeviceStatus.Warning
                : DeviceStatus.Normal;
}
