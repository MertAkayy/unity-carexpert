using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Core
{
    /// <summary>
    /// Base class for anything the player can look at and press the interact key on.
    /// The object (or one of its children) needs a Collider so the player's ray can hit it.
    /// </summary>
    public abstract class Interactable : MonoBehaviour
    {
        [Tooltip("Name shown in the on-screen prompt, e.g. \"Front Left Door\".")]
        [SerializeField] private string displayName = "Object";

        [Tooltip("Can the player aim at this directly? Turn off for parts controlled by something else " +
                 "(e.g. a window driven by the door handle). Aiming at it then targets its parent interactable.")]
        [SerializeField] private bool focusable = true;

        [Tooltip("Outline the object while the player is looking at it.")]
        [SerializeField] private bool highlightOnFocus = true;

        private Highlighter _highlighter;

        public string DisplayName
        {
            get => displayName;
            set => displayName = value;
        }

        public bool Focusable
        {
            get => focusable;
            set => focusable = value;
        }

        /// <summary>
        /// Outline every part of a mesh with several materials, using hidden copies of the mesh (off by default:
        /// cars and their parts keep the plain overlay so their own systems never meet the copies).
        /// </summary>
        public virtual bool OutlineAllParts => false;

        /// <summary>Whether interacting is currently allowed (e.g. a locked door returns false).</summary>
        public virtual bool CanInteract => isActiveAndEnabled;

        /// <summary>Action text for the prompt, e.g. "Open Front Left Door".</summary>
        public abstract string GetPrompt();

        public abstract void Interact(PlayerInteractor interactor);

        public void SetFocused(bool focused)
        {
            if (!highlightOnFocus && focused) return;
            _highlighter ??= new Highlighter(this);
            _highlighter.Set(focused);
        }

        protected virtual void OnDisable()
        {
            _highlighter?.Set(false);
        }

        /// <summary>Nearest enabled, focusable Interactable on this transform or its parents.</summary>
        public static Interactable FindFocusable(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                foreach (var i in t.GetComponents<Interactable>())
                    if (i.focusable && i.enabled) return i;
            }
            return null;
        }
    }
}
