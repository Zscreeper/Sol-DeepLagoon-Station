namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    internal object[] RoomMusicTracks(long[] videos)
    {
        var result = new List<object>();
        foreach (var id in videos)
        {
            // Hidden, withdrawn and live items cannot be launched from a
            // collection, and playback goes through DeepTube again.
            var title = TubeCanWatch(id, false, false)
                ? TubeString("SELECT title FROM tube_videos WHERE id=$p0", id) : null;
            result.Add(new { id, title, available = title != null });
        }
        return result.ToArray();
    }
}
