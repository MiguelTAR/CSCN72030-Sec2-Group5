namespace Roundtable_Hold_SCADA_HMI.Source.Messages
{
    public class AlarmRaisedMessage
    {
        public string AlarmId { get; set; }
            = string.Empty;

        public string DeviceId { get; set; }
            = string.Empty;

        public string DeviceName { get; set; }
            = string.Empty;

        public string Severity { get; set; }
            = string.Empty;

        public string Description { get; set; }
            = string.Empty;

        public DateTime Timestamp { get; set; }
            = DateTime.Now;
    }
}