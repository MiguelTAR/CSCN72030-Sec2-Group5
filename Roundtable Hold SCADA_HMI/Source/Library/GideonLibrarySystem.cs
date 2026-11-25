using GideonLibrary.Monitors;

namespace GideonLibrary;

// Coordinates the six Library monitors using one CSV row per tick.
public class GideonLibrarySystem
{
    private readonly LibraryCsvSource csv;
    private LibraryState? state;
    private DateTime? lastGoodUtc;

    public IReadOnlyList<ILibraryMonitor> Monitors { get; } = Array.AsReadOnly<ILibraryMonitor>(
        new ILibraryMonitor[]
        {
            new ArchiveCapacityMonitor(), new RecordCounter(), new IntegrityMonitor(),
            new CorruptionDetector(), new BackupStatusMonitor(), new ResearchStatusMonitor()
        });

    public LibrarySnapshot Current { get; private set; } =
        new(null, true, LibraryStatus.Offline, Array.Empty<MonitorReading>(),
            new[] { "No Library data has been read yet." });

    public GideonLibrarySystem(string csvPath)
    {
        csv = new LibraryCsvSource(csvPath);
    }

    // Call once each time the team's polling timer runs.
    public LibrarySnapshot Tick()
    {
        if (!csv.TryReadNext(out var frame, out var isInitial, out var error))
            return Offline(error);

        if (frame is null || !frame.SourceAvailable)
        {
            if (isInitial) csv.ResetInitialization();
            return Offline("Library input is unavailable.");
        }

        LibraryState next;
        try
        {
            next = isInitial || state is null
                ? new(frame.RecordValue, frame.CorruptedValue, frame.CapacityValue,
                    frame.IntegrityValue, frame.ResearchStatus, frame.BackupStatus)
                : new(checked(state.RecordCount + frame.RecordValue),
                    checked(state.CorruptedCount + frame.CorruptedValue),
                    state.CapacityPercent + frame.CapacityValue,
                    state.IntegrityPercent + frame.IntegrityValue,
                    frame.ResearchStatus, frame.BackupStatus);
        }
        catch (OverflowException)
        {
            if (isInitial) csv.ResetInitialization();
            return Offline("Library numeric value is too large.");
        }

        if (next.RecordCount < 0 || next.CorruptedCount < 0
            || next.CorruptedCount > next.RecordCount
            || next.CapacityPercent is < 0 or > 100
            || next.IntegrityPercent is < 0 or > 100)
        {
            if (isInitial) csv.ResetInitialization();
            return Offline("Invalid Library counts or percentages in CSV.");
        }

        state = next;
        lastGoodUtc = DateTime.UtcNow;
        var readings = Monitors.Select(m => m.ReadSample(state, lastGoodUtc.Value)).ToArray();
        var alarmDetails = readings.Where(r => r.Reason != null)
            .Select(r => new LibraryAlarm(r.DeviceId, r.Status, r.Reason!, r.TimestampUtc))
            .ToArray();
        var alarms = alarmDetails.Select(a => a.Message).ToArray();
        var overall = readings.Max(r => r.Status);
        Current = new(lastGoodUtc, false, overall, Array.AsReadOnly(readings), Array.AsReadOnly(alarms))
        {
            AlarmDetails = Array.AsReadOnly(alarmDetails)
        };
        return Current;
    }

    private LibrarySnapshot Offline(string reason)
    {
        // Keep the last good readings, but mark them as old data.
        Current = new(lastGoodUtc, true, LibraryStatus.Offline, Current.Readings,
            new[] { reason })
        {
            AlarmDetails = new[] { new LibraryAlarm("LIB-SOURCE", LibraryStatus.Offline,
                reason, DateTime.UtcNow) }
        };
        return Current;
    }
}
