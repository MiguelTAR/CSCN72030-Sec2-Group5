using Roundtable_Hold_SCADA_HMI.Source;
using Roundtable_Hold_SCADA_HMI.Source.Chamber;
using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.GrandHall;
using Roundtable_Hold_SCADA_HMI.Source.Library;

namespace Roundtable_Hold_SCADA_HMI
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();

            IMessageBus bus = new RoundTableMessageBus();
            DashboardForm dashboard = new DashboardForm(bus);

            Dashboard devices = new Dashboard();
            string libraryCsvPath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "LibraryData.csv");

            devices.RegisterDevice(new ForgeSystem(bus));
            devices.RegisterDevice(new ChamberModule(bus));
            devices.RegisterDevice(new GideonLibrarySystem(bus, libraryCsvPath));
            devices.RegisterDevice(new GrandHallModule(bus));

            dashboard.Shown += (_, _) => devices.StartMonitoring();
            dashboard.FormClosed += (_, _) => devices.StopMonitoring();

            Application.Run(dashboard);
        }
    }
}