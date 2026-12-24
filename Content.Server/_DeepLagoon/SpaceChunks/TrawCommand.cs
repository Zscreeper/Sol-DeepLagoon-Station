using System.IO;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.Console;

namespace Content.Server._DeepLagoon.SpaceChunks;

[AdminCommand(AdminFlags.Debug)]
public sealed partial class TrawCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;

    public string Command => "traw";
    public string Description => "Восстанавливает шаттлы, удерживаемые загрузкой областей SpaceChunks.";
    public string Help => "traw <ID грида> [ID грида ...]. ID из игровой консоли. Возможна краткая просадка при завершении удаления старых копий.";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0) { shell.WriteError(Help); return; }
        var shuttles = new HashSet<EntityUid>();
        foreach (var argument in args)
        {
            if (!NetEntity.TryParse(argument, out var net) || !_entities.TryGetEntity(net, out var uid) ||
                !_entities.EntityExists(uid.Value))
            {
                shell.WriteError($"Не найден грид с ID {argument}.\n{Help}");
                return;
            }
            shuttles.Add(uid.Value);
        }

        _adminLog.Add(LogType.AdminCommands, LogImpact.High,
            $"{shell.Player?.Name ?? "Server console"} requested SpaceChunks recovery: {string.Join(", ", args)}");
        try
        {
            shell.WriteLine(_entities.System<SpaceChunkSystem>().RecoverShuttles(shuttles));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            shell.WriteError($"traw: {error.Message}");
        }
    }
}
