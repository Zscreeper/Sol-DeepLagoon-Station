using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._DeepLagoon.DigitalCamera;

[AnyCommand]
public sealed partial class LagoonAdminBrowserCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entities = default!;

    public string Command => LagoonAdminBrowser.Command;
    public string Description => Loc.GetString("dl-admin-browser-command-description");
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length != 0)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        if (!_entities.System<DigitalCameraSystem>().OpenAdminBrowser(player))
            shell.WriteError(Loc.GetString("dl-admin-browser-command-denied"));
    }
}
