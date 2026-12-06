using Roundtable_Hold_SCADA_HMI.Source;
using Roundtable_Hold_SCADA_HMI.Source.Chamber;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.GrandHall;
using Roundtable_Hold_SCADA_HMI.Source.Library;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Persistence;

namespace Roundtable_Hold_SCADA_HMI
{
    internal static class Program
    {
        [STAThread]
        static async Task Main()
        {
            ApplicationConfiguration.Initialize();

            IMessageBus bus = new RoundTableMessageBus();
            string dataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RoundtableHold");
            string databasePath = Path.Combine(dataDirectory, "events.db");
            await using SQLiteEventRepository eventRepository =
                new(databasePath);
            DashboardForm dashboard = new DashboardForm(bus, eventRepository);

            Dashboard devices = new Dashboard();
            string libraryCsvPath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "LibraryData.csv");

            // forge-original-test: run the original forge-system Forge code
            // through a small adapter that connects it to the message bus.
            devices.RegisterDevice(new ForgeBusAdapter(bus));
            // Fia's Chamber (master's newer version): sends iron deliveries to the Forge.
            // Its commands (Receive Delivery, Start/Stop Conveyor, door, lights)
            // come from the dashboard through the bus and its reply goes back the same way.
            ChamberModule chamber = new(bus);
            devices.RegisterDevice(chamber);
            bus.Subscribe<DeviceCommandMessage>(command =>
            {
                if (command.TargetDeviceId != chamber.DeviceId)
                {
                    return;
                }

                CommandResultMessage result = chamber.HandleCommand(command);
                result.CommandName = command.CommandName;
                bus.Publish(result);
            });
            devices.RegisterDevice(new GideonLibrarySystem(bus, libraryCsvPath));
            devices.RegisterDevice(new GrandHallModule(bus));

            dashboard.Shown += (_, _) => devices.StartMonitoring();
            dashboard.FormClosed += (_, _) => devices.StopMonitoring();

            Application.Run(dashboard);
        }
    }
}