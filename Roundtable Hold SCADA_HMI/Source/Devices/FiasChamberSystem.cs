using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Models;          //sep namspace
using System.Globalization;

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

		public void ReadData()
		{
			if (_dataLines.Length < 2)
			{
				Status = DeviceStatus.Offline;
				_summary = "No chamber data loaded. Initialize the module first.";
				return;
			}

			// Return to the first data row after the final row.
			if (_nextRowIndex >= _dataLines.Length)
			{
				_nextRowIndex = 1;
			}

			int currentRow = _nextRowIndex;
			string[] values = _dataLines[_nextRowIndex].Split(',');
			_nextRowIndex++;

			if (values.Length != 8)
			{
				Status = DeviceStatus.Offline;
				_summary = $"CSV line {currentRow + 1}: expected 8 values.";
				return;
			}

			// Remove surrounding spaces from each value.
			for (int i = 0; i < values.Length; i++)
			{
				values[i] = values[i].Trim();
			}

			var culture = CultureInfo.InvariantCulture;

			// Parse into temporary variables before changing chamber state.
			bool valid =
				DateTime.TryParseExact(
					values[0], "HH:mm:ss", culture,
					DateTimeStyles.None, out _) &&
				int.TryParse(
					values[1], NumberStyles.Integer, culture,
					out int occupancy) &&
				double.TryParse(
					values[2], NumberStyles.Float, culture,
					out double temperature) &&
				double.TryParse(
					values[3], NumberStyles.Float, culture,
					out double humidity) &&
				double.TryParse(
					values[4], NumberStyles.Float, culture,
					out double progress) &&
				double.TryParse(
					values[5], NumberStyles.Float, culture,
					out double vitality) &&
				Enum.TryParse<RecoveryStatus>(
					values[6], true, out var recovery) &&
				Enum.IsDefined(typeof(RecoveryStatus), recovery) &&
				Enum.TryParse<AccessStatus>(
					values[7], true, out var access) &&
				Enum.IsDefined(typeof(AccessStatus), access);

			if (!valid)
			{
				Status = DeviceStatus.Offline;
				_summary = $"CSV line {currentRow + 1}: invalid data.";
				return;
			}

			// These variables are assigned again here because parsing above
			// uses short-circuit evaluation.
			occupancy = int.Parse(values[1], culture);
			temperature = double.Parse(values[2], culture);
			humidity = double.Parse(values[3], culture);
			progress = double.Parse(values[4], culture);
			vitality = double.Parse(values[5], culture);
			recovery = Enum.Parse<RecoveryStatus>(values[6], true);
			access = Enum.Parse<AccessStatus>(values[7], true);

			bool validRanges =
				occupancy >= 0 &&
				!double.IsNaN(temperature) &&
				!double.IsInfinity(temperature) &&
				humidity >= 0 && humidity <= 100 &&
				progress >= 0 && progress <= 100 &&
				vitality >= 0 && vitality <= 100;

			if (!validRanges)
			{
				Status = DeviceStatus.Offline;
				_summary = $"CSV line {currentRow + 1}: invalid numeric range.";
				return;
			}

			OccupancyCount = occupancy;
			ChamberTemperature = temperature;
			Humidity = humidity;
			RecoveryProgress = progress;
			VitalityLevel = vitality;
			CurrentRecoveryStatus = recovery;
			CurrentAccessStatus = access;

			// Threshold evaluation will replace this later.
			Status = DeviceStatus.Normal;

			_summary =
				$"Occupancy: {OccupancyCount}/{MaximumOccupancy} | " +
				$"Temperature: {ChamberTemperature:F1}°C | " +
				$"Humidity: {Humidity:F0}% | " +
				$"Recovery: {RecoveryProgress:F0}% ({CurrentRecoveryStatus}) | " +
				$"Vitality: {VitalityLevel:F0}% | " +
				$"Access: {CurrentAccessStatus}";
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