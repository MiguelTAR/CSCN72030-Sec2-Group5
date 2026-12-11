using System;
using System.Collections.Generic;
using System.Text;
using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    // The worker's buttons for the forge (start, stop, emergency, settings).
    // This is still ForgeSystem, just split into a second file to keep things tidy.
    internal partial class ForgeSystem
    {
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

            // Safety check: don't start if there's dangerous smoke in the forge.
            if (Smoke_level >= Config.Smoke_critical)
            {
                // Refuse and explain why.
                return "Cannot start: smoke level is too high.";
            }

            // Can't make anything without iron.
            if (Iron_units <= 0)
            {
                // Refuse and explain why.
                return "Cannot start: no iron in stock.";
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

            // Record a critical alarm so there's a log that the big red button was pressed.
            // It stays active until ResetEmergency clears it.
            Alarms.RaiseAlarm("Emergency", "CRITICAL: Emergency shutdown activated");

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

            // The emergency is over, so clear its alarm.
            Alarms.ClearAlarm("Emergency", "CLEARED: Emergency stop reset");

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

            // Temperature must stay in a realistic forge range: 0 to 1500C.
            if (warning < 0 || critical > 1500)
            {
                return "Invalid limits: temperature limits must be between 0 and 1500C.";
            }

            // Safe: write the new numbers onto the card and report back.
            Config.Temp_warning = warning;
            Config.Temp_critical = critical;

            // Re-check the readings with the new limits, so the status updates straight away.
            // Skip it while Offline: no data has been read yet, so the readings are just zeros.
            if (Status != DeviceStatus.Offline)
            {
                CheckStatus();
            }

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

            // Fuel is a percentage, so both limits must be between 0 and 100.
            if (critical < 0 || warning > 100)
            {
                return "Invalid limits: fuel limits must be between 0 and 100%.";
            }

            // Safe: write the new numbers onto the card and report back.
            Config.Fuel_warning = warning;
            Config.Fuel_critical = critical;

            // Re-check the readings with the new limits, so the status updates straight away.
            // Skip it while Offline: no data has been read yet, so the readings are just zeros.
            if (Status != DeviceStatus.Offline)
            {
                CheckStatus();
            }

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

            // Health is a percentage, so both limits must be between 0 and 100.
            if (critical < 0 || warning > 100)
            {
                return "Invalid limits: health limits must be between 0 and 100%.";
            }

            // Safe: write the new numbers onto the card and report back.
            Config.Health_warning = warning;
            Config.Health_critical = critical;

            // Re-check the readings with the new limits, so the status updates straight away.
            // Skip it while Offline: no data has been read yet, so the readings are just zeros.
            if (Status != DeviceStatus.Offline)
            {
                CheckStatus();
            }

            return $"Health limits set: Warning at {warning}%, Critical at {critical}%.";
        }

        // Command: adds a delivery of iron to the stock.
        // "units" is how many units arrived (one unit = Config.Iron_unit_weight_kg kg).
        public string ReceiveIron(int units)
        {
            // A delivery must actually bring something.
            if (units <= 0)
            {
                return "Invalid delivery: must be at least 1 unit of iron.";
            }

            // Keep deliveries realistic so one typo can't add a mountain of iron.
            if (units > 1000)
            {
                return "Invalid delivery: at most 1000 units at a time.";
            }

            // Safe: add it to the stock.
            Iron_units = Iron_units + units;

            // Re-check, so a low-stock warning clears straight away.
            // Skip it while Offline: no data has been read yet, so the readings are just zeros.
            if (Status != DeviceStatus.Offline)
            {
                CheckStatus();
            }

            return $"Iron received: {units} units. Stock is now {Iron_units} units ({Iron_weight_kg} kg).";
        }

    }
}
