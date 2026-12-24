using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Content.Server.Administration.Logs;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared.Charges.Components;
using Content.Shared.Database;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._Mono.ShipRepair;

/// <summary>One synchronous operation context. Never hold a scope across an await or iterator yield.</summary>
public sealed record ShipRepairAuditContext(string Source, EntityUid? Actor = null, EntityUid? Tool = null,
    Guid User = default, string Details = "", int? ChargesBefore = null)
{
    public Guid Operation { get; } = Guid.NewGuid();
}

/// <summary>Search for SRD in construction admin logs or the system.ship_repair_audit server sawmill.</summary>
public sealed partial class ShipRepairAuditSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLogs = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    private static readonly JsonSerializerOptions AuditJson = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    public ShipRepairAuditContext? Current { get; private set; }

    public IDisposable BeginScope(ShipRepairAuditContext context)
    {
        var scope = new Scope(this, Current);
        Current = context;
        return scope;
    }

    private sealed class Scope(ShipRepairAuditSystem owner, ShipRepairAuditContext? previous) : IDisposable
    {
        public void Dispose() => owner.Current = previous;
    }

    public string Describe(EntityUid? uid)
    {
        if (uid is not { } entity) return "none";
        try
        {
            if (!TryComp(entity, out MetaDataComponent? metadata)) return $"uid={entity} deleted=true";
            var result = $"uid={entity} net={GetNetEntity(entity)} name={Quote(metadata.EntityName)} prototype={metadata.EntityPrototype?.ID ?? "none"}";
            if (TryComp(entity, out TransformComponent? transform))
                result += $" map={transform.MapID} grid={transform.GridUid} local={transform.LocalPosition} world={_transform.GetWorldPosition(transform)}";
            if (TryComp<ShipRepairOriginComponent>(entity, out var origin))
                result += $" lineage={origin.Identity} generation={origin.Generation}";
            return result;
        }
        catch (Exception)
        {
            return $"uid={entity} details=unavailable";
        }
    }

    public static string Quote(string text) => JsonSerializer.Serialize(text, AuditJson);

    public string Tile(int type)
    {
        return _tiles.TryGetDefinition(type, out var definition) ? $"{definition.ID}({type})" : $"unknown({type})";
    }

    public int? Charges(EntityUid tool) => TryComp<LimitedChargesComponent>(tool, out var charges) ? charges.Charges : null;

    /// <summary>Logging must never roll back or report failure for an already committed repair.</summary>
    public void Write(string outcome, EntityUid? grid, EntityUid? entity, string details,
        ShipRepairAuditContext? context = null)
    {
        try
        {
            context ??= Current ?? new ShipRepairAuditContext("internal");
            var user = context.User;
            if (user == Guid.Empty && context.Actor is { } actor && TryComp<ActorComponent>(actor, out var attached))
                user = attached.PlayerSession.UserId.UserId;
            var text = $"SRD event={outcome} operation={context.Operation} source={context.Source} user={user} " +
                       $"actor=[{Describe(context.Actor)}] tool=[{Describe(context.Tool)}] grid=[{Describe(grid)}] " +
                       $"entity=[{Describe(entity)}] {context.Details} {details}";
            Log.Info(text);
            // Keep entities as typed arguments so the standard admin log player/entity filters work.
            _adminLogs.Add(LogType.Construction, LogImpact.Medium,
                $"{text} actor={ToPrettyString(context.Actor):actor} tool={ToPrettyString(context.Tool):tool} grid={ToPrettyString(grid):grid} entity={ToPrettyString(entity):entity}");
        }
        catch (Exception error)
        {
            Log.Warning($"SRD audit write failed: {error.Message}");
        }
    }
}
