using System;
using System.Collections.Generic;
using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    internal class ForgeAlarms
    {
        // A list that stores every alarm message the forge raises.
        public List<string> Alarm_list = new List<string>();

        // Records a new alarm with the time it happened.
        // "message" is the text describing what went wrong.
        public void RaiseAlarm(string message)
        {
            // Stamp the alarm with the current time, then add it to the list.
            string Alarm_text = $"{DateTime.Now}: {message}";
            Alarm_list.Add(Alarm_text);
        }
    }
}
