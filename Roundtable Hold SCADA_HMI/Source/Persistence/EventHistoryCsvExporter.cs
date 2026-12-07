using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Persistence;

public static class EventHistoryCsvExporter
{
    public static string GetExportDirectory(
        string? applicationBaseDirectory = null)
    {
        DirectoryInfo? directory = new(
            Path.GetFullPath(applicationBaseDirectory ?? AppContext.BaseDirectory));

        while (directory is not null)
        {
            string projectFile = Path.Combine(
                directory.FullName,
                "Roundtable Hold SCADA_HMI.csproj");
            string libraryData = Path.Combine(
                directory.FullName,
                "Data",
                "LibraryData.csv");

            if (File.Exists(projectFile) && File.Exists(libraryData))
            {
                return Path.Combine(
                    directory.FullName,
                    "Data",
                    "Exported Files");
            }

            directory = directory.Parent;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RoundtableHold",
            "Exported Files");
    }

    public static async Task<string> ExportAsync(
        IEnumerable<EventHistoryRecord> records,
        string exportDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exportDirectory);
        string csv = EventHistoryCsvFormatter.Format(records);
        Directory.CreateDirectory(exportDirectory);

        string fileName =
            $"roundtable-events-{DateTime.Now:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.csv";
        string filePath = Path.Combine(exportDirectory, fileName);
        await File.WriteAllTextAsync(
            filePath,
            csv,
            Encoding.UTF8,
            cancellationToken);
        return filePath;
    }
}
