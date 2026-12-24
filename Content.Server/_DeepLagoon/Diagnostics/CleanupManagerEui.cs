using Content.Server._DeepLagoon.Cleanup;
using Content.Server.Administration;
using Content.Server.EUI;
using Content.Shared._DeepLagoon.Performance;
using Content.Shared.Administration;
using Content.Shared.Eui;
using Robust.Shared.Console;

namespace Content.Server._DeepLagoon.Diagnostics;

[AdminCommand(AdminFlags.Server), AdminCommand(AdminFlags.Debug)]
public sealed partial class CleanupManagerCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;
    public string Command => "dlcleanupmanager";
    public string Description => "Ручная очистка и состояние очередей.";
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player || !_entities.System<AdminCleanupSystem>().OpenManager(player))
            shell.WriteError("Нужна игровая сессия с правами Server или Debug.");
    }
}

public sealed class CleanupManagerEui(AdminCleanupSystem system) : BaseEui
{
    internal string Selected = "", Message = "", Search = "", Settings = "";
    internal int Page, HistoryPage;
    internal bool Blocked;
    internal double LastSample;
    internal int SettingsVersion = -1;
    internal (string Id, string Query, bool Blocked, int Count, int Skipped) Filter;
    internal readonly List<int> Matches = [];

    public override void Opened() => system.SubscribeManager(this);
    public override void Closed() => system.UnsubscribeManager(this);
    public override EuiStateBase GetNewState() => system.ManagerState(this);

    public override void HandleMessage(EuiMessageBase message)
    {
        base.HandleMessage(message);
        if (IsShutDown || message is not CleanupRequest request) return;
        try
        {
            Message = "";
            system.HandleManager(this, request);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Message = ex.Message;
        }
        StateDirty();
    }

    internal void Select(string id)
    {
        Selected = id;
        Page = 0;
        Search = "";
        Blocked = false;
    }
}
