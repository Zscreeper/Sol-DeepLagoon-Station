namespace Content.Server._DeepLagoon.LagoonSites;

public sealed partial class LagoonSitesStore
{
    private sealed class AccountThrottle
    {
        private const int MaxWindows = 8192;
        private const long WindowMilliseconds = 60_000;
        private readonly object _gate = new();
        private readonly Dictionary<Key, int> _counts = new();
        private readonly Queue<(Key Key, long Expires)> _expiration = new();

        private readonly record struct Key(string Actor, string Action, int Site, string Login);

        public bool TryTake(string actor, string action, int site, string login)
        {
            var now = Environment.TickCount64;
            lock (_gate)
            {
                while (_expiration.TryPeek(out var oldest) && oldest.Expires <= now)
                {
                    _expiration.Dequeue();
                    _counts.Remove(oldest.Key);
                }

                var actorKey = new Key(actor, string.Empty, 0, string.Empty);
                var requestKey = action == "register"
                    ? new Key(actor, action, 0, string.Empty)
                    : new Key(actor, action, site, login);
                var actorCount = _counts.GetValueOrDefault(actorKey);
                var requestCount = _counts.GetValueOrDefault(requestKey);
                var requestLimit = action == "register" ? 5 : 8;
                var windowsToAdd = (actorCount == 0 ? 1 : 0) + (requestCount == 0 ? 1 : 0);
                if (actorCount >= 24 || requestCount >= requestLimit || _counts.Count + windowsToAdd > MaxWindows)
                    return false;

                Increment(actorKey, actorCount, now);
                Increment(requestKey, requestCount, now);
                return true;
            }
        }

        private void Increment(Key key, int count, long now)
        {
            if (count == 0)
                _expiration.Enqueue((key, now + WindowMilliseconds));

            _counts[key] = count + 1;
        }
    }
}
