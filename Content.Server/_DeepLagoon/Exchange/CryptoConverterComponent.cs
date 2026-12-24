using Robust.Shared.Configuration;

namespace Content.Server._DeepLagoon.Exchange;

[CVarDefs]
public sealed class CryptoConverterCVars
{
    public static readonly CVarDef<int> Interval = CVarDef.Create("crypto_converter.interval", 600, CVar.SERVERONLY);
    public static readonly CVarDef<int> AverageWindow = CVarDef.Create("crypto_converter.average_window", 1800, CVar.SERVERONLY);
    public static readonly CVarDef<int> Coins = CVarDef.Create("crypto_converter.coins_per_crystal", 10, CVar.SERVERONLY);
    public static readonly CVarDef<float> BaseChance = CVarDef.Create("crypto_converter.base_chance", .25f, CVar.SERVERONLY);
    public static readonly CVarDef<float> MaximumChance = CVarDef.Create("crypto_converter.maximum_chance", .9f, CVar.SERVERONLY);
}

[RegisterComponent]
public sealed partial class CryptoConverterComponent : Component
{
    [DataField] public string Asset = "goida";
    [DataField] public string RewardPrototype = "Telecrystal1";
    [DataField] public string Accent = "#87d8c0";
    [DataField] public string[] AllowedCompanies = [];
    [DataField] public string[] AllowedJobs = ["Godfather", "Fugitive"];
    public int HourlyRate = 50, Level, HoldRemaining;
    public decimal NextThreshold;
    [DataField] public Guid User;
    [DataField] public int Slot, Profile;
    [DataField] public string Address = "";
    [DataField] public Guid WalletVersion;
    [DataField] public long NextAt;
    [DataField] public int Produced;
    public bool Busy;
    public string Status = "";
    public long Balance;
    public decimal Spot, Average;
    public double Chance;
}
