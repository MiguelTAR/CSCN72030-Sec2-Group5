namespace Roundtable_Hold_SCADA_HMI.Source.Communication
{
    public interface IMessageBus
    {
        void Publish<TMessage>(TMessage message);

        IDisposable Subscribe<TMessage>(
            Action<TMessage> handler
        );
    }
}