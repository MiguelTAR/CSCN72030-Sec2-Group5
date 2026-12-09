using System.Globalization;

namespace Roundtable_Hold_SCADA_HMI.Source.Library;

public sealed class LibraryCsvSource
{
    private const string Header =
        "RowType,RecordValue,CorruptedValue,CapacityValue,IntegrityValue,ResearchStatus,BackupStatus,SourceAvailable,SmokePpm";

    private readonly string _path;
    private int _nextUpdate;
    private bool _initialized;

    public LibraryCsvSource(string csvPath)
    {
        _path = csvPath;
    }

    public void ResetInitialization()
    {
        _initialized = false;
        _nextUpdate = 0;
    }

    public bool TryReadNext(
        out LibraryFrame? frame,
        out bool isInitial,
        out string error)
    {
        frame = null;
        isInitial = false;
        error = string.Empty;

        try
        {
            string[] lines = File.ReadAllLines(_path)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToArray();

            if (lines.Length < 3 || lines[0].TrimStart('\uFEFF') != Header)
            {
                error = "LibraryData.csv needs the correct header, INIT and UPDATE rows.";
                return false;
            }

            if (!_initialized)
            {
                if (!TryParse(lines[1], "INIT", out frame, out error))
                {
                    return false;
                }

                _initialized = true;
                isInitial = true;
                return true;
            }

            int updateCount = lines.Length - 2;
            _nextUpdate %= updateCount;
            string row = lines[_nextUpdate + 2];
            _nextUpdate = (_nextUpdate + 1) % updateCount;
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

    private static bool TryParse(
        string line,
        string rowType,
        out LibraryFrame? frame,
        out string error)
    {
        frame = null;
        error = string.Empty;
        string[] values = line.Split(',');

        if (values.Length != 9)
        {
            error = $"Invalid {rowType} row: expected 9 columns.";
            return false;
        }

        if (values[0].Trim() != rowType)
        {
            error = $"Expected {rowType}, found '{values[0].Trim()}'.";
            return false;
        }

        if (!int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int records) ||
            !int.TryParse(values[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int corrupted) ||
            !decimal.TryParse(values[3], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal capacity) ||
            !decimal.TryParse(values[4], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal integrity) ||
            !Enum.TryParse(values[5].Trim(), out ResearchActivity research) ||
            !Enum.IsDefined(research) ||
            values[5].Trim() != research.ToString() ||
            !Enum.TryParse(values[6].Trim(), out BackupCondition backup) ||
            !Enum.IsDefined(backup) ||
            values[6].Trim() != backup.ToString() ||
            !bool.TryParse(values[7], out bool available) ||
            !int.TryParse(values[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out int smokePpm) ||
            smokePpm is < 0 or > 1000)
        {
            error = $"Invalid {rowType} row: check numbers, statuses and true/false values.";
            return false;
        }

        frame = new(
            records,
            corrupted,
            capacity,
            integrity,
            research,
            backup,
            available,
            smokePpm);
        return true;
    }
}
