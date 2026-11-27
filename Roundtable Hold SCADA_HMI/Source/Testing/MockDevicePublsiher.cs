using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Testing
{
    public class MockDevicePublisher
    {
        private readonly IMessageBus _messageBus;

        public MockDevicePublisher(
            IMessageBus messageBus)
        {
            _messageBus = messageBus;
        }

        public void PublishForgeTelemetry()
        {
            DeviceTelemetry telemetry =
                new DeviceTelemetry
                {
                    DeviceId = "FORGE-001",
                    DeviceName = "Forge System",
                    Status = DeviceStatus.Normal,
                    Summary =
                        "Temperature: 782°C | Fuel: 68%",
                    Timestamp = DateTime.Now
                };

            _messageBus.Publish(
                new TelemetryUpdatedMessage(
                    telemetry
                )
            );
        }
    }
}