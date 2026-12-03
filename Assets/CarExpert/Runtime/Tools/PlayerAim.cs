using UnityEngine;

namespace CarExpert.Tools
{
    /// <summary>Shared crosshair raycast for hand-held tools (ignores the player's own colliders).</summary>
    public static class PlayerAim
    {
        public static bool Raycast(Camera camera, Transform playerRoot, float range, RaycastHit[] buffer, out RaycastHit hit)
        {
            hit = default;
            if (camera == null) return false;

            var t = camera.transform;
            int count = Physics.RaycastNonAlloc(new Ray(t.position, t.forward), buffer, range, ~0, QueryTriggerInteraction.Ignore);
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (playerRoot != null && buffer[i].collider.transform.IsChildOf(playerRoot)) continue;
                if (best < 0 || buffer[i].distance < buffer[best].distance) best = i;
            }
            if (best < 0) return false;
            hit = buffer[best];
            return true;
        }
    }
}
