using Content.Shared.ActionBlocker;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Interaction;

namespace Content.Shared.DragDrop;

public abstract partial class SharedDragDropSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] protected readonly ClimbSystem TableClimbing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeAllEvent<DragDropRequestEvent>(OnDragDropRequestEvent);
    }

    private void OnDragDropRequestEvent(DragDropRequestEvent msg, EntitySessionEventArgs args)
    {
        var dragged = GetEntity(msg.Dragged);
        var target = GetEntity(msg.Target);

        if (Deleted(dragged) || Deleted(target))
            return;

        var user = args.SenderSession.AttachedEntity;

        // Route only self-drops here. In particular a cuffed climber must never reach
        // the general drag handlers for the table or an item sitting on it.
        if (user == dragged && TryComp<ClimbableComponent>(target, out var surface) && surface.IsTable)
        {
            TableClimbing.TryClimbTable(dragged, target, surface);
            return;
        }

        if (user == null || !_actionBlockerSystem.CanInteract(user.Value, target))
            return;

        // must be in range of both the target and the object they are drag / dropping
        // Client also does this check but ya know we gotta validate it.
        if (!_interaction.InRangeUnobstructed(user.Value, dragged, popup: true)
            || !_interaction.InRangeUnobstructed(user.Value, target, popup: true))
        {
            return;
        }

        var dragArgs = new DragDropDraggedEvent(user.Value, target);

        // trigger dragdrops on the dropped entity
        RaiseLocalEvent(dragged, ref dragArgs);

        if (dragArgs.Handled)
            return;

        var dropArgs = new DragDropTargetEvent(user.Value, dragged);

        // trigger dragdrops on the target entity (what you are dropping onto)
        RaiseLocalEvent(GetEntity(msg.Target), ref dropArgs);
    }
}
