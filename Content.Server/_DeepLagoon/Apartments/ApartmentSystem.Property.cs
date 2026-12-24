using System.Linq;
using System.Threading.Tasks;
using Content.Shared._DeepLagoon.Apartments;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Apartments;

public sealed partial class ApartmentSystem
{
    internal Instance? PropertyApartment(ICommonSession session)
    {
        if (!Enabled || _closingPersistence || !_visits.TryGetValue(session.UserId, out var visit) ||
            session.AttachedEntity != visit.Body || !Exists(visit.Body) || Transform(visit.Body).GridUid != visit.Apartment.Grid ||
            HasComp<ApartmentTripPendingComponent>(visit.Body))
            return null;

        return visit.Apartment;
    }

    internal ApartmentPlacement[] CapturePropertyLayout(ICommonSession session, Instance instance)
    {
        if (!CanManage(session) || PropertyApartment(session) != instance || !PrepareSharedStorage(session, instance))
            throw new ArgumentException("forbidden");

        RegisterMapFurniture(instance);
        return CurrentLayout(instance).ToArray();
    }

    internal Task<string?> ApplyPropertyLayout(ICommonSession session, Instance instance, IReadOnlyList<ApartmentPlacement> preset)
    {
        if (!CanManage(session) || PropertyApartment(session) != instance || !PrepareSharedStorage(session, instance))
            throw new ArgumentException("forbidden");

        RegisterMapFurniture(instance);
        var positions = preset.ToDictionary(p => p.Id);
        var layout = CurrentLayout(instance);
        for (var index = 0; index < layout.Count; index++)
        {
            var old = layout[index];
            if (positions.TryGetValue(old.Id, out var saved) && old.Furniture == saved.Furniture)
                layout[index] = saved;
        }

        // A preset moves currently placed identities. Entries that were stored, sold or lost cannot spawn new objects.
        var hadEditor = _editors.TryGetValue(session.UserId, out var token);
        if (!hadEditor)
            _editors[session.UserId] = token = Guid.NewGuid();

        var apply = ApplyAsync(session, token, instance.Delta.Revision, layout);
        if (!hadEditor)
            _editors.Remove(session.UserId);
        return apply;
    }

    internal Task<bool> SavePropertyApartment(ICommonSession session, Instance instance) =>
        CanManage(session) && PropertyApartment(session) == instance
            ? SaveApartmentAsync(instance, ApartmentSaveReason.Decoration) : Task.FromResult(false);
}
