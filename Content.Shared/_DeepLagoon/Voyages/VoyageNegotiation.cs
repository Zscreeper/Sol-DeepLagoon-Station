using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.Voyages;

[Serializable, NetSerializable]
public enum VoyageReply : byte { Accept, Haggle, Discount }

public sealed record VoyageDeal(bool Tried = false, bool Accepted = false, int Price = 0,
    bool Discount = false, string Outcome = "initial");

public static class VoyageNegotiation
{
    public static double Chance(int reputation) => (Math.Clamp(reputation, -100, 100) + 100) / 200d;
    public static string Tone(int reputation) => reputation >= 25 ? "positive" : reputation <= -25 ? "negative" : "neutral";

    /// <summary>The server supplies the random roll; repeated choices cannot reroll or stack a discount.</summary>
    public static (VoyageDeal Deal, int Reputation) Reply(VoyageDeal deal, VoyageReply reply, int price, int reputation, double roll)
    {
        reputation = Math.Clamp(reputation, -100, 100);
        if (deal.Accepted) return (deal, reputation);
        return reply switch
        {
            VoyageReply.Accept => (deal with { Accepted = true, Price = price, Outcome = deal.Tried ? "accept-after-no" : "accept" }, reputation),
            VoyageReply.Discount => (deal with { Accepted = true, Price = Math.Max(1, (int)((long)price * 90 / 100)),
                Discount = true, Outcome = deal.Tried ? "discount-after-no" : "discount" }, reputation),
            VoyageReply.Haggle when !deal.Tried && roll < Chance(reputation) =>
                (deal with { Tried = true, Accepted = true, Price = (int)Math.Min(int.MaxValue, (long)price * 110 / 100), Outcome = "haggle-yes" }, reputation),
            VoyageReply.Haggle when !deal.Tried =>
                (deal with { Tried = true, Price = price, Outcome = "haggle-no" }, Math.Max(-100, reputation - 5)),
            _ => (deal, reputation)
        };
    }
}
