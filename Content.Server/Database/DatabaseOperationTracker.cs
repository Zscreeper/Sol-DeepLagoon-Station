using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server.Database;

/// <summary>Snapshots in-flight operations so new traffic cannot starve a drain.</summary>
internal sealed class DatabaseOperationTracker
{
    private readonly HashSet<TaskCompletionSource> _pending = new();

    public IDisposable Track()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pending)
            _pending.Add(completion);
        return new Operation(this, completion);
    }

    public Task WaitPendingAsync()
    {
        lock (_pending)
            return Task.WhenAll(_pending.Select(operation => operation.Task));
    }

    private void Complete(TaskCompletionSource completion)
    {
        lock (_pending)
        {
            _pending.Remove(completion);
            completion.TrySetResult();
        }
    }

    private sealed class Operation(DatabaseOperationTracker owner, TaskCompletionSource completion) : IDisposable
    {
        private DatabaseOperationTracker? _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Complete(completion);
    }
}
