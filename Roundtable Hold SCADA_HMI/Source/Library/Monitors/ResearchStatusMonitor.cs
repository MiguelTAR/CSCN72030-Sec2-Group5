namespace GideonLibrary.Monitors;

public class ResearchStatusMonitor : ILibraryMonitor
{
    public string DeviceId => "LIB-M06";

    public MonitorReading ReadSample(LibraryState state, DateTime timestampUtc)
    {
        var status = state.ResearchStatus is ResearchActivity.Delayed or ResearchActivity.Suspended
            ? LibraryStatus.Warning : LibraryStatus.Normal;
        return new(DeviceId, "Research activity", state.ResearchStatus.ToString(), "state", status,
            status == LibraryStatus.Normal ? null : $"Research is {state.ResearchStatus}", timestampUtc);
    }
}
