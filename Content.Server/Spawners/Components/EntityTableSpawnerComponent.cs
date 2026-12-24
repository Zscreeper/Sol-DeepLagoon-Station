using Content.Server.Spawners.EntitySystems;
using Content.Shared.EntityTable.EntitySelectors;
using Robust.Shared.Prototypes;

namespace Content.Server.Spawners.Components;

[RegisterComponent, EntityCategory("Spawner"), Access(typeof(ConditionalSpawnerSystem), typeof(Content.Server.Worldgen.Systems.Debris.DebrisFeaturePlacerSystem))]
public sealed partial class EntityTableSpawnerComponent : Component
{
    /// <summary>
    /// Table that determines what gets spawned.
    /// </summary>
    [DataField(required: true)]
    public EntityTableSelector Table = default!;

    /// <summary>
    /// Scatter of entity spawn coordinates
    /// </summary>
    [DataField]
    public float Offset = 0.2f;

    /// <summary>
    /// A variable meaning whether the spawn will
    /// be able to be used again or whether
    /// it will be destroyed after the first use
    /// </summary>
    [DataField]
    public bool DeleteSpawnerAfterSpawn = true;

    /// <summary>
    /// A single terrain result can be spawned directly by the biome from a position-based seed.
    /// </summary>
    [DataField]
    public bool BiomeTerrain;

    /// <summary>Runtime outputs, so worldgen can own the actual results of nested disposable markers.</summary>
    [ViewVariables] public readonly List<EntityUid> SpawnedEntities = new();
}

