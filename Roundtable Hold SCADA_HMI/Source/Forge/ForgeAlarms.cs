namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

internal sealed class ForgeAlarms
{
    public List<string> AlarmList { get; } = new();

    public void RaiseAlarm(string message)
    {
        AlarmList.Add($"{DateTime.Now}: {message}");
    }
}
