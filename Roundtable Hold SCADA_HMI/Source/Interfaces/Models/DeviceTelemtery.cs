namespace Roundtable_Hold_SCADA_HMI.Source.Models
{
    public class DeviceTelemetry
    {
        // Unique ID of the room or device.
        public string DeviceId { get; set; } =
            string.Empty;

        // Name displayed on the dashboard.
        public string DeviceName { get; set; } =
            string.Empty;

        // Current operating condition.
        public DeviceStatus Status { get; set; } =
            DeviceStatus.Offline;

        // Short readable description of the current values.
        public string Summary { get; set; } =
            string.Empty;

        public IReadOnlyList<TelemetryMetric> Metrics { get; set; } =
            Array.Empty<TelemetryMetric>();

        // Time at which this information was produced.
        public DateTime Timestamp { get; set; } =
            DateTime.Now;
    }

    public sealed record TelemetryMetric(
        string Name,
        string Value,
        string Unit,
        decimal? GaugePercent,
        DeviceStatus Status);
}