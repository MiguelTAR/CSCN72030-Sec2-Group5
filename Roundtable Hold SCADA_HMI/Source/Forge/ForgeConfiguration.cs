using System;
using System.Collections.Generic;
using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    internal class ForgeConfiguration
    {
        // --- Temperature limits ---
        // Above this temperature is a Warning (800 itself is still Normal).
        public int Temp_warning = 800;

        // At or above this temperature is Critical.
        public int Temp_critical = 850;

        // --- Fuel limits ---
        // Fuel at or below this is a Warning.
        public int Fuel_warning = 50;

        // Fuel below this is Critical.
        public int Fuel_critical = 30;

        // --- Equipment health limits ---
        // Health at or below this is a Warning.
        public int Health_warning = 70;

        // Health at or below this is Critical.
        public int Health_critical = 50;

        // --- Smoke limits (same numbers as the other rooms) ---
        // Smoke above this is a Warning (80 itself is still Normal).
        public int Smoke_warning = 80;

        // Smoke at or above this is Critical.
        public int Smoke_critical = 150;

        // --- Iron stock ---
        // How many units of iron the forge starts with.
        public int Starting_iron_units = 30;

        // How heavy one unit of iron is.
        public int Iron_unit_weight_kg = 25;

        // Iron below this weight is a Warning (low stock).
        public int Iron_low_stock_kg = 100;

    }

}
