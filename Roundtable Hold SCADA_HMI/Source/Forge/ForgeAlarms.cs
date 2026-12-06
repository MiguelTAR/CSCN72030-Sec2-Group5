using System;
using System.Collections.Generic;
using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    internal class ForgeAlarms
    {
        // A list that stores every alarm message the forge raises.
        // This is the history: entries are never removed from it.
        public List<string> Alarm_list = new List<string>();

        // Which reading each entry in Alarm_list is about ("Temperature", "Smoke", ...),
        // in the same order. "" when the alarm isn't about one reading.
        // The dashboard uses this to name the alarm when it clears.
        public List<string> Alarm_readings = new List<string>();

        // The alarms that are still happening right now, one per reading
        // (for example "Temperature" -> "WARNING: Temperature at 803C").
        // An alarm is removed from here when its reading goes back to normal.
        public Dictionary<string, string> Active_alarms = new Dictionary<string, string>();

        // Records a new alarm with the time it happened.
        // "message" is the text describing what went wrong.
        public void RaiseAlarm(string message)
        {
            AddToHistory("", message);
        }

        // Records a new alarm for one reading and marks it as active.
        // "reading" is what the alarm is about, such as "Temperature" or "Fuel".
        // If that reading already had an alarm (for example a Warning that became Critical),
        // the new message replaces the old one.
        public void RaiseAlarm(string reading, string message)
        {
            Active_alarms[reading] = message;
            AddToHistory(reading, message);
        }

        // Clears the active alarm for one reading once it is back to normal,
        // and records that it cleared so there's a log of it.
        // Does nothing if that reading had no active alarm.
        public void ClearAlarm(string reading, string message)
        {
            if (Active_alarms.Remove(reading))
            {
                AddToHistory(reading, message);
            }
        }

        // Stamps the alarm with the current time, then adds it to the history.
        void AddToHistory(string reading, string message)
        {
            string Alarm_text = $"{DateTime.Now}: {message}";
            Alarm_list.Add(Alarm_text);
            Alarm_readings.Add(reading);
        }
    }
}
