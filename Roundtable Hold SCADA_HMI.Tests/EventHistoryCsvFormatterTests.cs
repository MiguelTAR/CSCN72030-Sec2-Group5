using Roundtable_Hold_SCADA_HMI.Source.Persistence;

namespace RoundtableHold.Tests;

public sealed class EventHistoryCsvFormatterTests
{
    [Fact]
    public void FormatQuotesAndEscapesFieldsWithSpecialCharacters()
    {
        EventHistoryRecord record = new(
            new DateTime(2026, 12, 1, 10, 5, 6),
            "Forge, West",
            "Alarm",
            "Warning",
            "Valve said \"stop\"\r\nnext line");

        string formatted = EventHistoryCsvFormatter.Format([record]);
        string expectedRow = string.Join(",", [
            "\"2026-12-01 10:05:06\"",
            "\"Forge, West\"",
            "\"Alarm\"",
            "\"Warning\"",
            "\"Valve said \"\"stop\"\"\r\nnext line\""
        ]);

        Assert.Equal(
            $"Timestamp,Source,Type,Status,Message{Environment.NewLine}" +
            $"{expectedRow}{Environment.NewLine}",
            formatted);
    }
}
