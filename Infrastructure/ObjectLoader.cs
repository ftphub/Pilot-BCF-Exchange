using System;
using System.Threading.Tasks;
using Ascon.Pilot.SDK;

namespace PilotBcfExchange.Infrastructure
{
    internal sealed class ObjectLoader
    {
        private readonly IObjectsRepository _repository;

        public ObjectLoader(IObjectsRepository repository)
        {
            _repository = repository;
        }

        public Task<IDataObject> LoadAsync(Guid id, long minimumChangesetId = 0)
        {
            var observer = new SingleObjectObserver(id, minimumChangesetId);
            var subscription = _repository.SubscribeObjects(new[] { id }).Subscribe(observer);
            observer.SetSubscription(subscription);
            return observer.Task;
        }

        private sealed class SingleObjectObserver : IObserver<IDataObject>
        {
            private readonly Guid _id;
            private readonly long _minimumChangesetId;
            private readonly TaskCompletionSource<IDataObject> _completion;
            private IDisposable _subscription;
            private bool _finished;

            public SingleObjectObserver(Guid id, long minimumChangesetId)
            {
                _id = id;
                _minimumChangesetId = minimumChangesetId;
                _completion = new TaskCompletionSource<IDataObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            public Task<IDataObject> Task => _completion.Task;

            public void SetSubscription(IDisposable subscription)
            {
                _subscription = subscription;
                if (_finished)
                    _subscription.Dispose();
            }

            public void OnNext(IDataObject value)
            {
                if (value == null || value.Id != _id || value.State != DataState.Loaded)
                    return;

                if (value.LastChange() < _minimumChangesetId)
                    return;

                _finished = true;
                _completion.TrySetResult(value);
                _subscription?.Dispose();
            }

            public void OnError(Exception error)
            {
                _finished = true;
                _completion.TrySetException(error);
                _subscription?.Dispose();
            }

            public void OnCompleted()
            {
                if (_finished)
                    return;

                _finished = true;
                _completion.TrySetException(new InvalidOperationException("Pilot завершил загрузку объекта без результата."));
                _subscription?.Dispose();
            }
        }
    }
}
