using Roundtable_Hold_SCADA_HMI.Source.Forge;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace RoundtableHold.Tests;

// Tests for the Forge logic itself (ForgeSystem + ForgeCommands + ForgeAlarms),
// without the message bus or the dashboard.
public sealed class ForgeSystemTests
{
    // Puts one set of readings into the forge and checks them,
    // the same way ReadNextRow does after reading a CSV row.
    private static void SetReadings(ForgeSystem forge, int temperature, int fuel, int health)
    {
        forge.Temperature = temperature;
        forge.Fuel_level = fuel;
        forge.Equipment_health = health;
        forge.CheckStatus();
    }

    // ---------- Normal / Warning / Critical ----------

    [Fact]
    public void NormalReadingsGiveNormalStatusAndNoAlarms()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 700, 99, 100);

        Assert.Equal(DeviceStatus.Normal, forge.Status);
        Assert.Equal("Normal", forge.Temperature_status);
        Assert.Equal("Normal", forge.Fuel_level_status);
        Assert.Equal("Normal", forge.Equipment_health_status);
        Assert.Empty(forge.Alarms.Alarm_list);
        Assert.Empty(forge.Alarms.Active_alarms);
    }

    [Fact]
    public void TemperatureOf800IsStillNormal()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 800, 99, 100);

        Assert.Equal("Normal", forge.Temperature_status);
        Assert.Equal(DeviceStatus.Normal, forge.Status);
    }

    [Fact]
    public void TemperatureAboveWarningRaisesWarningAlarm()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 803, 99, 100);

        Assert.Equal("Warning", forge.Temperature_status);
        Assert.Equal(DeviceStatus.Warning, forge.Status);
        string alarm = Assert.Single(forge.Alarms.Alarm_list);
        Assert.Contains("WARNING: Temperature at 803C", alarm);
        Assert.Equal("WARNING: Temperature at 803C", forge.Alarms.Active_alarms["Temperature"]);
    }

    [Fact]
    public void LowFuelAndLowHealthRaiseWarningAlarms()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 700, 50, 70);

        Assert.Equal("Warning", forge.Fuel_level_status);
        Assert.Equal("Warning", forge.Equipment_health_status);
        Assert.Equal(DeviceStatus.Warning, forge.Status);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("WARNING: Fuel at 50%"));
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("WARNING: Equipment health at 70%"));
        Assert.Equal(2, forge.Alarms.Active_alarms.Count);
    }

    [Fact]
    public void TemperatureAtCriticalRaisesCriticalAlarm()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 850, 99, 100);

        Assert.Equal("Critical", forge.Temperature_status);
        Assert.Equal(DeviceStatus.Critical, forge.Status);
        Assert.Contains("CRITICAL: Temperature at 850C", Assert.Single(forge.Alarms.Alarm_list));
    }

    [Fact]
    public void FuelBelowCriticalAndHealthAtCriticalRaiseCriticalAlarms()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 700, 29, 50);

        Assert.Equal("Critical", forge.Fuel_level_status);
        Assert.Equal("Critical", forge.Equipment_health_status);
        Assert.Equal(DeviceStatus.Critical, forge.Status);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CRITICAL: Fuel at 29%"));
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CRITICAL: Equipment health at 50%"));
    }

    [Fact]
    public void AlarmIsNotRepeatedWhileReadingStaysInTheSameState()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 860, 99, 100);
        SetReadings(forge, 870, 99, 100);
        SetReadings(forge, 880, 99, 100);

        Assert.Single(forge.Alarms.Alarm_list);
    }

    [Fact]
    public void WarningThatBecomesCriticalReplacesTheActiveAlarm()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 803, 99, 100);
        SetReadings(forge, 860, 99, 100);

        Assert.Equal(2, forge.Alarms.Alarm_list.Count);
        Assert.Equal("CRITICAL: Temperature at 860C", forge.Alarms.Active_alarms["Temperature"]);
        Assert.Single(forge.Alarms.Active_alarms);
    }

    [Fact]
    public void CriticalThatImprovesToWarningBecomesAWarningAlarm()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 860, 99, 100);
        SetReadings(forge, 820, 99, 100);

        Assert.Equal("WARNING: Temperature at 820C", forge.Alarms.Active_alarms["Temperature"]);
        Assert.Equal(DeviceStatus.Warning, forge.Status);
    }

    [Fact]
    public void AlarmClearsWhenReadingReturnsToNormal()
    {
        ForgeSystem forge = new();

        SetReadings(forge, 860, 25, 45);
        SetReadings(forge, 25, 100, 95);

        Assert.Equal(DeviceStatus.Normal, forge.Status);
        Assert.Empty(forge.Alarms.Active_alarms);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CLEARED: Temperature back to normal at 25C"));
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CLEARED: Fuel back to normal at 100%"));
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CLEARED: Equipment health back to normal at 95%"));
    }

    [Fact]
    public void CsvRunRaisesWarningCriticalAndClearsThem()
    {
        ForgeSystem forge = new();
        forge.StartMonitoring();

        // ForgeData.csv has 10 data rows: normal, warning, critical, emergency, then normal again.
        for (int row = 0; row < 10; row++)
        {
            forge.ReadNextRow();
        }

        List<string> alarms = forge.Alarms.Alarm_list;
        Assert.Contains(alarms, alarm => alarm.Contains("WARNING: Temperature at 803C"));
        Assert.Contains(alarms, alarm => alarm.Contains("CRITICAL: Temperature at 850C"));
        Assert.Contains(alarms, alarm => alarm.Contains("CRITICAL: Emergency stop reported by the forge"));
        Assert.Contains(alarms, alarm => alarm.Contains("CLEARED: Temperature back to normal at 25C"));

        // The last row is normal again, so only the emergency stop is still active
        // until a worker resets it.
        Assert.Equal(DeviceStatus.Normal, forge.Status);
        Assert.Equal(["Emergency"], forge.Alarms.Active_alarms.Keys);
        Assert.Equal("Emergency cleared. Forge is stopped and ready.", forge.ResetEmergency());
        Assert.Empty(forge.Alarms.Active_alarms);
    }

    // ---------- Valid and invalid commands ----------

    [Fact]
    public void AdjustTemperatureAcceptsAValidTarget()
    {
        ForgeSystem forge = new();

        Assert.Equal("Temperature set to 600C.", forge.AdjustTemperature(600));
        Assert.Equal(600, forge.Target_temperature);
    }

    [Fact]
    public void AdjustTemperatureRejectsBelowZero()
    {
        ForgeSystem forge = new();

        Assert.Equal("Invalid temperature: cannot be below 0.", forge.AdjustTemperature(-5));
        Assert.Null(forge.Target_temperature);
    }

    [Fact]
    public void AdjustTemperatureRejectsCriticalOrAbove()
    {
        ForgeSystem forge = new();

        Assert.Equal("Invalid temperature: must be below 850.", forge.AdjustTemperature(850));
        Assert.Equal("Invalid temperature: must be below 850.", forge.AdjustTemperature(2000));
        Assert.Null(forge.Target_temperature);
    }

    [Fact]
    public void StartIsRefusedWhileFuelIsCritical()
    {
        ForgeSystem forge = new();
        SetReadings(forge, 700, 10, 100);

        Assert.Equal("Cannot start: fuel is too low.", forge.StartProduction());
        Assert.NotEqual("active", forge.Production_status);
    }

    [Fact]
    public void StartPauseStopWorkInOrder()
    {
        ForgeSystem forge = new();
        SetReadings(forge, 700, 99, 100);

        Assert.Equal("Production started.", forge.StartProduction());
        Assert.Equal("Production paused.", forge.PauseProduction());
        Assert.Equal("Production stopped.", forge.StopProduction());
        Assert.Equal("Production is already stopped.", forge.StopProduction());
    }

    [Fact]
    public void EmergencyShutdownRaisesActiveAlarmAndResetClearsIt()
    {
        ForgeSystem forge = new();
        SetReadings(forge, 700, 99, 100);

        Assert.Equal("EMERGENCY SHUTDOWN: forge stopped.", forge.EmergencyShutdown());
        Assert.Contains("Emergency", forge.Alarms.Active_alarms.Keys);
        Assert.Equal("Cannot start: forge is emergency stopped.", forge.StartProduction());

        Assert.Equal("Emergency cleared. Forge is stopped and ready.", forge.ResetEmergency());
        Assert.Empty(forge.Alarms.Active_alarms);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("CLEARED: Emergency stop reset"));
    }

    [Fact]
    public void ResetIsRefusedWhileAReadingIsCritical()
    {
        ForgeSystem forge = new();
        SetReadings(forge, 860, 99, 100);
        forge.EmergencyShutdown();

        Assert.Equal("Cannot reset: a reading is still critical.", forge.ResetEmergency());
        Assert.Contains("Emergency", forge.Alarms.Active_alarms.Keys);
    }

    [Fact]
    public void ResetWithNoEmergencyDoesNothing()
    {
        ForgeSystem forge = new();

        Assert.Equal("Nothing to reset: no emergency stop is active.", forge.ResetEmergency());
    }

    // ---------- Limit commands ----------

    [Fact]
    public void ChangeTemperatureLimitsAppliesAndRechecksReadings()
    {
        ForgeSystem forge = new();
        SetReadings(forge, 780, 99, 100);
        Assert.Equal(DeviceStatus.Normal, forge.Status);

        string result = forge.ChangeTemperatureLimits(750, 900);

        Assert.Equal("Temperature limits set: Warning above 750C, Critical at 900C.", result);
        Assert.Equal(750, forge.Config.Temp_warning);
        Assert.Equal(900, forge.Config.Temp_critical);
        // 780 is now above the new warning limit, so a warning alarm appears straight away.
        Assert.Equal(DeviceStatus.Warning, forge.Status);
        Assert.Contains(forge.Alarms.Alarm_list, alarm => alarm.Contains("WARNING: Temperature at 780C"));
    }

    [Fact]
    public void ChangeTemperatureLimitsRejectsWarningNotBelowCritical()
    {
        ForgeSystem forge = new();

        Assert.Equal(
            "Invalid limits: warning must be lower than critical.",
            forge.ChangeTemperatureLimits(900, 850));
        Assert.Equal(800, forge.Config.Temp_warning);
        Assert.Equal(850, forge.Config.Temp_critical);
    }

    [Fact]
    public void ChangeTemperatureLimitsRejectsOutOfRange()
    {
        ForgeSystem forge = new();

        Assert.Equal(
            "Invalid limits: temperature limits must be between 0 and 1500C.",
            forge.ChangeTemperatureLimits(800, 1600));
        Assert.Equal(
            "Invalid limits: temperature limits must be between 0 and 1500C.",
            forge.ChangeTemperatureLimits(-10, 850));
        Assert.Equal(850, forge.Config.Temp_critical);
    }

    [Fact]
    public void ChangeFuelLimitsValidAndInvalid()
    {
        ForgeSystem forge = new();

        Assert.Equal("Fuel limits set: Warning at 40%, Critical below 20%.", forge.ChangeFuelLimits(40, 20));
        Assert.Equal(40, forge.Config.Fuel_warning);
        Assert.Equal(20, forge.Config.Fuel_critical);

        Assert.Equal("Invalid limits: critical must be lower than warning.", forge.ChangeFuelLimits(20, 40));
        Assert.Equal("Invalid limits: fuel limits must be between 0 and 100%.", forge.ChangeFuelLimits(120, 20));
        Assert.Equal(40, forge.Config.Fuel_warning);
    }

    [Fact]
    public void ChangeHealthLimitsValidAndInvalid()
    {
        ForgeSystem forge = new();

        Assert.Equal("Health limits set: Warning at 60%, Critical at 40%.", forge.ChangeHealthLimits(60, 40));
        Assert.Equal(60, forge.Config.Health_warning);
        Assert.Equal(40, forge.Config.Health_critical);

        Assert.Equal("Invalid limits: critical must be lower than warning.", forge.ChangeHealthLimits(40, 40));
        Assert.Equal("Invalid limits: health limits must be between 0 and 100%.", forge.ChangeHealthLimits(60, -1));
        Assert.Equal(40, forge.Config.Health_critical);
    }
}
