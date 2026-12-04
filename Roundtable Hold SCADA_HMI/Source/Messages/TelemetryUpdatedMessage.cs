using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Messages
{
    /// <summary>
    /// Sent whenever a device produces new telemetry.
    /// </summary>
    public class TelemetryUpdatedMessage
    {
        public DeviceTelemetry Telemetry { get; }

        public TelemetryUpdatedMessage(
            DeviceTelemetry telemetry)
        {
            Telemetry = telemetry;
        }
    }
}