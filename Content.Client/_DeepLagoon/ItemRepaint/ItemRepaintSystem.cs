using Content.Shared._DeepLagoon.ItemRepaint;
using Content.Shared.Item;
using Robust.Client.GameObjects;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations;

namespace Content.Client._DeepLagoon.ItemRepaint;

public sealed partial class ItemRepaintSystem : EntitySystem
{
    [Dependency] private SharedItemSystem _items = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ItemRepaintComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<ItemRepaintComponent> item, ref AfterAutoHandleStateEvent args)
    {
        if (item.Comp.Selected < 0 || item.Comp.Selected >= item.Comp.Variants.Count ||
            !TryComp<SpriteComponent>(item, out var sprite))
            return;

        var path = SpriteSpecifierSerializer.TextureRoot / item.Comp.Variants[item.Comp.Selected].Sprite;
        var rsi = _resources.GetResource<RSIResource>(path).RSI;
        if (sprite.BaseRSI == rsi)
            return;

        // Keep the gun visualizer's current bolt state and magazine visibility.
        _sprites.SetBaseRsi((item.Owner, sprite), rsi);
        _sprites.QueueUpdateIsInert((item.Owner, sprite));
        _items.VisualsChanged(item.Owner);
    }
}
