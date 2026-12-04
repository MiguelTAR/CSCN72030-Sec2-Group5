using Roundtable_Hold_SCADA_HMI.Source.Messages;

namespace Roundtable_Hold_SCADA_HMI.Source.Interfaces;

public interface IDeviceCommandTarget
{
    string DeviceId { get; }

    CommandResultMessage HandleCommand(DeviceCommandMessage command);
}
