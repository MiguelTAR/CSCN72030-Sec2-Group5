using Roundtable_Hold_SCADA_HMI.Source.Communication;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Testing;
namespace Roundtable_Hold_SCADA_HMI;

    
    internal static class Program
    {

        // Windows Forms applications require STAThread.
        [STAThread]
        static void Main()
        {
            // Applies the standard Windows Forms configuration.
            ApplicationConfiguration.Initialize();

            // Opens the dashboard form.
            // The application continues running until the form is closed.
            Application.Run(new DashboardForm());
        }
    }
}

//Creating Message Bus