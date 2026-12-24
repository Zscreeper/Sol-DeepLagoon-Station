using System;
using System.Threading.Tasks;
using Content.Server.Database;
using NUnit.Framework;

namespace Content.Tests.Server;

[TestFixture]
public sealed class DatabaseOperationTrackerTests
{
    [Test]
    public async Task DrainFinishesWhileLaterTrafficIsStillActive()
    {
        var tracker = new DatabaseOperationTracker();
        using var first = tracker.Track();
        var drain = tracker.WaitPendingAsync();
        using var later = tracker.Track();
        Assert.That(drain.IsCompleted, Is.False);
        first.Dispose();
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(tracker.WaitPendingAsync().IsCompleted, Is.False);
    }

    [Test]
    public async Task DrainWaitsForEveryOperationInSnapshot()
    {
        var tracker = new DatabaseOperationTracker();
        using var first = tracker.Track();
        using var second = tracker.Track();
        var drain = tracker.WaitPendingAsync();
        first.Dispose();
        Assert.That(drain.IsCompleted, Is.False);
        second.Dispose();
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(tracker.WaitPendingAsync().IsCompletedSuccessfully, Is.True);
    }

    [Test]
    public async Task FailedOperationReleasesDrainInFinally()
    {
        var tracker = new DatabaseOperationTracker();
        Task drain = Task.CompletedTask;
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var operation = tracker.Track();
            drain = tracker.WaitPendingAsync();
            throw new InvalidOperationException();
        });
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Test]
    public void EmptySnapshotDoesNotWaitForFutureOperations()
    {
        var tracker = new DatabaseOperationTracker();
        var drain = tracker.WaitPendingAsync();
        using var operation = tracker.Track();
        Assert.That(drain.IsCompletedSuccessfully, Is.True);
    }
}
