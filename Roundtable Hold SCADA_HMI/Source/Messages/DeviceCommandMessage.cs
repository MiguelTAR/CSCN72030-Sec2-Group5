namespace Roundtable_Hold_SCADA_HMI.Source.Messages
{
    public class DeviceCommandMessage
    {
        public string TargetDeviceId { get; set; }
            = string.Empty;

        public string CommandName { get; set; }
            = string.Empty;

        public string? Parameter { get; set; }

        public DateTime Timestamp { get; set; }
            = DateTime.Now;
    }
}