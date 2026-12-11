using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// The level's doors (R.E.P.O.'s <c>PhysGrabHinge</c>), which a player opens by walking into them: the
    /// game opens a closed door once it turns (its body's spin above a small threshold), and a player's body
    /// turns it. She has no body, so she went through closed doors (live check 2026-12-11: she walked through
    /// doors instead of pushing them open): here she pushes the door in her way at the pace she
    /// walks, as a player's body would. Only when the player is alone (the host's physics; the rule for all
    /// she does to the level's things).
    /// </summary>
    static class Doors
    {
        static readonly GameType PhysGrabHingeT = GameType.Find("PhysGrabHinge");
        static readonly Member<bool> Dead = PhysGrabHingeT.Member<bool>("dead");
        static readonly Member<bool> Broken = PhysGrabHingeT.Member<bool>("broken");
        static readonly RaycastHit[] hits = new RaycastHit[8];

        /// <summary>How far ahead of her she meets a door, metres (from her middle, beyond her half-width).</summary>
        const float Reach = 0.55f;
        /// <summary>The most her push changes the door's speed where she touches it, m/s².</summary>
        const float MaxPush = 10f;

        // An explicit static constructor: these lookups run at first use, after the game has loaded.
        static Doors() { }

        /// <summary>One frame of her walk, <paramref name="moved"/> from her feet at <paramref name="feet"/>:
        /// the door ahead of her, if any, is pushed open in the way she walks.</summary>
        public static void Push(Vector3 feet, Vector3 moved, float dt, float height)
        {
            if (PhysGrabHingeT.ClrType == null || dt <= 0f) return;
            var flat = new Vector3(moved.x, 0, moved.z);
            float speed = flat.magnitude / dt;
            if (speed < 0.3f || speed > 12f) return; // standing, or placed anew
            var dir = flat / (speed * dt);
            var from = feet + Vector3.up * Mathf.Clamp(height * 0.55f, 0.5f, 1.1f) - dir * 0.15f;
            int n = Physics.SphereCastNonAlloc(from, 0.25f, dir, hits, Reach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                var rb = h.rigidbody;
                if (rb == null || rb.isKinematic) continue;
                var hinge = h.collider.GetComponentInParent(PhysGrabHingeT.ClrType);
                if (hinge == null || Dead.Get(hinge) || Broken.Get(hinge)) continue;
                // A cast that starts inside the door says nothing of where: the door's nearest point.
                var point = h.distance > 0f ? h.point : h.collider.ClosestPoint(from);
                float along = Vector3.Dot(rb.GetPointVelocity(point), dir);
                float want = Mathf.Max(speed, 1.5f);
                if (along < want) rb.AddForceAtPosition(dir * Mathf.Min(want - along, MaxPush * dt), point, ForceMode.VelocityChange);
            }
        }
    }
}
