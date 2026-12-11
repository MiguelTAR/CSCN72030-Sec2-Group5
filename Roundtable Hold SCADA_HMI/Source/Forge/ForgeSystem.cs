using System;
using System.Collections.Generic;
using System.Text;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Models;


namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    internal partial class ForgeSystem : IDeviceModule
    {
        // Unique ID for the forge, used by the dashboard to tell systems apart.
        public string DeviceId { get; } = "FORGE-001";

        // Name shown on the dashboard.
        public string DeviceName { get; } = "Forge";

        // Overall forge condition: Offline, Normal, Warning or Critical.
        // Starts Offline because no data has been read yet.
        // Only the forge can change it (private set); others can only read it.
        public DeviceStatus Status { get; private set; } = DeviceStatus.Offline;
        public int Temperature;

        // The temperature the worker wants. Separate from the real reading.
        public int? Target_temperature = null;

        // The forge's limit card. All checks read their numbers from here.
        public ForgeConfiguration Config = new ForgeConfiguration();

        // The forge's alarm notepad. Alarms are recorded here.
        public ForgeAlarms Alarms = new ForgeAlarms();

        public int Fuel_level;
        public int Equipment_health;
        public string Production_status = "stopped";

        public string Temperature_status = "Normal";
        public string Fuel_level_status = "Normal";
        public string Equipment_health_status = "Normal";

        // Smoke in the forge, in ppm, read from the CSV's 5th column.
        public int Smoke_level;
        public string Smoke_status = "Normal";

        // Iron the forge has in stock, in units. One unit is used for every
        // row the forge is running, and deliveries add more.
        public int Iron_units;
        public string Iron_status = "Normal";

        // The iron stock as a weight, which is what the low-stock limit uses.
        public int Iron_weight_kg => Iron_units * Config.Iron_unit_weight_kg;

        int Current_row = 1;

        // True while the forge is reading data, false when stopped.
        bool Is_monitoring = false;

        // False = follow the CSV (auto). True = a worker has taken control (manual).
        bool Manual_mode = false;

        // Starts as an empty list; Initialize fills it from the CSV.
        string[] Csv_lines = Array.Empty<string>();

        // Where the CSV lives. Normally next to the running program,
        // so it also works in the built app outside Visual Studio.
        string Csv_path = Path.Combine(AppContext.BaseDirectory, "Source", "Forge", "ForgeData.csv");

        // What is wrong with the CSV right now, or "" when the last row was fine.
        // Shown on the dashboard so a worker can see why readings aren't updating.
        public string Data_error = "";

        // Row numbers that were bad and already reported, so the same bad row
        // doesn't raise a new alarm every time the CSV loops round.
        HashSet<int> Bad_rows_reported = new HashSet<int>();

        // The only production words the CSV is allowed to use.
        static readonly string[] Valid_production_words = { "stopped", "active", "paused", "completed", "emergency_stopped" };



        // Runs once when the forge is created.
        public ForgeSystem()
        {
            Initialize();
        }

        // Same as above, but reads a different CSV file (used by the tests).
        public ForgeSystem(string csv_path)
        {
            Csv_path = csv_path;
            Initialize();
        }

        // Gets the forge ready before monitoring starts.
        // Loads every line of the CSV into memory and goes back to row 1.
        public void Initialize()
        {
            Current_row = 1;
            Bad_rows_reported.Clear();

            // Start with a full iron stock.
            Iron_units = Config.Starting_iron_units;

            // If the file is missing or can't be opened, don't crash the whole app.
            // Leave the forge Offline with no data; ReadNextRow reports the problem.
            try
            {
                Csv_lines = File.ReadAllLines(Csv_path);
                Data_error = "";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Csv_lines = Array.Empty<string>();
                Data_error = "Forge CSV is unavailable";
            }
        }

        // Switches the forge on so it starts reading data.
        public void StartMonitoring()
        {
            Is_monitoring = true;
        }

        // Switches the forge off so it stops reading data.
        public void StopMonitoring()
        {
            Is_monitoring = false;
        }


        // Packs the forge's latest information for the dashboard.
        public DeviceTelemetry GetTelemetry()
        {
            // Show the target only if a worker has set one; otherwise show nothing.
            string Target_text = Target_temperature.HasValue ? $" (Target: {Target_temperature}C)" : "";

            // If the CSV has a problem, say so on the dashboard.
            string Error_text = Data_error != "" ? $" | {Data_error}" : "";

            return new DeviceTelemetry
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Status = Status,
                // One line of readings for the dashboard to display.
                Summary = $"Temp: {Temperature}C{Target_text} | Fuel: {Fuel_level}% | Health: {Equipment_health}% | Production: {Production_status} | Smoke: {Smoke_level} ppm | Iron: {Iron_weight_kg} kg{Error_text}",
                Timestamp = DateTime.Now
            };
        }

        

        public void ReadNextRow()
        {
            // If the forge is switched off, don't read anything.
            if (!Is_monitoring)
            {
                return;
            }

            // No data rows at all (file missing, empty, or only the header line):
            // there is nothing to read, so stay Offline and raise one alarm about it.
            if (Csv_lines.Length < 2)
            {
                if (Data_error == "")
                {
                    Data_error = "Forge CSV has no data rows";
                }

                // Only raise it once; it stays active while the CSV has no data.
                if (!Alarms.Active_alarms.ContainsKey("CSV"))
                {
                    Alarms.RaiseAlarm("CSV", $"CRITICAL: {Data_error}");
                }
                return;
            }

            // Safety net in case the bookmark is past the end.
            if (Current_row >= Csv_lines.Length)
            {
                Current_row = 1;
            }

            int Row_number = Current_row;
            string Row_text = Csv_lines[Current_row];
            string[] Row_values = Row_text.Split(',');

            // Move the bookmark on now, so a bad row is skipped next time.
            Current_row++;
            if (Current_row == Csv_lines.Length)
            {
                Current_row = 1;
            }

            // Check the row before using it. Skip it (instead of crashing or showing
            // nonsense) if it is too short, any number isn't a real number,
            // a reading is outside what is physically possible,
            // or the production word isn't one the forge knows.
            string Problem = "";
            if (Row_values.Length < 5)
            {
                Problem = "not enough values";
            }
            else if (!int.TryParse(Row_values[0], out int Temperature_check)
                || !int.TryParse(Row_values[1], out int Fuel_check)
                || !int.TryParse(Row_values[2], out int Health_check)
                || !int.TryParse(Row_values[4], out int Smoke_check))
            {
                Problem = "a reading is not a whole number";
            }
            else if (Temperature_check < 0 || Temperature_check > 1500)
            {
                Problem = $"temperature {Temperature_check}C is outside 0-1500C";
            }
            else if (Fuel_check < 0 || Fuel_check > 100)
            {
                Problem = $"fuel {Fuel_check}% is outside 0-100%";
            }
            else if (Health_check < 0 || Health_check > 100)
            {
                Problem = $"equipment health {Health_check}% is outside 0-100%";
            }
            else if (Smoke_check < 0 || Smoke_check > 1000)
            {
                Problem = $"smoke {Smoke_check} ppm is outside 0-1000 ppm";
            }
            else if (!Valid_production_words.Contains(Row_values[3].Trim()))
            {
                Problem = $"unknown production status \"{Row_values[3].Trim()}\"";
            }

            if (Problem != "")
            {
                Data_error = $"Invalid Forge CSV row {Row_number}: {Problem}";

                // The forge can't trust its data right now, so show it as Offline
                // until the next good row (same as master's Forge).
                Status = DeviceStatus.Offline;

                // Tell the dashboard (it becomes a Warning alarm and is saved in Event History),
                // but only the first time this row is bad, not every loop.
                if (Bad_rows_reported.Add(Row_number))
                {
                    Alarms.RaiseAlarm($"WARNING: {Data_error}");
                }
                return;
            }

            // The row passed every check.
            int New_temperature = int.Parse(Row_values[0]);
            int New_fuel_level = int.Parse(Row_values[1]);
            int New_equipment_health = int.Parse(Row_values[2]);
            int New_smoke_level = int.Parse(Row_values[4]);
            Data_error = "";

            // If the CSV was reported as empty/missing before, it's fine now.
            Alarms.ClearAlarm("CSV", "CLEARED: Forge CSV is readable again");

            // The row is good, so save the numbers.
            Temperature = New_temperature;
            Fuel_level = New_fuel_level;
            Equipment_health = New_equipment_health;
            Smoke_level = New_smoke_level;

            // In auto mode, follow the CSV's production word.
            // Once a worker presses a button (manual mode), ignore the CSV for production.
            if (!Manual_mode)
            {
                Production_status = Row_values[3].Trim();

                // If the CSV causes an emergency, lock it in manual mode,
                // so only a worker pressing Reset can clear it.
                if (Production_status == "emergency_stopped")
                {
                    Manual_mode = true;

                    // Record it the same way as the big red button, so it shows as an alarm
                    // and is cleared by ResetEmergency.
                    Alarms.RaiseAlarm("Emergency", "CRITICAL: Emergency stop reported by the forge");
                }

            }

            // While the forge is running it uses one unit of iron per row.
            // It can't go below zero: an empty stock just stays empty.
            if (Production_status == "active" && Iron_units > 0)
            {
                Iron_units--;
            }

            CheckStatus();
        }

        public void CheckStatus()
        {
            // Remember each label from the last check, so we only raise an alarm
            // when a reading BECOMES Critical, not on every row while it stays Critical.
            string Old_temperature_status = Temperature_status;
            string Old_fuel_level_status = Fuel_level_status;
            string Old_equipment_health_status = Equipment_health_status;
            string Old_smoke_status = Smoke_status;
            string Old_iron_status = Iron_status;

            if (Temperature >= Config.Temp_critical)
            {
                Temperature_status = "Critical";
            }

            else if (Temperature > Config.Temp_warning)
            {
                Temperature_status = "Warning";
            }

            else { Temperature_status = "Normal"; }



            if (Fuel_level < Config.Fuel_critical)
            {
                Fuel_level_status = "Critical";
            }

            else if (Fuel_level <= Config.Fuel_warning)
            {
                Fuel_level_status = "Warning";
            }

            else { Fuel_level_status = "Normal"; }


            if (Equipment_health <= Config.Health_critical)
            {
                Equipment_health_status = "Critical";
            }

            else if (Equipment_health <= Config.Health_warning)
            {
                Equipment_health_status = "Warning";
            }

            else { Equipment_health_status = "Normal"; }


            // For smoke, HIGH is dangerous (like temperature).
            if (Smoke_level >= Config.Smoke_critical)
            {
                Smoke_status = "Critical";
            }

            else if (Smoke_level > Config.Smoke_warning)
            {
                Smoke_status = "Warning";
            }

            else { Smoke_status = "Normal"; }


            // Iron can only be low (Warning), never Critical:
            // running out stops nothing dangerous, it just needs a delivery.
            if (Iron_weight_kg < Config.Iron_low_stock_kg)
            {
                Iron_status = "Warning";
            }

            else { Iron_status = "Normal"; }


            // Raise or clear alarms, but only for readings whose label has CHANGED.
            // If a reading stays Critical (or Warning) row after row, the alarm was already recorded.
            UpdateAlarm("Temperature", Old_temperature_status, Temperature_status, $"{Temperature}C");
            UpdateAlarm("Fuel", Old_fuel_level_status, Fuel_level_status, $"{Fuel_level}%");
            UpdateAlarm("Equipment health", Old_equipment_health_status, Equipment_health_status, $"{Equipment_health}%");
            UpdateAlarm("Smoke", Old_smoke_status, Smoke_status, $"{Smoke_level} ppm");
            UpdateAlarm("Iron stock", Old_iron_status, Iron_status, $"{Iron_weight_kg} kg");



            // Work out the overall forge condition.
            // The worst label wins: one Critical makes the whole forge Critical.
            if (Temperature_status == "Critical" || Fuel_level_status == "Critical" || Equipment_health_status == "Critical"
                || Smoke_status == "Critical")
            {
                Status = DeviceStatus.Critical;
            }
            // If nothing is Critical but something is Warning, the forge is Warning.
            else if (Temperature_status == "Warning" || Fuel_level_status == "Warning" || Equipment_health_status == "Warning"
                || Smoke_status == "Warning" || Iron_status == "Warning")
            {
                Status = DeviceStatus.Warning;
            }
            // Otherwise everything is fine.
            else
            {
                Status = DeviceStatus.Normal;
            }


        }

        // Raises or clears the alarm for one reading when its label changes.
        // "reading" is the name (Temperature, Fuel, Equipment health, Smoke, Iron stock),
        // "value_text" is the reading with its unit, such as "803C" or "45%".
        void UpdateAlarm(string reading, string old_status, string new_status, string value_text)
        {
            // Nothing changed, so there's nothing new to record.
            if (old_status == new_status)
            {
                return;
            }

            if (new_status == "Critical")
            {
                Alarms.RaiseAlarm(reading, $"CRITICAL: {reading} at {value_text}");
            }
            // Also covers a reading that improves from Critical down to Warning:
            // the active alarm is replaced by a Warning one.
            else if (new_status == "Warning")
            {
                Alarms.RaiseAlarm(reading, $"WARNING: {reading} at {value_text}");
            }
            // Back to Normal: clear the alarm.
            else
            {
                Alarms.ClearAlarm(reading, $"CLEARED: {reading} back to normal at {value_text}");
            }
        }

    }
}