using System.Globalization;
using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Persistence;

public static class EventHistoryCsvFormatter
{
    public static string Format(IEnumerable<EventHistoryRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        StringBuilder csv = new();
        csv.AppendLine("Timestamp,Source,Type,Status,Message");
        foreach (EventHistoryRecord record in records)
        {
            csv.Append(Escape(record.Timestamp.ToString(
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture)));
            csv.Append(',');
            csv.Append(Escape(record.Source));
            csv.Append(',');
            csv.Append(Escape(record.Type));
            csv.Append(',');
            csv.Append(Escape(record.Status));
            csv.Append(',');
            csv.AppendLine(Escape(record.Message));
        }

        return csv.ToString();
    }

    private static string Escape(string value) =>
        $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
