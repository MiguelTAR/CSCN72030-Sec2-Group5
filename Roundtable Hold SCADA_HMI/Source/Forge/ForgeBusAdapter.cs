using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

// TEST ADAPTER (forge-original-test branch only).
// Runs the original forge-system ForgeSystem code unchanged and connects it
// to master's message bus, so it can be tested inside the current dashboard.
// The adapter only does three things the original code did not do itself:
//   1. drives ReadNextRow() on a 3-second timer,
//   2. publishes each reading as a TelemetryUpdatedMessage,
//   3. publishes any new entries in ForgeAlarms as AlarmRaisedMessage.
internal sealed class ForgeBusAdapter : IDeviceModule
{
    private readonly IMessageBus _messageBus;
    private readonly ForgeSystem _forge = new();
    private readonly object _sync = new();
    private System.Threading.Timer? _timer;
    private int _alarmsPublished;

    public ForgeBusAdapter(IMessageBus messageBus)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
    }

    public string DeviceId => _forge.DeviceId;
    public string DeviceName => _forge.DeviceName;

    public DeviceStatus Status
    {
        get
        {
            lock (_sync)
            {
                return _forge.Status;
            }
        }
    }

    public DeviceTelemetry GetTelemetry()
    {
        lock (_sync)
        {
            return _forge.GetTelemetry();
        }
    }

    public void Initialize()
    {
        lock (_sync)
        {
            _forge.Initialize();
            _alarmsPublished = _forge.Alarms.Alarm_list.Count;
        }

        Publish();
    }

    public void StartMonitoring()
    {
        StopMonitoring();

        lock (_sync)
        {
            _forge.StartMonitoring();
        }

        _timer = new System.Threading.Timer(
            _ => Tick(),
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(3));
    }

    public void StopMonitoring()
    {
        _timer?.Dispose();
        _timer = null;

        lock (_sync)
        {
            _forge.StopMonitoring();
        }
    }

    // Runs one of the original ForgeCommands (StartProduction, ResetEmergency,
    // AdjustTemperature, ...) safely and publishes the updated state.
    public string RunCommand(Func<ForgeSystem, string> command)
    {
        string result;
        lock (_sync)
        {
            result = command(_forge);
        }

        Publish();
        return result;
    }

    private void Tick()
    {
        lock (_sync)
        {
            _forge.ReadNextRow();
        }

        Publish();
    }

    private void Publish()
    {
        DeviceTelemetry telemetry;
        string[] newAlarms;

        lock (_sync)
        {
            telemetry = _forge.GetTelemetry();
            List<string> alarms = _forge.Alarms.Alarm_list;
            newAlarms = alarms.Skip(_alarmsPublished).ToArray();
            _alarmsPublished = alarms.Count;
        }

        _messageBus.Publish(new TelemetryUpdatedMessage(telemetry));

        foreach (string alarm in newAlarms)
        {
            _messageBus.Publish(new AlarmRaisedMessage
            {
                DeviceId = telemetry.DeviceId,
                DeviceName = telemetry.DeviceName,
                Severity = DeviceStatus.Critical.ToString(),
                Description = alarm,
                Timestamp = DateTime.Now
            });
        }
    }
}
