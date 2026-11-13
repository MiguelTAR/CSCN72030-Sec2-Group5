using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Interfaces
{
    public interface IDeviceModule
    {
        // Unique module ID, such as FORGE-001.
        string DeviceId { get; }

        // User-friendly name shown on the dashboard.
        string DeviceName { get; }

        // Current status: Offline, Normal, Warning or Critical.
        DeviceStatus Status { get; }

        // Returns the latest information for the dashboard.
        DeviceTelemetry GetTelemetry();

        // Prepares the module before monitoring begins.
        void Initialize();

        // Starts reading or generating changing data.
        void StartMonitoring();

        // Stops monitoring the module.
        void StopMonitoring();
    }
}