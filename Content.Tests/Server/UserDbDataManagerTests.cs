using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Database;
using Moq;
using NUnit.Framework;
using Robust.Shared.Log;
using Robust.Shared.Player;

namespace Content.Tests.Server;

[TestFixture]
public sealed class UserDbDataManagerTests
{
    [Test]
    public void DisconnectOnlyCancelsTheMatchingLoadOnce()
    {
        var manager = new UserDbDataManager();
        typeof(UserDbDataManager).GetField("_sawmill", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, Mock.Of<ISawmill>());
        var first = Mock.Of<ICommonSession>();
        var next = Mock.Of<ICommonSession>(s => s.UserId == first.UserId);
        var disconnects = 0;
        var token = CancellationToken.None;
        manager.AddOnPlayerDisconnect(_ => disconnects++);
        manager.AddOnLoadPlayer((_, cancellation) =>
        {
            token = cancellation;
            return Task.Delay(Timeout.Infinite, cancellation);
        });

        manager.ClientDisconnected(first);
        Assert.That(disconnects, Is.Zero);
        manager.ClientConnected(first);
        manager.ClientDisconnected(first);
        Assert.That(token.IsCancellationRequested, Is.True);
        manager.ClientDisconnected(first);
        Assert.That(disconnects, Is.EqualTo(1));

        manager.ClientConnected(next);
        var load = manager.GetLoadTask(next);
        manager.ClientDisconnected(first);
        Assert.That(manager.GetLoadTask(next), Is.SameAs(load));
        Assert.That(token.IsCancellationRequested, Is.False);
        manager.ClientDisconnected(next);
        Assert.That(token.IsCancellationRequested, Is.True);
        Assert.That(disconnects, Is.EqualTo(2));
    }
}
