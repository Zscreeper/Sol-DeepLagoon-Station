using Content.Server._DeepLagoon.Reconstruction;

namespace Content.Server.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    [Dependency] private ItemHistorySystem _itemHistory = default!;

    protected override void UpdateAmmoCount(EntityUid uid, bool prediction = true)
    {
        if (_itemHistory.Enabled)
            _itemHistory.CaptureAmmo(uid);
    }
}
