using System.Linq;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.Art;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Power;
using Content.Shared.Tag;
using Robust.Shared.Player;

namespace Content.Server._DeepLagoon.Apartments;

[RegisterComponent]
public sealed partial class LagoonRoomMediaKitComponent : Component
{
    [DataField(required: true)] public LagoonRoomMediaKind Kind;
}

[RegisterComponent]
public sealed partial class LagoonRoomMediaComponent : Component
{
    [DataField(required: true)] public LagoonRoomMediaKind Kind;
    [DataField] public Guid Owner;
    [DataField] public int PhotoProfile;
    [DataField] public long Photo;
    [DataField] public List<LagoonRoomPlaylist> Playlists = new();
    public bool Busy;
    internal ArtworkCredit[] Credits = [];
}

[DataDefinition]
public sealed partial class LagoonRoomPlaylist
{
    [DataField] public string Name = "";
    [DataField] public List<long> Videos = new();
}

public sealed class LagoonRoomMediaSystem : EntitySystem
{
    [Dependency] private ApartmentSystem _apartments = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly HashSet<EntityUid> _installing = new();
    private readonly HashSet<EntityUid> _frames = new();
    private readonly Queue<EntityUid> _refresh = new();
    private float _elapsed;
    private int _driveGeneration;
    private bool _refreshing;

    public override void Initialize()
    {
        SubscribeLocalEvent<LagoonRoomMediaKitComponent, AfterInteractEvent>(OnInstall);
        SubscribeLocalEvent<LagoonRoomMediaComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<LagoonRoomMediaComponent, PowerChangedEvent>(OnPower);
        SubscribeLocalEvent<LagoonRoomMediaComponent, ComponentShutdown>((uid, _, _) => _frames.Remove(uid));
    }

    private async void OnInstall(EntityUid kit, LagoonRoomMediaKitComponent component, AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } wall || !_tags.HasTag(wall, "Wall") ||
            !_hands.IsHolding(args.User, kit, out _) || !_apartments.CanDecorate(args.User, wall) ||
            !TryComp<ActorComponent>(args.User, out var actor))
            return;

        var position = Transform(wall).Coordinates;
        var devices = EntityQueryEnumerator<LagoonRoomMediaComponent, TransformComponent>();
        while (devices.MoveNext(out _, out _, out var other))
            if (other.Coordinates.EntityId == position.EntityId &&
                (other.Coordinates.Position - position.Position).LengthSquared() < 0.01f)
                return;

        using var edit = _apartments.BeginDecorationChange(wall);
        if (edit == null || !_installing.Add(kit))
            return;

        args.Handled = true;
        EntityUid? screen = null;
        var installed = false;
        try
        {
            screen = Spawn(component.Kind == LagoonRoomMediaKind.Frame ? "DLLagoonRoomFrame" : "DLLagoonRoomTelevision", position);
            if (!Transform(screen.Value).Anchored && !_transform.AnchorEntity(screen.Value))
                return;
            Comp<LagoonRoomMediaComponent>(screen.Value).Owner = actor.PlayerSession.UserId.UserId;
            installed = await _apartments.SaveDecorationAsync(screen.Value);
        }
        catch (Exception ex)
        {
            Log.Warning($"Lagoon room media installation failed ({ex.GetType().Name}).");
        }
        finally
        {
            _installing.Remove(kit);
            if (installed)
                QueueDel(kit);
            else if (screen is { } failed && !TerminatingOrDeleted(failed))
                QueueDel(failed);
        }
    }

    private void OnMapInit(EntityUid uid, LagoonRoomMediaComponent device, MapInitEvent _)
    {
        if (device.Kind != LagoonRoomMediaKind.Frame)
            return;
        _frames.Add(uid);
        ShowFrame(uid, device, "", []);
        _refresh.Enqueue(uid);
    }

    private void OnPower(Entity<LagoonRoomMediaComponent> frame, ref PowerChangedEvent args)
    {
        if (frame.Comp.Kind != LagoonRoomMediaKind.Frame)
            return;
        if (args.Powered)
            _refresh.Enqueue(frame.Owner);
        else
            ShowFrame(frame.Owner, frame.Comp, "", []);
    }

    internal void ShowFrame(EntityUid uid, LagoonRoomMediaComponent device, string image, ArtworkCredit[] credits)
    {
        device.Credits = credits;
        if (!TryComp<ArtDisplayComponent>(uid, out var display) || display.Preview == image)
            return;
        display.Preview = image;
        Dirty(uid, display);
    }

    internal void RevokeFrameArtwork(Guid work, string hash)
    {
        foreach (var uid in _frames)
            if (TryComp<LagoonRoomMediaComponent>(uid, out var frame) &&
                frame.Credits.Any(credit => credit.Work == work && credit.Hash == hash))
                ShowFrame(uid, frame, "", []);
    }

    public override void Update(float frameTime)
    {
        _elapsed += frameTime;
        if (_elapsed < .2f || _refreshing || _frames.Count == 0)
            return;
        _elapsed = 0;
        var camera = EntityManager.System<DigitalCameraSystem>();
        var generation = camera.RoomFrameGeneration;
        if (_driveGeneration != generation)
        {
            _driveGeneration = generation;
            _refresh.Clear();
            foreach (var uid in _frames)
                _refresh.Enqueue(uid);
        }
        if (_refresh.TryDequeue(out var frame) && _frames.Contains(frame))
            Refresh(frame, camera);
    }

    private async void Refresh(EntityUid uid, DigitalCameraSystem camera)
    {
        _refreshing = true;
        try
        {
            if (TryComp<LagoonRoomMediaComponent>(uid, out var frame) && !frame.Busy && frame.Photo > 0)
                await camera.RefreshRoomFrame(uid, frame);
        }
        catch (Exception ex)
        {
            Log.Warning($"Lagoon photo frame refresh failed ({ex.GetType().Name}).");
        }
        finally
        {
            _refreshing = false;
        }
    }
}
