using Roundtable_Hold_SCADA_HMI.Source.Library;
using Roundtable_Hold_SCADA_HMI.Source.Library.Monitors;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace RoundtableHold.Tests;

public sealed class LibraryMonitorTests
{
    private static readonly LibraryState Healthy = new(100, 0, 50, 100, ResearchActivity.Active, BackupCondition.Successful);

    [Theory]
    [InlineData(79, DeviceStatus.Normal)]
    [InlineData(80, DeviceStatus.Warning)]
    [InlineData(94, DeviceStatus.Warning)]
    [InlineData(95, DeviceStatus.Critical)]
    public void CapacityReportsExpectedStatus(int capacity, DeviceStatus expected)
    {
        var state = Healthy with { CapacityPercent = capacity };
        var reading = new ArchiveCapacityMonitor().ReadSample(state, DateTime.UtcNow);
        Assert.Equal(expected, reading.Status);
    }
}
