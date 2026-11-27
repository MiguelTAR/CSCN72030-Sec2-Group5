namespace Roundtable_Hold_SCADA_HMI.Source.Communication
{
    public class RoundtableMessageBus : IMessageBus
    {
        private readonly Dictionary<Type, List<Delegate>>
            _subscribers = new();

        private readonly object _lock = new();

        public void Publish<TMessage>(TMessage message)
        {
            if (message == null)
            {
                throw new ArgumentNullException(
                    nameof(message)
                );
            }

            List<Delegate> handlers;

            lock (_lock)
            {
                Type messageType =
                    typeof(TMessage);

                if (!_subscribers.TryGetValue(
                    messageType,
                    out List<Delegate>? found))
                {
                    return;
                }

                handlers =
                    new List<Delegate>(found);
            }

            foreach (Delegate handler in handlers)
            {
                Action<TMessage> typedHandler =
                    (Action<TMessage>)handler;

                typedHandler(message);
            }
        }

        public IDisposable Subscribe<TMessage>(
            Action<TMessage> handler)
        {
            lock (_lock)
            {
                Type messageType =
                    typeof(TMessage);

                if (!_subscribers.ContainsKey(
                    messageType))
                {
                    _subscribers[messageType] =
                        new List<Delegate>();
                }

                _subscribers[messageType]
                    .Add(handler);
            }

            return new Subscription(
                () => Unsubscribe(handler)
            );
        }

        private void Unsubscribe<TMessage>(
            Action<TMessage> handler)
        {
            lock (_lock)
            {
                Type messageType =
                    typeof(TMessage);

                if (!_subscribers.TryGetValue(
                    messageType,
                    out List<Delegate>? handlers))
                {
                    return;
                }

                handlers.Remove(handler);

                if (handlers.Count == 0)
                {
                    _subscribers.Remove(
                        messageType
                    );
                }
            }
        }

        private class Subscription
            : IDisposable
        {
            private readonly Action _remove;

            private bool _disposed;

            public Subscription(
                Action remove)
            {
                _remove = remove;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _remove();

                _disposed = true;
            }
        }
    }
}