namespace Roundtable_Hold_SCADA_HMI.Source.Messages;

public sealed record AlarmClearedMessage(
    string DeviceId,
    string DeviceName,
    string AlarmName,
    string Description,
    DateTime Timestamp,
    string AlarmId = "");
