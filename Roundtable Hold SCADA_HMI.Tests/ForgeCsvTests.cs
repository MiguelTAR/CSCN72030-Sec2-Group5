using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace RoundtableHold.Tests;

// Tests for bad CSV data: bad rows are skipped and reported, and a missing
// or empty file doesn't crash the forge.
public sealed class ForgeCsvTests : IDisposable
{
    private const string Header = "temperature,fuel_level,equipment_health,production_status,smoke_ppm";
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "RoundtableHold.Tests",
        Guid.NewGuid().ToString("N"));

    public ForgeCsvTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    // Writes a CSV with the header and the given rows, and returns a monitoring forge that reads it.
    private ForgeSystem ForgeWithRows(params string[] rows)
    {
        string path = Path.Combine(_directory, $"{Guid.NewGuid():N}.csv");
        File.WriteAllLines(path, new[] { Header }.Concat(rows));
        ForgeSystem forge = new(path);
        forge.StartMonitoring();
        return forge;
    }

    [Theory]
    [InlineData("700,99", "not enough values")]
    [InlineData("abc,99,100,active,20", "a reading is not a whole number")]
    [InlineData("700,99,100,banana,20", "unknown production status \"banana\"")]
    [InlineData("700,150,100,active,20", "fuel 150% is outside 0-100%")]
    [InlineData("700,-5,100,active,20", "fuel -5% is outside 0-100%")]
    [InlineData("700,99,101,active,20", "equipment health 101% is outside 0-100%")]
    [InlineData("-20,99,100,active,20", "temperature -20C is outside 0-1500C")]
    [InlineData("700,99,100,active,abc", "a reading is not a whole number")]
    [InlineData("700,99,100,active,1200", "smoke 1200 ppm is outside 0-1000 ppm")]
    [InlineData("700,99,100,active", "not enough values")]
    [InlineData("9000,99,100,active,20", "temperature 9000C is outside 0-1500C")]
    public void BadRowIsSkippedAndReported(string badRow, string expectedProblem)
    {
        ForgeSystem forge = ForgeWithRows("700,99,100,active,20", badRow);

        forge.ReadNextRow();
        forge.ReadNextRow();

        // The bad row's values are not used, and the forge shows Offline until a good row.
        Assert.Equal(700, forge.Temperature);
        Assert.Equal(99, forge.Fuel_level);
        Assert.Equal(100, forge.Equipment_health);
        Assert.Equal("active", forge.Production_status);
        Assert.Equal(DeviceStatus.Offline, forge.Status);

        Assert.Equal($"Invalid Forge CSV row 2: {expectedProblem}", forge.Data_error);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains($"WARNING: Invalid Forge CSV row 2: {expectedProblem}"));
        Assert.Contains(forge.Data_error, forge.GetTelemetry().Summary);
    }

    [Fact]
    public void BadRowIsOnlyReportedOnceAsTheCsvLoops()
    {
        ForgeSystem forge = ForgeWithRows("700,99,100,active,20", "700,99,100,banana,20");

        for (int read = 0; read < 6; read++)
        {
            forge.ReadNextRow();
        }

        Assert.Single(forge.Alarms.Alarm_list, alarm => alarm.Contains("Invalid Forge CSV row 2"));
    }

    [Fact]
    public void GoodRowAfterBadRowClearsTheErrorText()
    {
        ForgeSystem forge = ForgeWithRows("700,99,100,banana,20", "720,98,100,active,20");

        forge.ReadNextRow();
        Assert.NotEqual("", forge.Data_error);
        Assert.Equal(DeviceStatus.Offline, forge.Status);

        forge.ReadNextRow();
        Assert.Equal("", forge.Data_error);
        Assert.Equal(720, forge.Temperature);
        Assert.Equal(DeviceStatus.Normal, forge.Status);
    }

    [Fact]
    public void ProductionWordWithSpacesIsAccepted()
    {
        ForgeSystem forge = ForgeWithRows("700,99,100, paused ,20");

        forge.ReadNextRow();

        Assert.Equal("paused", forge.Production_status);
        Assert.Equal("", forge.Data_error);
    }

    [Fact]
    public void MissingCsvDoesNotCrashAndRaisesOneAlarm()
    {
        ForgeSystem forge = new(Path.Combine(_directory, "does-not-exist.csv"));
        forge.StartMonitoring();

        forge.ReadNextRow();
        forge.ReadNextRow();

        Assert.Equal(DeviceStatus.Offline, forge.Status);
        Assert.Equal("Forge CSV is unavailable", forge.Data_error);
        Assert.Equal("CRITICAL: Forge CSV is unavailable", forge.Alarms.Active_alarms["CSV"]);
        Assert.Single(forge.Alarms.Alarm_list);
    }

    [Fact]
    public void HeaderOnlyCsvDoesNotCrashAndRaisesOneAlarm()
    {
        ForgeSystem forge = ForgeWithRows();

        forge.ReadNextRow();
        forge.ReadNextRow();

        Assert.Equal(DeviceStatus.Offline, forge.Status);
        Assert.Equal("Forge CSV has no data rows", forge.Data_error);
        Assert.Single(forge.Alarms.Alarm_list);
    }

    [Fact]
    public void EmptyCsvDoesNotCrash()
    {
        string path = Path.Combine(_directory, "empty.csv");
        File.WriteAllText(path, string.Empty);
        ForgeSystem forge = new(path);
        forge.StartMonitoring();

        forge.ReadNextRow();

        Assert.Equal(DeviceStatus.Offline, forge.Status);
        Assert.Equal("Forge CSV has no data rows", forge.Data_error);
    }

    [Fact]
    public void BadRowAlarmIsSentToTheDashboardAsAWarning()
    {
        ForgeSystem forge = ForgeWithRows("700,99,100,banana,20");

        forge.ReadNextRow();

        // ForgeBusAdapter publishes each alarm with this severity, so the bad row
        // shows as a Warning in Recent Alarms and Event History.
        string alarm = Assert.Single(forge.Alarms.Alarm_list);
        Assert.Equal("Warning", ForgeBusAdapter.SeverityOf(alarm));
    }
}
