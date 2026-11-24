using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source
{
    public class Dashboard
    {
        // Stores every room module registered with the dashboard.
        private readonly List<IDeviceModule> _devices;

        public Dashboard()
        {
            // Create an empty device list when the dashboard starts.
            _devices = new List<IDeviceModule>();
        }

        // Allows other classes to view the registered modules
        // without allowing them to replace or directly modify the list.
        public IReadOnlyList<IDeviceModule> Devices
        {
            get
            {
                return _devices.AsReadOnly();
            }
        }

        // Registers a room module with the dashboard.
        public void RegisterDevice(IDeviceModule device)
        {
            // Prevent a null object from being registered.
            if (device == null)
            {
                throw new ArgumentNullException(nameof(device));
            }

            // Check whether another module already uses this ID.
            bool deviceAlreadyRegistered = _devices.Any(
                existingDevice =>
                    existingDevice.DeviceId == device.DeviceId
            );

            if (deviceAlreadyRegistered)
            {
                throw new InvalidOperationException(
                    $"Device {device.DeviceId} is already registered."
                );
            }

            // Add the module to the collection.
            _devices.Add(device);

            // Prepare the module for monitoring.
            device.Initialize();
        }

        // Starts monitoring on all registered modules.
        public void StartMonitoring()
        {
            foreach (IDeviceModule device in _devices)
            {
                device.StartMonitoring();
            }
        }

        // Stops monitoring on all registered modules.
        public void StopMonitoring()
        {
            foreach (IDeviceModule device in _devices)
            {
                device.StopMonitoring();
            }
        }

        // Collects the latest telemetry from every module.
        public List<DeviceTelemetry> GetAllTelemetry()
        {
            List<DeviceTelemetry> telemetryResults =
                new List<DeviceTelemetry>();

            foreach (IDeviceModule device in _devices)
            {
                DeviceTelemetry telemetry =
                    device.GetTelemetry();

                telemetryResults.Add(telemetry);
            }

            return telemetryResults;
        }
    }
}