using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Models;          //sep namspace

namespace Roundtable_Hold_SCADA_HMI.Source.Devices      //curent namespac
{
	public enum RecoveryStatus
	{
		NotStarted,
		InProgress,
		Completed,
		Interrupted
	}

	public enum AccessStatus
	{
		Open,
		Closed,
		Restricted,
		Locked
	}
	public class FiaChamberSystem : IDeviceModule
	{
		public string DeviceId { get; } = "CHAMBER-001";    //gpt 
		public string DeviceName { get; } = "Fia's Chamber";

		public DeviceStatus Status { get; private set; }
			= DeviceStatus.Offline;

		public int OccupancyCount { get; private set; } = 0;
		public int MaximumOccupancy { get; private set; } = 5;

		public double ChamberTemperature { get; private set; } = 25;
		public double TargetTemperature { get; private set; } = 23;

		public double Humidity { get; private set; } = 1;
		public double TargetHumidity { get; private set; } = 50;
		public double RecoveryProgress { get; private set; } = 0;
		public double VitalityLevel { get; private set; } = 0;

		public RecoveryStatus CurrentRecoveryStatus { get; private set; }
			= RecoveryStatus.NotStarted;

		public AccessStatus CurrentAccessStatus { get; private set; }
			= AccessStatus.Closed;


		public DeviceTelemetry GetTelemetry()
		{
			return new DeviceTelemetry
			{
				DeviceId = this.DeviceId,
				DeviceName = this.DeviceName,
				Status = this.Status,
				Summary = "Chamber monitoring has not started.",
				Timestamp = System.DateTime.Now
			};
		}
	}
}