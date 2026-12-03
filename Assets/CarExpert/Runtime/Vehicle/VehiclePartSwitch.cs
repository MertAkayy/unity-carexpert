using CarExpert.Core;
using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// A control that operates another part, e.g. a door handle / window button that raises and
    /// lowers the window. Put it on the handle (needs a Collider) and drag the window into Target.
    /// Usually untick "Focusable" on the target so the player can only use it through this switch.
    /// </summary>
    public class VehiclePartSwitch : Interactable
    {
        [SerializeField] private VehicleMovingPart target;

        public VehicleMovingPart Target
        {
            get => target;
            set => target = value;
        }

        public override bool CanInteract => base.CanInteract && target != null && target.CanInteract;

        public override string GetPrompt() => target != null ? target.GetPrompt() : DisplayName;

        public override void Interact(PlayerInteractor interactor)
        {
            if (target != null) target.Toggle();
        }
    }
}
