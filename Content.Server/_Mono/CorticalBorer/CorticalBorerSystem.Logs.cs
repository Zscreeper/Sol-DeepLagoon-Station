using Content.Shared._Mono.CorticalBorer;
using Content.Shared.Database;
using Content.Shared.Mind;
using Robust.Shared.Player;

namespace Content.Server._Mono.CorticalBorer;

public sealed partial class CorticalBorerSystem
{
    [Dependency] private ISharedPlayerManager _players = default!;

    // During control the host's session is attached to a temporary entity and the borer's to the host.
    private (EntityStringRepresentation Borer, EntityStringRepresentation Host) Participants(
        Entity<CorticalBorerComponent> borer, EntityUid host)
    {
        var wormInfo = ToPrettyString(borer.Owner);
        var hostInfo = ToPrettyString(host);
        if (!borer.Comp.ControlingHost || !TryComp<CorticalBorerInfestedComponent>(host, out var infested))
            return (wormInfo, hostInfo);

        return (wormInfo with { Session = Session(infested.BorerMindId) },
            hostInfo with { Session = Session(infested.OrigininalMindId) });
    }

    private ICommonSession? Session(EntityUid? mind) =>
        TryComp<MindComponent>(mind, out var component) && _players.TryGetSessionById(component.UserId, out var session)
            ? session : null;

    internal void InfestAndLog(Entity<CorticalBorerComponent> borer, EntityUid host, bool transformed = false)
    {
        if (!InfestTarget(borer, host))
        {
            LogInfestationFailure(borer, host, "не удалось проникнуть в тело");
            return;
        }

        var action = transformed ? "перешёл в новое тело после превращения" : "заразил носителя";
        _admin.Add(LogType.CorticalBorer, LogImpact.High,
            $"Червь {ToPrettyString(borer):borer} {action:action} {ToPrettyString(host):host}.");
    }

    private void LogInfestationFailure(EntityUid borer, EntityUid host, string reason) =>
        _admin.Add(LogType.CorticalBorer, LogImpact.Low,
            $"Червь {ToPrettyString(borer):borer} не завершил заражение цели {ToPrettyString(host):host}. Причина — {reason:reason}.");

    public override bool TryEjectBorer(Entity<CorticalBorerComponent> ent,
        BorerExitReason reason = BorerExitReason.Voluntary, EntityUid? surgeon = null)
    {
        if (ent.Comp.Host is not { } host)
            return false;

        var (borerInfo, hostInfo) = Participants(ent, host);
        if (!base.TryEjectBorer(ent, reason, surgeon))
            return false;

        if (surgeon is { } user)
        {
            _admin.Add(LogType.CorticalBorer, LogImpact.High,
                $"Хирург {ToPrettyString(user):surgeon} извлёк червя {borerInfo:borer} из носителя {hostInfo:host}.");
            return true;
        }

        var cause = reason switch
        {
            BorerExitReason.HeadRemoved => "отделение головы",
            BorerExitReason.MindRemoved => "разум покинул тело",
            BorerExitReason.Polymorph => "превращение носителя",
            BorerExitReason.Surgery => "операция",
            _ => "добровольно",
        };
        _admin.Add(LogType.CorticalBorer, LogImpact.Medium,
            $"Червь {borerInfo:borer} покинул носителя {hostInfo:host}. Причина — {cause:reason}.");
        return true;
    }
}
