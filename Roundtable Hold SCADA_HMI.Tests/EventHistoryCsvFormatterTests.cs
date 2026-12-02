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

    [Fact]
    public async Task ExporterCreatesUniqueCsvFilesInTheSelectedDirectory()
    {
        string directoryPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"),
            "Exported Files");
        EventHistoryRecord record = new(
            new DateTime(2026, 12, 1, 10, 5, 6),
            "FORGE-001",
            "Alarm",
            "Warning",
            "Fuel level low.");

        try
        {
            string firstPath =
                await EventHistoryCsvExporter.ExportAsync([record], directoryPath);
            string secondPath =
                await EventHistoryCsvExporter.ExportAsync([record], directoryPath);

            Assert.NotEqual(firstPath, secondPath);
            Assert.Equal(directoryPath, Path.GetDirectoryName(firstPath));
            Assert.True(File.Exists(firstPath));
            Assert.True(File.Exists(secondPath));
            Assert.Contains(
                "Timestamp,Source,Type,Status,Message",
                await File.ReadAllTextAsync(firstPath));
        }
        finally
        {
            string testRoot = Path.GetDirectoryName(directoryPath)!;
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ExportDirectoryUsesProjectDataFolderWhenRunningFromBuildOutput()
    {
        string projectPath = Path.Combine(
            Path.GetTempPath(),
            "RoundtableHold.Tests",
            Guid.NewGuid().ToString("N"));
        string projectDataPath = Path.Combine(projectPath, "Data");
        string applicationBasePath = Path.Combine(
            projectPath,
            "bin",
            "Debug",
            "net10.0-windows");
        Directory.CreateDirectory(projectDataPath);
        Directory.CreateDirectory(applicationBasePath);

        try
        {
            File.WriteAllText(
                Path.Combine(projectPath, "Roundtable Hold SCADA_HMI.csproj"),
                string.Empty);
            File.WriteAllText(
                Path.Combine(projectDataPath, "LibraryData.csv"),
                string.Empty);

            Assert.Equal(
                Path.Combine(projectDataPath, "Exported Files"),
                EventHistoryCsvExporter.GetExportDirectory(applicationBasePath));
        }
        finally
        {
            Directory.Delete(projectPath, recursive: true);
        }
    }
}
