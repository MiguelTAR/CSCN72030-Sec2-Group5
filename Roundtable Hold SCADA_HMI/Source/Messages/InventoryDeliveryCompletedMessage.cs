namespace Roundtable_Hold_SCADA_HMI.Source.Messages;

public sealed record InventoryDeliveryCompletedMessage(
    Guid DeliveryId,
    string SourceDeviceId,
    int Quantity,
    DateTime Timestamp);
