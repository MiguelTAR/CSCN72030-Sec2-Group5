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
            

            MockDevicePublisher publisher =
    new MockDevicePublisher(bus);

            DashboardForm dashboard =
                new DashboardForm(bus);

            publisher.PublishForgeTelemetry();

            Application.Run(
                dashboard
            );

        }
    }
}