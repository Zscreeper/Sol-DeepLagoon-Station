using Content.Shared._DeepLagoon.DigitalCamera;

namespace Content.Server._DeepLagoon.DigitalCamera;

/// <summary>One token bucket for all DeepTube viewers. No catch-up flood after a slow game tick.</summary>
internal sealed class DeepTubeBudget
{
    internal const int Viewers = 64;
    internal const int MaxBurst = 6 * CameraMediaProtocol.BlockBytes;
    private double _credit;
    private TimeSpan _last;
    private int _cursor;

    public int Begin(TimeSpan now, int mbps, int total, bool catchingUp = false)
    {
        var seconds = Math.Clamp((now - _last).TotalSeconds, 0, 0.05);
        _last = now;
        _credit = Math.Min(MaxBurst, _credit + seconds * Math.Clamp(mbps, 0, 1000) * 125_000);
        // Drop accumulated credit on catch-up ticks. Do not send a double
        // burst before the game has finished publishing its delayed state.
        if (mbps <= 0 || catchingUp)
            _credit = 0;
        return total == 0 ? 0 : _cursor % total;
    }

    public bool TrySpend(int size, int index)
    {
        if (size <= 0 || size > _credit || size > CameraMediaProtocol.BlockBytes)
            return false;
        _credit -= size;
        _cursor = index + 1;
        return true;
    }
}
