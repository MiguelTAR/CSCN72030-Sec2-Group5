using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace RoundtableHold.Tests;

// Tests for the Forge's smoke reading and iron stock.
public sealed class ForgeSmokeIronTests
{
    // Normal temperature, fuel and health, with the given smoke level.
    private static void SetSmoke(ForgeSystem forge, int smoke)
    {
        forge.Temperature = 700;
        forge.Fuel_level = 99;
        forge.Equipment_health = 100;
        forge.Smoke_level = smoke;
        forge.CheckStatus();
    }

    // ---------- Smoke ----------

    [Fact]
    public void SmokeOf80IsStillNormal()
    {
        ForgeSystem forge = new();

        SetSmoke(forge, 80);

        Assert.Equal("Normal", forge.Smoke_status);
        Assert.Equal(DeviceStatus.Normal, forge.Status);
        Assert.Empty(forge.Alarms.Alarm_list);
    }

    [Fact]
    public void SmokeAbove80RaisesWarningAlarm()
    {
        ForgeSystem forge = new();

        SetSmoke(forge, 100);

        Assert.Equal("Warning", forge.Smoke_status);
        Assert.Equal(DeviceStatus.Warning, forge.Status);
        Assert.Equal("WARNING: Smoke at 100 ppm", forge.Alarms.Active_alarms["Smoke"]);
    }

    [Fact]
    public void SmokeAt150RaisesCriticalAlarm()
    {
        ForgeSystem forge = new();

        SetSmoke(forge, 150);

        Assert.Equal("Critical", forge.Smoke_status);
        Assert.Equal(DeviceStatus.Critical, forge.Status);
        Assert.Equal("CRITICAL: Smoke at 150 ppm", forge.Alarms.Active_alarms["Smoke"]);
    }

    [Fact]
    public void SmokeAlarmClearsWhenSmokeIsNormalAgain()
    {
        ForgeSystem forge = new();

        SetSmoke(forge, 165);
        SetSmoke(forge, 20);

        Assert.Empty(forge.Alarms.Active_alarms);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CLEARED: Smoke back to normal at 20 ppm"));
        Assert.Equal("Smoke", forge.Alarms.Alarm_readings[^1]);
    }

    [Fact]
    public void StartIsRefusedWhileSmokeIsCritical()
    {
        ForgeSystem forge = new();
        SetSmoke(forge, 200);

        Assert.Equal("Cannot start: smoke level is too high.", forge.StartProduction());
    }

    [Fact]
    public void CsvSmokeColumnIsRead()
    {
        ForgeSystem forge = new();
        forge.StartMonitoring();

        // Rows 1-4 of ForgeData.csv: smoke 20, 30, 100, 165.
        for (int row = 0; row < 4; row++)
        {
            forge.ReadNextRow();
        }

        Assert.Equal(165, forge.Smoke_level);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("WARNING: Smoke at 100 ppm"));
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CRITICAL: Smoke at 165 ppm"));
    }

    // ---------- Iron ----------

    [Fact]
    public void ForgeStartsWithFullIronStock()
    {
        ForgeSystem forge = new();

        Assert.Equal(30, forge.Iron_units);
        Assert.Equal(750, forge.Iron_weight_kg);
    }

    [Fact]
    public void IronIsUsedOnlyWhileRunning()
    {
        ForgeSystem forge = new();
        forge.StartMonitoring();

        // ForgeData.csv rows 1-8 have production active on rows 2, 3, 6, 7 and 8.
        for (int row = 0; row < 8; row++)
        {
            forge.ReadNextRow();
        }

        Assert.Equal(25, forge.Iron_units);
    }

    [Fact]
    public void LowIronRaisesWarningAndDeliveryClearsIt()
    {
        ForgeSystem forge = new();
        forge.Iron_units = 3;
        SetSmoke(forge, 20);

        Assert.Equal("Warning", forge.Iron_status);
        Assert.Equal(DeviceStatus.Warning, forge.Status);
        Assert.Equal("WARNING: Iron stock at 75 kg", forge.Alarms.Active_alarms["Iron stock"]);

        Assert.Equal("Iron received: 10 units. Stock is now 13 units (325 kg).", forge.ReceiveIron(10));

        Assert.Equal("Normal", forge.Iron_status);
        Assert.Equal(DeviceStatus.Normal, forge.Status);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CLEARED: Iron stock back to normal at 325 kg"));
    }

    [Fact]
    public void IronNeverGoesBelowZero()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        File.WriteAllLines(path, new[]
        {
            "temperature,fuel_level,equipment_health,production_status,smoke_ppm",
            "700,99,100,active,20"
        });

        try
        {
            ForgeSystem forge = new(path);
            forge.Iron_units = 1;
            forge.StartMonitoring();

            forge.ReadNextRow();
            forge.ReadNextRow();
            forge.ReadNextRow();

            Assert.Equal(0, forge.Iron_units);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void StartIsRefusedWithNoIron()
    {
        ForgeSystem forge = new();
        forge.Iron_units = 0;
        SetSmoke(forge, 20);

        Assert.Equal("Cannot start: no iron in stock.", forge.StartProduction());
    }

    [Fact]
    public void InvalidIronDeliveriesAreRejected()
    {
        ForgeSystem forge = new();

        Assert.Equal("Invalid delivery: must be at least 1 unit of iron.", forge.ReceiveIron(0));
        Assert.Equal("Invalid delivery: must be at least 1 unit of iron.", forge.ReceiveIron(-5));
        Assert.Equal("Invalid delivery: at most 1000 units at a time.", forge.ReceiveIron(5000));
        Assert.Equal(30, forge.Iron_units);
    }
}
