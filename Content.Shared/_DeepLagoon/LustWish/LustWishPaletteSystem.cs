using Content.Shared.Actions;

namespace Content.Shared._DeepLagoon.LustWish;

public sealed partial class LustWishPaletteSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<LustWishPaletteComponent, GetItemActionsEvent>((Entity<LustWishPaletteComponent> ent, ref GetItemActionsEvent ev) =>
        {
            if (ev.InHands)
            {
                ev.AddAction(ref ent.Comp.ColorAction, "ActionLustWishChooseColor");
                Dirty(ent, ent.Comp);
            }
        });
    }
}
