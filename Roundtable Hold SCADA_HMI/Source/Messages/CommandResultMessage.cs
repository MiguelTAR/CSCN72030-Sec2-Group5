namespace Roundtable_Hold_SCADA_HMI.Source.Messages
{
    public class CommandResultMessage
    {
        public string DeviceId { get; set; }
            = string.Empty;

        public string CommandName { get; set; }
            = string.Empty;

        public bool Success { get; set; }

        public string ResultMessage { get; set; }
            = string.Empty;

        public DateTime Timestamp { get; set; }
            = DateTime.Now;
    }
}