using Content.Shared.Stacks;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Cargo.Prototypes;

/// <summary>
/// This is a prototype for a cargo bounty, a set of items
/// that must be sold together in a labeled container in order
/// to receive a monetary reward.
/// </summary>
[Prototype, Serializable, NetSerializable]
public sealed partial class CargoBountyPrototype : IPrototype
{
    /// <summary>Authored story variants shared by cargo terminals and voyages.</summary>
    [DataField] public string[] Stories = [];
    /// <summary>Meal procurement; direct orders reserve funds, sector demand can defer funding to dispatch.</summary>
    [DataField] public bool FoodProcurement;
    /// <summary>Sector demand category, independent of the treasury paying for the order.</summary>
    [DataField] public string VoyageCategory = "";
    [DataField] public int VoyageMinimumReward;
    [DataField] public int VoyageFixedReward;
    /// <summary>Rare technology contracts use an authored whole-order price instead of pallet indexing.</summary>
    [DataField] public bool VoyageRareTechnology;
    /// <summary>Payer for credit-denominated voyages without an existing funded meal reservation.</summary>
    [DataField] public Content.Shared._NF.Bank.Components.SectorBankAccount VoyageAccount = Content.Shared._NF.Bank.Components.SectorBankAccount.Frontier;
    /// <inheritdoc/>
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// The monetary reward for completing the bounty
    /// </summary>
    [DataField(required: true)]
    public int Reward;

    /// <summary>
    /// Mono - What stack to reward with?
    /// </summary>
    [DataField]
    public EntProtoId RewardProto = "SpaceCash";

    /// <summary>
    /// Mono - Suffix for reward amount (eg. "1000 (VSC$)")
    /// </summary>
    [DataField]
    public string RewardSuffix = "VSC$";

    /// <summary>
    /// A description for flava purposes.
    /// </summary>
    [DataField]
    public LocId Description = string.Empty;

    /// <summary>
    /// The entries that must be satisfied for the cargo bounty to be complete.
    /// </summary>
    [DataField(required: true)]
    public List<CargoBountyItemEntry> Entries = new();

    /// <summary>
    /// A prefix appended to the beginning of a bounty's ID.
    /// </summary>
    [DataField]
    public string IdPrefix = "NT";
}

[DataDefinition, Serializable, NetSerializable]
public readonly partial record struct CargoBountyItemEntry()
{
    [DataField] public EntProtoId? RequiredPrototype { get; init; }
    [DataField] public int MinimumResearchPoints { get; init; }
    /// <summary>Rejects empty containers and eaten leftovers from funded meal orders.</summary>
    [DataField] public int MinimumFoodNutrients { get; init; }
    [DataField] public ProtoId<StackPrototype>? RequiredStack { get; init; }
    [DataField] public Content.Shared.Atmos.Gas? RequiredGas { get; init; }
    [DataField] public float MinimumGasMoles { get; init; }
    [DataField] public float MinimumGasPurity { get; init; }
    /// <summary>
    /// A whitelist for determining what items satisfy the entry.
    /// </summary>
    [DataField(required: true)]
    public EntityWhitelist Whitelist { get; init; } = default!;

    /// <summary>
    /// A blacklist that can be used to exclude items in the whitelist.
    /// </summary>
    [DataField]
    public EntityWhitelist? Blacklist { get; init; } = null;

    // todo: implement some kind of simple generic condition system

    /// <summary>
    /// How much of the item must be present to satisfy the entry
    /// </summary>
    [DataField]
    public int Amount { get; init; } = 1;

    /// <summary>
    /// A player-facing name for the item.
    /// </summary>
    [DataField]
    public LocId Name { get; init; } = string.Empty;
}
