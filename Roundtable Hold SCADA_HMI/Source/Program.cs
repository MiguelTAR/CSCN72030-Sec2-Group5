using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Testing;

namespace Roundtable_Hold_SCADA_HMI
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();

            IMessageBus bus =
                new RoundTableMessageBus();

            bus.Subscribe<TelemetryUpdatedMessage>(
                message =>
                {
                    Console.WriteLine(
                        $"Received: {message.Telemetry.DeviceName}"
                    );
                }
            );

            MockDevicePublisher publisher =
                new MockDevicePublisher(bus);

            publisher.PublishForgeTelemetry();

            Application.Run(
                new DashboardForm(bus)
            );
        }
    }
}