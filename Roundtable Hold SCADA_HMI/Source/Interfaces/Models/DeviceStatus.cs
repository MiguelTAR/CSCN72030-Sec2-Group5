namespace Roundtable_Hold_SCADA_HMI.Source.Models
{
    public enum DeviceStatus
    {
        // The module is not connected or has no usable data.
        Offline,

        // The module is online and operating safely.
        Normal,

        // The module requires attention.
        Warning,

        // The module has a serious or unsafe condition.
        Critical
    }
}