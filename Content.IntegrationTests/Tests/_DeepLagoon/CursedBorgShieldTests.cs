using Content.Shared._Mono.PersonalShield;
using Content.Shared.Damage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class CursedBorgShieldTests
{
    [Test]
    public async Task DrakeAbsorbsDirectDamageAndFractures()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, Destructive = true });
        var map = await pair.CreateTestMap();
        var e = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var borg = e.SpawnAttachedTo("DLCursedBorgServiceDrake", map.GridCoords);
            var shield = e.GetComponent<PersonalShieldComponent>(borg);
            var action = new PersonalShieldActionEvent { Performer = borg };
            e.EventBus.RaiseLocalEvent(borg, action);
            Assert.That(action.Handled && shield.Activated, Is.True);
            e.System<SharedPersonalShieldSystem>().Update(shield.Shield.SpinupTime);
            Assert.That(shield.IsUp, Is.True);
            var hit = new DamageSpecifier();
            hit.DamageDict["Blunt"] = 20;
            var damage = new BeforeDamageChangedEvent(hit);
            e.EventBus.RaiseLocalEvent(borg, ref damage);
            Assert.That(damage.Cancelled, Is.True);
            Assert.That(shield.Runtime.Charge, Is.EqualTo(shield.Shield.MaxCharge - 20));
            hit.DamageDict["Blunt"] = 200;
            damage = new BeforeDamageChangedEvent(hit);
            e.EventBus.RaiseLocalEvent(borg, ref damage);
            Assert.That(shield.IsUp || shield.Activated, Is.False);
            Assert.That(shield.Runtime.Offline, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }
}
