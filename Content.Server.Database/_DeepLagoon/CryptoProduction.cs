using System;

namespace Content.Server.Database;

/// <summary>One persistent production allowance per asset, shared by every faction converter.</summary>
public sealed class CryptoProduction
{
    public long At { get; set; }
    public bool Started { get; set; }
    public int Level { get; set; }
    public int Candidate { get; set; }
    public long CandidateSince { get; set; }
    public long Credits { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal Available => Credits / 3600000m;
    public long Produced { get; set; }
    public decimal Burned { get; set; }
    public int HourlyRate => checked(50 * (Level + 1));

    public void Sample(decimal average, decimal anchor, long now, long hold = 1800000)
    {
        if (anchor <= 0 || average <= 0 || now < At) return;
        if (!Started) { Started = true; At = CandidateSince = now; }
        var elapsed = now - At;
        if (elapsed > 120000) CandidateSince = now;
        // A stopped process cannot manufacture historical allowance on startup.
        if (elapsed is > 0 and <= 120000)
            Credits = Math.Min((long)HourlyRate * 1200000, checked(Credits + HourlyRate * elapsed));
        At = now;
        var ratio = average / anchor;
        var target = ratio <= 1 ? 0 : (int)Math.Floor(Math.Log((double)ratio) / Math.Log(1.2) + 1e-9);
        // A small excursion around a threshold does not reset an established level.
        if (target < Level && ratio >= (decimal)Math.Pow(1.2, Level) * .98m) target = Level;
        if (Candidate != target) { Candidate = target; CandidateSince = now; }
        if (target > Level && now - CandidateSince >= hold)
        { Level++; CandidateSince = now; }
        else if (target < Level && now - CandidateSince >= hold / 2)
        { Level--; CandidateSince = now; }
        Credits = Math.Min(Credits, (long)HourlyRate * 1200000);
    }

    public int Quote(long wallet, long unitCost, long interval)
        => (int)Math.Min(Math.Min(decimal.Floor(Available), wallet / unitCost),
            Math.Min(10000m, decimal.Ceiling(HourlyRate * interval / 3600000m)));

    public bool Spend(int count, long unitCost)
    {
        if (count < 1 || Available < count) return false;
        Credits -= count * 3600000L;
        Produced = checked(Produced + count);
        Burned += (decimal)count * unitCost;
        return true;
    }
}
