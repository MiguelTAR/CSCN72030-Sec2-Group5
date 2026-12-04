
using System;
using System.IO;
using System.Threading;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.GrandHall
{
    public class GrandHallModule : IDeviceModule
    {
        public string DeviceId => "GRANDHALL-001";
        public string DeviceName => "Grand Hall";

        public DeviceStatus Status { get; private set; }
            = DeviceStatus.Offline;

        private string[] records = Array.Empty<string>();
        private int index = 1;
        private System.Threading.Timer? timer;
        private readonly object sync = new object();

        private int occupancy;
        private int lighting;
        private string door = "Closed";
        private string threat = "Low";
        private string connection = "Offline";
        private bool emergency;

        private string? doorOverride;
        private int? lightingOverride;
        private string? threatOverride;
        private bool? emergencyOverride;

        private string summary = "Waiting for data";

        public void Initialize()
        {
            string path = Path.Combine(
                AppContext.BaseDirectory,
                "Source", "GrandHall", "GrandHallData.csv");

            if (File.Exists(path))
            {
                records = File.ReadAllLines(path);
                index = 1;
            }
            else
            {
                summary = "CSV file not found";
                Status = DeviceStatus.Offline;
            }
        }

        public void StartMonitoring()
        {
            StopMonitoring();

            if (records.Length > 1)
            {
                timer = new System.Threading.Timer(ReadData, null, 0, 3000);
            }
        }

        public void StopMonitoring()
        {
            timer?.Dispose();
            timer = null;
        }

        private void ReadData(object? state)
        {
            lock (sync)
            {
                if (records.Length <= 1)
                    return;

                if (index >= records.Length)
                    index = 1;

                string[] data = records[index].Split(',');
                index++;

                if (data.Length != 6 ||
                    !int.TryParse(data[0], out int count) ||
                    !int.TryParse(data[3], out int light) ||
                    !bool.TryParse(data[4], out bool alarm))
                {
                    connection = "Offline";
                    Status = DeviceStatus.Offline;
                    summary = "Invalid CSV data";
                    return;
                }

                occupancy = count;
                door = doorOverride ?? data[1].Trim();
                threat = threatOverride ?? data[2].Trim();
                lighting = lightingOverride ?? light;
                emergency = alarm || (emergencyOverride ?? false);
                connection = data[5].Trim();

                UpdateStatus();
            }
        }

        private void UpdateStatus()
        {
            if (connection == "Offline")
                Status = DeviceStatus.Offline;
            else if (emergency || threat == "High" ||
                     door == "ForcedOpen")
                Status = DeviceStatus.Critical;
            else if (threat == "Medium" ||
                     occupancy > 20 || lighting < 40)
                Status = DeviceStatus.Warning;
            else
                Status = DeviceStatus.Normal;

            summary =
                $"Occupancy: {occupancy}, " +
                $"Door: {door}, " +
                $"Threat: {threat}, " +
                $"Lighting: {lighting}%, " +
                $"Emergency: {emergency}, " +
                $"Connection: {connection}";
        }

        public string GetAlarm()
        {
            lock (sync)
            {
                if (Status == DeviceStatus.Critical)
                    return "CRITICAL: Security or emergency alarm";

                if (Status == DeviceStatus.Warning)
                    return "WARNING: Abnormal Grand Hall condition";

                if (Status == DeviceStatus.Offline)
                    return "OFFLINE: Grand Hall unavailable";

                return "No active alarms";
            }
        }

        public string ExecuteCommand(string command)
        {
            lock (sync)
            {
                if (Status == DeviceStatus.Offline)
                    return "Failure: Grand Hall is offline.";
                if (Status == DeviceStatus.Critical &&
    (command == "Open Door" || command == "Lights Off"))
                {
                    return "Failure: Command blocked during critical conditions.";
                }
                switch (command)
                {
                    case "Open Door":
                        doorOverride = door = "Open";
                        break;

                    case "Close Door":
                        doorOverride = door = "Closed";
                        break;

                    case "Lights On":
                        lightingOverride = lighting = 100;
                        break;

                    case "Lights Off":
                        lightingOverride = lighting = 0;
                        break;

                    case "Activate Alert":
                        threatOverride = threat = "High";
                        break;

                    case "Activate Emergency":
                        emergencyOverride = emergency = true;
                        break;

                    case "Reset Controls":
                        doorOverride = null;
                        lightingOverride = null;
                        threatOverride = null;
                        emergencyOverride = null;
                        ReadData(null);
                        return "Success: Simulation controls reset.";

                    default:
                        return "Failure: Unknown command.";
                }

                UpdateStatus();
                return "Success: " + command + " executed.";
            }
        }

        public DeviceTelemetry GetTelemetry()
        {
            lock (sync)
            {
                return new DeviceTelemetry
                {
                    DeviceId = DeviceId,
                    DeviceName = DeviceName,
                    Status = Status,
                    Summary = summary,
                    Timestamp = DateTime.Now
                };
            }
        }
    }
}
