using Content.Shared.Interaction;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.Climbing.Components
{
    /// <summary>
    /// Indicates this entity can be vaulted on top of.
    /// </summary>
    [RegisterComponent, NetworkedComponent]
    public sealed partial class ClimbableComponent : Component
    {
        /// <summary>
        ///     The range from which this entity can be climbed.
        /// </summary>
        [DataField] public float Range = SharedInteractionSystem.InteractionRange;

        /// <summary>Use the table-specific rules when a player drags their own sprite.</summary>
        [DataField] public bool IsTable;

        /// <summary>Current self-climb, used by empty-hand interruption on the server.</summary>
        public DoAfterId? TableAttempt;

        /// <summary>
        /// Can drag-drop / verb vaulting be done? Set to false if climbing is being handled manually.
        /// </summary>
        [DataField]
        public bool Vaultable = true;

        /// <summary>
        ///     The time it takes to climb onto the entity.
        /// </summary>
        [DataField("delay")]
        public float ClimbDelay = 1.5f;

        /// <summary>
        ///     Sound to be played when a climb is started.
        /// </summary>
        [DataField("startClimbSound")]
        public SoundSpecifier? StartClimbSound = null;

        /// <summary>
        ///     Sound to be played when a climb finishes.
        /// </summary>
        [DataField("finishClimbSound")]
        public SoundSpecifier? FinishClimbSound = null;
    }
}
