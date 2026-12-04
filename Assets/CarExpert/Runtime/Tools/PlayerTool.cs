using UnityEngine;

namespace CarExpert.Tools
{
    /// <summary>
    /// A hand-held tool the player can equip from the <see cref="PlayerToolbelt"/> (number keys).
    /// Put it on a child of the camera; its Model is shown only while equipped.
    /// </summary>
    public abstract class PlayerTool : MonoBehaviour
    {
        [SerializeField] private string displayName = "Tool";
        [Tooltip("Visual model shown while the tool is equipped.")]
        [SerializeField] private GameObject model;

        public string DisplayName => displayName;
        public bool IsEquipped { get; private set; }

        protected virtual void Awake()
        {
            if (model != null) model.SetActive(false);
        }

        public void SetEquipped(bool equipped)
        {
            if (IsEquipped == equipped) return;
            IsEquipped = equipped;
            if (model != null) model.SetActive(equipped);
            OnEquipChanged(equipped);
        }

        protected virtual void OnEquipChanged(bool equipped) { }

        /// <summary>Name and model for a tool created from code (see ExtraToolsBootstrap).</summary>
        public void Setup(string toolName, GameObject toolModel)
        {
            displayName = toolName;
            model = toolModel;
            if (model != null) model.SetActive(IsEquipped);
        }

        /// <summary>Extra HUD line for the equipped tool (mode, colour...). Drawn by the toolbelt.</summary>
        public virtual void DrawHud(Rect area) { }

        /// <summary>Optional HUD near the crosshair (e.g. a progress bar). Drawn by the toolbelt.</summary>
        public virtual void DrawCenterHud(float cx, float cy) { }
    }
}
