using System.Linq;
using System.Threading.Tasks;
using Content.Server._DeepLagoon.LagoonSites;
using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

public sealed partial class DigitalCameraSystem
{
    // Only physical cameras explicitly registered on this PC. Never enumerate remote station entities.
    private readonly Dictionary<EntityUid, Dictionary<int, EntityUid>> _studioCameras = new();
    private void ForgetStudioCamera(EntityUid camera)
    {
        if (_studioCameras.Count == 0) return;
        foreach (var (pc,slots) in _studioCameras.ToArray())
        {
            foreach (var slot in slots.Where(x=>x.Value==camera).Select(x=>x.Key).ToArray())
                slots.Remove(slot);
            if(slots.Count==0)_studioCameras.Remove(pc);
        }
    }

    private async Task SwitchWorkshopSource(EntityUid device,UiSession session,SiteRequest cmd,SiteLogin? login)
    {
        if(login==null || !SecureCredentials)throw new ArgumentException("forbidden");
        var actor=CurrentActor(session);
        var epoch=session.SiteEpoch;
        var store=Sites;
        var allowed=await store.Run(()=> !login.Revoked && store.OwnerTier(login.Account.Id)>=4 &&
            !store.TubeBlocked(login.Account,actor.Uid));
        if(!allowed || !CurrentTubeUser(device,session,login,epoch)) throw new ArgumentException("forbidden");
        if(!_computerLinks.TryGetValue(device,out var primary) || cmd.Slot is <0 or >9)
            throw new ArgumentException("not_ready");
        if(!_studioCameras.TryGetValue(device,out var slots))
            _studioCameras[device]=slots=new();
        if(cmd.Action=="tube_bind")
        {
            if (cmd.Enabled)
            {
                if(!TryComp<DigitalCameraComponent>(primary.Camera,out var spec)||!spec.CanBroadcast||
                    !HasCameraPower(primary.Camera)||_cameraLinks.GetValueOrDefault(primary.Camera)!=device)
                    throw new ArgumentException("not_ready");
                foreach(var k in slots.Where(k=>k.Value==primary.Camera).Select(k=>k.Key).ToArray())slots.Remove(k);
                slots[cmd.Slot]=primary.Camera;
            }
            else slots.Remove(cmd.Slot);
        }
        else
        {
            if(!slots.TryGetValue(cmd.Slot,out var camera)||!_mountedTripods.TryGetValue(camera,out var tripod) ||
               TerminatingOrDeleted(tripod)||TerminatingOrDeleted(camera)||!Transform(tripod).Anchored||
               MountedCamera(tripod)!=camera||!HasCameraPower(camera)||!_network.HasCoverage(tripod)||
               !_tubeFrames.TryGetValue(tripod,out var frame)||_tripodJobs.ContainsKey(tripod) ||
               _cameraLinks.TryGetValue(camera,out var pc)&&pc!=device)
                throw new ArgumentException("not_ready");
            var source=_tubeSources.Values.FirstOrDefault(x=>x.Computer==device);
            if(source!=null && (source.Player!=session.Player || source.Actor!=session.Actor ||
               !_tubeBroadcasts.TryGetValue(source.Id,out var record)||record.Account.Id!=login.Account.Id))
                throw new ArgumentException("forbidden");
            if(primary.Camera!=camera)
            {
                if(_tubeTripods.ContainsKey(tripod)||_tubePreparing.Contains(device))throw new ArgumentException("busy");
                _cameraLinks.Remove(primary.Camera);
                _computerLinks[device]=new CameraLink(camera){Title=primary.Title};
                _cameraLinks[camera]=device;
                if(source!=null)
                {
                    SuspendTubeSource(source);
                    _tubeTripods.Remove(source.Tripod);
                    SetTripodRecording(source.Tripod,source.Camera,false);
                    BroadcastTripodState(source.Tripod);
                    source.Tripod=tripod;
                    source.Camera=camera;
                    source.Frame=frame;
                    source.LastCharge=_timing.CurTime;
                    _tubeTripods.Add(tripod,source);
                    SetTripodRecording(tripod,camera,true);
                    ResumeTubeSource(source);
                    BroadcastTripodState(tripod);
                }
                SendState(device,session);
            }
        }
        ReplySite(device,session,cmd.Request,new {ok=true,slots=slots.Keys.OrderBy(i=>i).ToArray()});
    }
}
