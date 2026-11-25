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
    }
}
