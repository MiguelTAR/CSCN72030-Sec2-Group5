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
        private int index = 0;
        private System.Threading.Timer? timer;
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
                timer = new System.Threading.Timer(
                    ReadData, null, 0, 3000);
            }
        }

        public void StopMonitoring()
        {
            timer?.Dispose();
            timer = null;
        }

        private void ReadData(object? state)
        {
            if (records.Length <= 1)
                return;

            if (index >= records.Length)
                index = 1;

            string[] data = records[index].Split(',');
            index++;

            if (data.Length != 6 ||
                !int.TryParse(data[0], out int occupancy) ||
                !int.TryParse(data[3], out int lighting) ||
                !bool.TryParse(data[4], out bool emergency))
            {
                Status = DeviceStatus.Offline;
                summary = "Invalid CSV data";
                return;
            }

            string door = data[1].Trim();
            string threat = data[2].Trim();
            string connection = data[5].Trim();

            if (connection == "Offline")
            {
                Status = DeviceStatus.Offline;
            }
            else if (emergency || threat == "High" ||
                     door == "ForcedOpen")
            {
                Status = DeviceStatus.Critical;
            }
            else if (threat == "Medium" ||
                     occupancy > 20 || lighting < 40)
            {
                Status = DeviceStatus.Warning;
            }
            else
            {
                Status = DeviceStatus.Normal;
            }

            summary =
                $"Occupancy: {occupancy}, " +
                $"Door: {door}, " +
                $"Threat: {threat}, " +
                $"Lighting: {lighting}%, " +
                $"Emergency: {emergency}, " +
                $"Connection: {connection}";
        }

        public DeviceTelemetry GetTelemetry()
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