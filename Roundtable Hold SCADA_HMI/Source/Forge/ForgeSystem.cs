using System;
using System.Collections.Generic;
using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    internal class ForgeSystem
    {
        int Temperature;
        int Fuel_level;
        int Equipment_health;
        string Production_status = "stopped";

        int Current_row = 1;

        string[] Csv_lines;

        public ForgeSystem()
        {

            Csv_lines = File.ReadAllLines("Source/Forge/ForgeData.csv");

        }

        public void ReadNextRow() 
        {
            string Row_text = Csv_lines[Current_row];
            string[] Row_values = Row_text.Split(',');
            Temperature = int.Parse(Row_values[0]);
            Fuel_level = int.Parse(Row_values[1]);
            Equipment_health = int.Parse(Row_values[2]);
            Production_status = Row_values[3];

            Current_row++;

            if (Current_row == Csv_lines.Length) 
            {
                Current_row = 1;
            }
        }

    }
}
