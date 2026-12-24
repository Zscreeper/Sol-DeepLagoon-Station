using Content.Shared._DeepLagoon.DigitalCamera;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;

namespace Content.Client._DeepLagoon.DigitalCamera;

/// <summary>Registers transfer keys once, across game-world disconnects and reconnects.</summary>
public sealed partial class CameraMediaNetManager
{
    [Dependency] private readonly ITransferManager _transfer = default!;
    [Dependency] private readonly IEntitySystemManager _systems = default!;

    public void Initialize()
    {
        _transfer.RegisterTransferMessage(CameraMediaProtocol.UploadKey);
        _transfer.RegisterTransferMessage(TubeSourceProtocol.UploadKey);
        _transfer.RegisterTransferMessage(LagoonSiteProtocol.Credentials);
        _transfer.RegisterTransferMessage(LagoonSiteProtocol.DLChatUpload);
        _transfer.RegisterTransferMessage(CameraMediaProtocol.DownloadKey, OnDownloadStream, NetMessageAccept.Client);
    }

    private async void OnDownloadStream(TransferReceivedEvent ev)
    {
        if (_systems.TryGetEntitySystem<CameraMediaSystem>(out var media))
        {
            media.OnDownloadStream(ev);
            return;
        }

        using var stream = ev.DataStream;
        try
        {
            await CameraMediaProtocol.ReadBlock(stream);
        }
        catch (Exception)
        {
            // A transfer can finish while the client is leaving its game world.
        }
    }
}
