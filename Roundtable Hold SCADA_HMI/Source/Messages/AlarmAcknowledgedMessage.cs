namespace Roundtable_Hold_SCADA_HMI.Source.Messages;

public sealed record AlarmAcknowledgedMessage(
    string AlarmId,
    string DeviceId,
    DateTime Timestamp);
