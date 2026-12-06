using Roundtable_Hold_SCADA_HMI.Source;
using Roundtable_Hold_SCADA_HMI.Source.Chamber;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.GrandHall;
using Roundtable_Hold_SCADA_HMI.Source.Library;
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
            SQLiteEventRepositoryOptions databaseOptions = new()
            {
                BackupDirectory = Path.Combine(dataDirectory, "Database", "backup"),
                EventRetention = TimeSpan.FromDays(30),
                BackupRetention = TimeSpan.FromDays(30),
                BackupInterval = TimeSpan.FromDays(7),
                MaintenanceInterval = TimeSpan.FromDays(1)
            };
            await using SQLiteEventRepository eventRepository =
                new(databasePath, databaseOptions);
            DashboardForm dashboard = new DashboardForm(bus, eventRepository);

            // forge-original-test: this branch's own Forge (not master's), connected
            // to the bus and the command router through ForgeBusAdapter.
            ForgeBusAdapter forge = new(bus);
            ChamberModule chamber = new(bus);
            string libraryCsvPath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "LibraryData.csv");
            GideonLibrarySystem library = new(bus, libraryCsvPath);
            GrandHallModule grandHall = new(bus);
            using DeviceCommandRouter commandRouter =
                new(bus, [forge, chamber, library, grandHall]);

            Dashboard devices = new Dashboard();

            devices.RegisterDevice(forge);
            devices.RegisterDevice(chamber);
            devices.RegisterDevice(library);
            devices.RegisterDevice(grandHall);

            dashboard.Shown += (_, _) => devices.StartMonitoring();
            dashboard.FormClosed += (_, _) => devices.StopMonitoring();

            Application.Run(dashboard);
        }
    }
}