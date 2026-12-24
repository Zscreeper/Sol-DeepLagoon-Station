using Content.Shared._DeepLagoon.Reconstruction;
using Content.Server.Research.Systems;
using Content.Server.Research.TechnologyDisk.Components;
using Content.Shared.UserInterface;
using Content.Shared.Research;
using Content.Shared.Research.Components;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server.Research.TechnologyDisk.Systems;

public sealed partial class DiskConsoleSystem : EntitySystem
{
    [Dependency] private SharedReconstructionSystem _trace = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private ResearchSystem _research = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;

    /// <inheritdoc/>
    public override void Initialize()
    {
        SubscribeLocalEvent<DiskConsoleComponent, DiskConsolePrintDiskMessage>(OnPrintDisk);
        SubscribeLocalEvent<DiskConsoleComponent, DiskConsolePrintRareDiskMessage>(OnPrintRareDisk); // Frontier
        SubscribeLocalEvent<DiskConsoleComponent, ResearchServerPointsChangedEvent>(OnPointsChanged);
        SubscribeLocalEvent<DiskConsoleComponent, ResearchRegistrationChangedEvent>(OnRegistrationChanged);
        SubscribeLocalEvent<DiskConsoleComponent, BeforeActivatableUIOpenEvent>(OnBeforeUiOpen);

        SubscribeLocalEvent<DiskConsolePrintingComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<DiskConsolePrintingComponent, DiskConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var printing, out var console, out var xform))
        {
            if (printing.FinishTime > _timing.CurTime)
                continue;

            var actor = printing.RequestedBy;
            var link = printing.TraceLink;
            printing.RequestedBy = null;
            RemComp(uid, printing);
            var disk = Spawn(console.DiskRare ? console.DiskPrototypeRare : console.DiskPrototype, xform.Coordinates);
            if (actor != null)
                _trace.Record(TraceKind.Dispense, actor, disk, source: uid, detail: "Напечатан диск технологий", link: link);
        }
    }

    private void OnPrintDisk(EntityUid uid, DiskConsoleComponent component, DiskConsolePrintDiskMessage args)
    {
        if (HasComp<DiskConsolePrintingComponent>(uid))
        {
            _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Печать диска · принтер занят");
            return;
        }

        if (!_research.TryGetClientServer(uid, out var server, out var serverComp))
        {
            _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Печать диска · сервер недоступен");
            return;
        }

        if (serverComp.Points < component.PricePerDisk)
        {
            _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Печать диска · недостаточно очков");
            return;
        }

        _research.ModifyServerPoints(server.Value, -component.PricePerDisk, serverComp);
        _audio.PlayPvs(component.PrintSound, uid);

        var printing = EnsureComp<DiskConsolePrintingComponent>(uid);
        printing.FinishTime = _timing.CurTime + component.PrintDuration;
        component.DiskRare = false;
        if (_trace.Enabled)
        {
            printing.RequestedBy = args.Actor;
            printing.TraceLink = _trace.NewLink();
            _trace.Record(TraceKind.Order, args.Actor, uid, detail: "Печать диска", count: component.PricePerDisk, link: printing.TraceLink);
        }
        UpdateUserInterface(uid, component);
    }

    private void OnPrintRareDisk(EntityUid uid, DiskConsoleComponent component, DiskConsolePrintRareDiskMessage args) // Frontier
    {
        if (HasComp<DiskConsolePrintingComponent>(uid))
        {
            _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Печать диска · принтер занят");
            return;
        }

        if (!_research.TryGetClientServer(uid, out var server, out var serverComp))
        {
            _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Печать диска · сервер недоступен");
            return;
        }

        if (serverComp.Points < component.PricePerRareDisk)
        {
            _trace.Record(TraceKind.Refusal, args.Actor, uid, detail: "Печать диска · недостаточно очков");
            return;
        }

        _research.ModifyServerPoints(server.Value, -component.PricePerRareDisk, serverComp);
        _audio.PlayPvs(component.PrintSound, uid);

        var printing = EnsureComp<DiskConsolePrintingComponent>(uid);
        printing.FinishTime = _timing.CurTime + component.PrintDuration;
        component.DiskRare = true;
        if (_trace.Enabled)
        {
            printing.RequestedBy = args.Actor;
            printing.TraceLink = _trace.NewLink();
            _trace.Record(TraceKind.Order, args.Actor, uid, detail: "Печать редкого диска", count: component.PricePerRareDisk, link: printing.TraceLink);
        }
        UpdateUserInterface(uid, component);
    }

    private void OnPointsChanged(EntityUid uid, DiskConsoleComponent component, ref ResearchServerPointsChangedEvent args)
    {
        UpdateUserInterface(uid, component);
    }

    private void OnRegistrationChanged(EntityUid uid, DiskConsoleComponent component, ref ResearchRegistrationChangedEvent args)
    {
        UpdateUserInterface(uid, component);
    }

    private void OnBeforeUiOpen(EntityUid uid, DiskConsoleComponent component, BeforeActivatableUIOpenEvent args)
    {
        UpdateUserInterface(uid, component);
    }

    public void UpdateUserInterface(EntityUid uid, DiskConsoleComponent? component = null)
    {
        if (!Resolve(uid, ref component, false))
            return;

        var totalPoints = 0;
        if (_research.TryGetClientServer(uid, out _, out var server))
        {
            totalPoints = server.Points;
        }

        var canPrint = !(TryComp<DiskConsolePrintingComponent>(uid, out var printing) && printing.FinishTime >= _timing.CurTime) &&
                       totalPoints >= component.PricePerDisk;

        var canPrintRare = !(TryComp<DiskConsolePrintingComponent>(uid, out var printingRare) && printingRare.FinishTime >= _timing.CurTime) &&
                       totalPoints >= component.PricePerRareDisk;

        var state = new DiskConsoleBoundUserInterfaceState(totalPoints, component.PricePerDisk, component.PricePerRareDisk, canPrint, canPrintRare);
        _ui.SetUiState(uid, DiskConsoleUiKey.Key, state);
    }

    private void OnShutdown(EntityUid uid, DiskConsolePrintingComponent component, ComponentShutdown args)
    {
        if (component.RequestedBy is { } actor)
            _trace.Record(TraceKind.Refusal, actor, uid, detail: "Печать диска прервана", link: component.TraceLink);
        UpdateUserInterface(uid);
    }
}
