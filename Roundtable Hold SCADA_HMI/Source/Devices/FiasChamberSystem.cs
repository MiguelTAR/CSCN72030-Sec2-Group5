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

		private string[] _dataLines = Array.Empty<string>();
		private int _nextRowIndex = 1; // Row 0 contains column names.
		private string _summary = "Chamber monitoring has not started.";

		public void Initialize()
		{
			Status = DeviceStatus.Offline;
			_dataLines = Array.Empty<string>();
			_nextRowIndex = 1;

			string filePath = Path.Combine(
				AppContext.BaseDirectory,
				"Data",
				"ChamberData.csv"
			);

			try
			{
				if (!File.Exists(filePath))
				{
					_summary = "Chamber data file is missing.";
					return;
				}

				string[] lines = File.ReadAllLines(filePath);

				if (lines.Length < 2)
				{
					_summary = "Chamber data file has no readings.";
					return;
				}

				const string expectedHeader =
					"Timestamp,Occupancy,Temperature,Humidity," +
					"RecoveryProgress,Vitality,RecoveryStatus,AccessStatus";

				if (lines[0].Trim() != expectedHeader)
				{
					_summary = "Chamber data file has incorrect column names.";
					return;
				}

				_dataLines = lines;
				_summary = "Data file loaded. Waiting for the first reading.";
			}
			catch (IOException ex)
			{
				_summary = $"Could not read chamber data: {ex.Message}";
			}
			catch (UnauthorizedAccessException)
			{
				_summary = "Permission denied when opening chamber data.";
			}
		}

		public DeviceTelemetry GetTelemetry()
		{
			return new DeviceTelemetry
			{
				DeviceId = this.DeviceId,
				DeviceName = this.DeviceName,
				Status = this.Status,
				Summary = "_summary",
				Timestamp = System.DateTime.Now
			};
		}
	}
}