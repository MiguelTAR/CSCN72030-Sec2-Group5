using System.Globalization;

namespace GideonLibrary;

// Reads one row for all six monitors. After the last UPDATE, it loops back.
public class LibraryCsvSource
{
    private const string Header = "RowType,RecordValue,CorruptedValue,CapacityValue,IntegrityValue,ResearchStatus,BackupStatus,SourceAvailable";
    private readonly string path;
    private int nextUpdate;
    private bool initialized;

    public LibraryCsvSource(string csvPath) => path = csvPath;

    public void ResetInitialization()
    {
        initialized = false;
        nextUpdate = 0;
    }

    public bool TryReadNext(out LibraryFrame? frame, out bool isInitial, out string error)
    {
        frame = null;
        isInitial = false;
        error = "";

        try
        {
            // Read the current file each tick so changes and missing files are noticed.
            var lines = File.ReadAllLines(path).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
            if (lines.Length < 3 || lines[0].TrimStart('\uFEFF') != Header)
            {
                error = "LibraryData.csv needs the correct header, INIT and UPDATE rows.";
                return false;
            }

            if (!initialized)
            {
                if (!TryParse(lines[1], "INIT", out frame, out error)) return false;
                initialized = true;
                isInitial = true;
                return true;
            }

            int updateCount = lines.Length - 2;
            nextUpdate %= updateCount;
            string row = lines[nextUpdate + 2];
            nextUpdate = (nextUpdate + 1) % updateCount;
            return TryParse(row, "UPDATE", out frame, out error);
        }
        catch (IOException ex)
        {
            error = $"Cannot read LibraryData.csv: {ex.Message}";
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            error = $"Cannot read LibraryData.csv: {ex.Message}";
            return false;
        }
    }

    private static bool TryParse(string line, string rowType, out LibraryFrame? frame, out string error)
    {
        frame = null;
        error = "";
        var values = line.Split(',');
        if (values.Length != 8 || values[0].Trim() != rowType)
        {
            error = $"Invalid {rowType} row: expected 8 columns.";
            return false;
        }

        if (!int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var records)
            || !int.TryParse(values[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var corrupted)
            || !decimal.TryParse(values[3], NumberStyles.Number, CultureInfo.InvariantCulture, out var capacity)
            || !decimal.TryParse(values[4], NumberStyles.Number, CultureInfo.InvariantCulture, out var integrity)
            || !Enum.TryParse<ResearchActivity>(values[5].Trim(), out var research)
            || values[5].Trim() != research.ToString()
            || !Enum.TryParse<BackupCondition>(values[6].Trim(), out var backup)
            || values[6].Trim() != backup.ToString()
            || !bool.TryParse(values[7], out var available))
        {
            error = $"Invalid {rowType} row: check numbers, statuses and true/false values.";
            return false;
        }

        frame = new(records, corrupted, capacity, integrity, research, backup, available);
        return true;
    }
}
