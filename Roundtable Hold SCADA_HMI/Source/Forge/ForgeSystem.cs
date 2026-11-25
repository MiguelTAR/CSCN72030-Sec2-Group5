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

        int Current_row = 1;

        // True while the forge is reading data, false when stopped.
        bool Is_monitoring = false;

        // False = follow the CSV (auto). True = a worker has taken control (manual).
        bool Manual_mode = false;

        // Starts as an empty list; Initialize fills it from the CSV.
        string[] Csv_lines = Array.Empty<string>();



        // Runs once when the forge is created.
        public ForgeSystem()
        {
            Initialize();
        }

        // Gets the forge ready before monitoring starts.
        // Loads every line of the CSV into memory and goes back to row 1.
        public void Initialize()
        {
            // Look for the CSV next to the running program,
            // so it also works in the built app outside Visual Studio.
            string path = Path.Combine(AppContext.BaseDirectory, "Source", "Forge", "ForgeData.csv");

            Csv_lines = File.ReadAllLines(path);
            Current_row = 1;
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

            return new DeviceTelemetry
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                Status = Status,
                // One line of readings for the dashboard to display.
                Summary = $"Temp: {Temperature}C{Target_text} | Fuel: {Fuel_level}% | Health: {Equipment_health}% | Production: {Production_status}",
                Timestamp = DateTime.Now
            };
        }

        // Command: tries to start the forge's production.
        // Returns a message saying whether it worked or why not.
        public string StartProduction()
        {
            // Safety check: don't restart after an emergency stop.
            if (Production_status == "emergency_stopped")
            {
                // Refuse and explain why.
                return "Cannot start: forge is emergency stopped.";
            }

            // Safety check: don't start if fuel is critically low.
            if (Fuel_level < Config.Fuel_critical)
            {
                // Refuse and explain why.
                return "Cannot start: fuel is too low.";
            }

            // Safety check: don't start if equipment health is critical.
            if (Equipment_health <= Config.Health_critical)
            {
                // Refuse and explain why.
                return "Cannot start: equipment health is too low.";
            }

            // Safety check: don't start if the forge is dangerously hot.
            if (Temperature >= Config.Temp_critical)
            {
                // Refuse and explain why.
                return "Cannot start: temperature is too high.";
            }

            // All checks passed, so switch production on.
            Production_status = "active";

            // A worker pressed a button, so stop following the CSV.
            Manual_mode = true;

            return "Production started.";
        }

        // Command: pauses production for a short break.
        public string PauseProduction()
        {
            // You can only pause something that is running.
            if (Production_status != "active")
            {
                return "Cannot pause: production is not running.";
            }

            // Pause it and report back.
            Production_status = "paused";

            // A worker pressed a button, so stop following the CSV.
            Manual_mode = true;

            return "Production paused.";
        }

        // Command: stops production completely.
        public string StopProduction()
        {
            // Already stopped, so nothing to do.
            if (Production_status == "stopped")
            {
                return "Production is already stopped.";
            }

            // An emergency stop must be cleared with ResetEmergency, not here.
            if (Production_status == "emergency_stopped")
            {
                return "Cannot stop: use reset after an emergency stop.";
            }

            // Stop it and report back.
            Production_status = "stopped";

            // A worker pressed a button, so stop following the CSV.
            Manual_mode = true;

            return "Production stopped.";
        }

        // Command: the big red button. Stops everything immediately.
        public string EmergencyShutdown()
        {
            // No checks here: an emergency stop must always work.
            Production_status = "emergency_stopped";

            // A worker pressed a button, so stop following the CSV.
            Manual_mode = true;

            // Keep reading sensors so we can see when it's safe to reset.
            // Removed: Is_monitoring = false;
            // Why: it stopped the forge reading sensors during an emergency,
            // so the status froze at Critical and ResetEmergency could never unlock it.
            // Now the sensors keep reading, so the forge can tell when it's safe again.

            return "EMERGENCY SHUTDOWN: forge stopped.";
        }

        // Command: clears an emergency stop once the problem is fixed.
        public string ResetEmergency()
        {
            // Only reset if there actually was an emergency.
            if (Production_status != "emergency_stopped")
            {
                return "Nothing to reset: no emergency stop is active.";
            }

            // Don't reset while anything is still dangerous.
            if (Status == DeviceStatus.Critical)
            {
                return "Cannot reset: a reading is still critical.";
            }

            // Safe again: unlock the forge, but leave it stopped.
            Production_status = "stopped";

            // Removed: Is_monitoring = true;
            // Why: EmergencyShutdown no longer switches sensors off, so there's nothing to switch back on.

            return "Emergency cleared. Forge is stopped and ready.";
        }

        // Command: sets the forge to a new target temperature (US-02).
        // "target" is the number the worker types in.
        public string AdjustTemperature(int target)
        {
            // No changes allowed during an emergency stop.
            if (Production_status == "emergency_stopped")
            {
                return "Cannot adjust: forge is emergency stopped.";
            }

            // Reject numbers that make no sense, like below 0.
            if (target < 0)
            {
                return "Invalid temperature: cannot be below 0.";
            }

            // Reject anything at or above the critical level.
            if (target >= Config.Temp_critical)
            {
                return $"Invalid temperature: must be below {Config.Temp_critical}.";
            }

            // Safe: apply the new temperature and report back.
            Target_temperature = target;
            return $"Temperature set to {target}C.";
        }

        // Command: lets a worker change the temperature limits on the card.
        // "warning" and "critical" are the new numbers the worker types in.
        public string ChangeTemperatureLimits(int warning, int critical)
        {
            // The warning number must be lower than the critical number.
            if (warning >= critical)
            {
                return "Invalid limits: warning must be lower than critical.";
            }

            // Safe: write the new numbers onto the card and report back.
            Config.Temp_warning = warning;
            Config.Temp_critical = critical;
            return $"Temperature limits set: Warning above {warning}C, Critical at {critical}C.";
        }

        // Command: lets a worker change the fuel limits on the card.
        public string ChangeFuelLimits(int warning, int critical)
        {
            // For fuel, LOW is dangerous, so critical must be lower than warning.
            if (critical >= warning)
            {
                return "Invalid limits: critical must be lower than warning.";
            }

            // Safe: write the new numbers onto the card and report back.
            Config.Fuel_warning = warning;
            Config.Fuel_critical = critical;
            return $"Fuel limits set: Warning at {warning}%, Critical below {critical}%.";
        }

        // Command: lets a worker change the equipment health limits on the card.
        public string ChangeHealthLimits(int warning, int critical)
        {
            // For health, LOW is dangerous, so critical must be lower than warning.
            if (critical >= warning)
            {
                return "Invalid limits: critical must be lower than warning.";
            }

            // Safe: write the new numbers onto the card and report back.
            Config.Health_warning = warning;
            Config.Health_critical = critical;
            return $"Health limits set: Warning at {warning}%, Critical at {critical}%.";
        }

        public void ReadNextRow()
        {
            // If the forge is switched off, don't read anything.
            if (!Is_monitoring)
            {
                return;
            }

            string Row_text = Csv_lines[Current_row];
            string[] Row_values = Row_text.Split(',');
            Temperature = int.Parse(Row_values[0]);
            Fuel_level = int.Parse(Row_values[1]);
            Equipment_health = int.Parse(Row_values[2]);

            // In auto mode, follow the CSV's production word.
            // Once a worker presses a button (manual mode), ignore the CSV for production.
            if (!Manual_mode)
            {
                Production_status = Row_values[3];

                // If the CSV causes an emergency, lock it in manual mode,
                // so only a worker pressing Reset can clear it.
                if (Production_status == "emergency_stopped")
                {
                    Manual_mode = true;
                }

            }

            CheckStatus();

            Current_row++;

            if (Current_row == Csv_lines.Length)
            {
                Current_row = 1;
            }
        }

        public void CheckStatus()
        {
            if (Temperature >= Config.Temp_critical)
            {
                Temperature_status = "Critical";

                // Record an alarm so operators know the forge is dangerously hot.
                Alarms.RaiseAlarm($"CRITICAL: Temperature at {Temperature}C");
            }

            else if (Temperature > Config.Temp_warning)
            {
                Temperature_status = "Warning";
            }

            else { Temperature_status = "Normal"; }



            if (Fuel_level < Config.Fuel_critical)
            {
                Fuel_level_status = "Critical";

                // Record an alarm so operators know fuel is critically low.
                Alarms.RaiseAlarm($"CRITICAL: Fuel at {Fuel_level}%");
            }

            else if (Fuel_level <= Config.Fuel_warning)
            {
                Fuel_level_status = "Warning";
            }

            else { Fuel_level_status = "Normal"; }


            if (Equipment_health <= Config.Health_critical)
            {
                Equipment_health_status = "Critical";

                // Record an alarm so operators know the equipment is failing.
                Alarms.RaiseAlarm($"CRITICAL: Equipment health at {Equipment_health}%");
            }

            else if (Equipment_health <= Config.Health_warning)
            {
                Equipment_health_status = "Warning";
            }

            else { Equipment_health_status = "Normal"; }



            // Work out the overall forge condition.
            // The worst label wins: one Critical makes the whole forge Critical.
            if (Temperature_status == "Critical" || Fuel_level_status == "Critical" || Equipment_health_status == "Critical")
            {
                Status = DeviceStatus.Critical;
            }
            // If nothing is Critical but something is Warning, the forge is Warning.
            else if (Temperature_status == "Warning" || Fuel_level_status == "Warning" || Equipment_health_status == "Warning")
            {
                Status = DeviceStatus.Warning;
            }
            // Otherwise everything is fine.
            else
            {
                Status = DeviceStatus.Normal;
            }


        }

    }
}