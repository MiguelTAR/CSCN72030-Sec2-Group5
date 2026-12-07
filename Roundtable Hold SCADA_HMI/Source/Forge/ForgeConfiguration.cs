namespace Roundtable_Hold_SCADA_HMI.Source.Forge;

internal sealed class ForgeConfiguration
{
    public int TempWarning { get; set; } = 800;
    public int TempCritical { get; set; } = 850;
    public int FuelWarning { get; set; } = 50;
    public int FuelCritical { get; set; } = 30;
    public int HealthWarning { get; set; } = 70;
    public int HealthCritical { get; set; } = 50;
    public int IronLowStockThresholdKg { get; set; } = 100;
    public int IronWeightPerUnitKg { get; set; } = 25;
    public int InitialIronInventory { get; set; } = 30;
}
