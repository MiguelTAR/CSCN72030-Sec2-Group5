using Roundtable_Hold_SCADA_HMI.Source.Interfaces;
using Roundtable_Hold_SCADA_HMI.Source.Messages;

namespace Roundtable_Hold_SCADA_HMI.Source.Communication;

public sealed class DeviceCommandRouter : IDisposable
{
    private readonly IMessageBus _messageBus;
    private readonly Dictionary<string, IDeviceCommandTarget> _targets;
    private readonly IDisposable _subscription;

    public DeviceCommandRouter(
        IMessageBus messageBus,
        IEnumerable<IDeviceCommandTarget> targets)
    {
        _messageBus = messageBus ??
            throw new ArgumentNullException(nameof(messageBus));
        ArgumentNullException.ThrowIfNull(targets);

        _targets = targets.ToDictionary(
            target => target.DeviceId,
            StringComparer.Ordinal);
        _subscription = _messageBus.Subscribe<DeviceCommandMessage>(RouteCommand);
    }

    public void Dispose() => _subscription.Dispose();

    private void RouteCommand(DeviceCommandMessage command)
    {
        CommandResultMessage result;
        if (_targets.TryGetValue(command.TargetDeviceId, out IDeviceCommandTarget? target))
        {
            result = target.HandleCommand(command);
        }
        else
        {
            result = new CommandResultMessage
            {
                DeviceId = command.TargetDeviceId,
                CommandName = command.CommandName,
                Success = false,
                ResultMessage = $"Failure: No command handler is registered for {command.TargetDeviceId}.",
                Timestamp = DateTime.Now
            };
        }

        result.CommandName = command.CommandName;
        _messageBus.Publish(result);
    }
}
