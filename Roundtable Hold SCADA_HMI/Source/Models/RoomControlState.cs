namespace Roundtable_Hold_SCADA_HMI.Source.Models;

internal sealed class RoomControlState
{
    private bool _doorOverridden;
    private bool _lightingOverridden;
    private bool _doorForcedOpen;

    public string DoorState { get; private set; } = "Closed";
    public bool LightingOn { get; private set; } = true;
    public bool DoorForcedOpen => _doorForcedOpen;

    public bool TryExecuteCommand(string command, out string result)
    {
        switch (command)
        {
            case "Open Door":
                DoorState = "Open";
                _doorOverridden = true;
                _doorForcedOpen = false;
                result = "Door opened.";
                return true;
            case "Close Door":
                DoorState = "Closed";
                _doorOverridden = true;
                _doorForcedOpen = false;
                result = "Door closed.";
                return true;
            case "Lights On":
            case "Light On":
                LightingOn = true;
                _lightingOverridden = true;
                result = "Lighting turned on.";
                return true;
            case "Lights Off":
            case "Light Off":
                LightingOn = false;
                _lightingOverridden = true;
                result = "Lighting turned off.";
                return true;
            default:
                result = string.Empty;
                return false;
        }
    }

    public void ResetSensorOverrides()
    {
        _doorOverridden = false;
        _lightingOverridden = false;
        _doorForcedOpen = false;
    }

    public void UpdateFromSensors(string? doorState, bool? lightingOn)
    {
        if (!_doorOverridden && doorState is not null)
        {
            _doorForcedOpen = doorState == "ForcedOpen";
            DoorState = doorState is "Open" or "ForcedOpen" or "Unlocked"
                ? "Open"
                : "Closed";
        }

        if (!_lightingOverridden && lightingOn.HasValue)
        {
            LightingOn = lightingOn.Value;
        }
    }

    public IReadOnlyList<TelemetryMetric> CreateMetrics(DeviceStatus roomStatus) =>
    [
        new(
            "Door",
            DoorState,
            string.Empty,
            null,
            roomStatus == DeviceStatus.Offline
                ? DeviceStatus.Offline
                : _doorForcedOpen
                    ? DeviceStatus.Critical
                    : DeviceStatus.Normal),
        new(
            "Lighting",
            LightingOn ? "On" : "Off",
            string.Empty,
            null,
            roomStatus == DeviceStatus.Offline
                ? DeviceStatus.Offline
                : DeviceStatus.Normal)
    ];
}
