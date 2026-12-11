// SPDX-License-Identifier: MIT
// Shared with other game integrations, a candidate for the Astra SDK. astra-repo is its only author:
// others copy it and send changes here. No game types here,
// only UnityEngine, and every limit is a parameter.
using UnityEngine;

namespace Astra.Repo.Shared
{
    /// <summary>
    /// Carries one rigidbody of the game toward a point that moves (in front of a companion who is not a body
    /// herself), with forces only, gently: a spring with a damper toward the point, with the speed and the
    /// acceleration capped, and the body's own weight held up while it is carried. Nothing is teleported,
    /// nothing is made unbreakable: what keeps a fragile thing whole is that it never moves fast or jerks.
    /// <para>Call <see cref="Step"/> from a FixedUpdate, on the machine whose physics owns the body.</para>
    /// </summary>
    public sealed class RigidbodyCarry
    {
        public struct Settings
        {
            /// <summary>The fastest it moves, metres a second.</summary>
            public float MaxSpeed;
            /// <summary>The hardest it speeds up or slows down, metres a second squared.</summary>
            public float MaxAccel;
            /// <summary>How quickly it closes on the point: the speed asked for is this times the distance
            /// (per second).</summary>
            public float Reach;
            /// <summary>How quickly its spin dies away (per second).</summary>
            public float SpinDamping;
            /// <summary>How firmly a long thing is turned to lie level, its long axis flat (per second
            /// squared, per radian off); 0: it hangs as it hangs. A long thing set down on one end tips over
            /// and falls the rest of the way (live check 2026-12-11: a guitar).</summary>
            public float Level;

            public static Settings Gentle => new Settings { MaxSpeed = 1.6f, MaxAccel = 2.5f, Reach = 2.5f, SpinDamping = 4f, Level = 10f };
        }

        public Rigidbody Body { get; private set; }

        /// <summary>Where it is carried to (its centre of mass goes there).</summary>
        public Vector3 Target;

        public Settings Using;

        public bool Holding => Body != null;

        public void Take(Rigidbody body, Settings settings)
        {
            Body = body;
            Using = settings;
            Target = body != null ? body.worldCenterOfMass : Vector3.zero;
        }

        /// <summary>Let go: from the next physics step it is the game's again (its weight, its own drag).</summary>
        public void Release() => Body = null;

        /// <summary>How far it is from where it is carried to, metres (infinite when nothing is held).</summary>
        public float Gap => Body != null ? Vector3.Distance(Body.worldCenterOfMass, Target) : float.PositiveInfinity;

        /// <summary>How fast it moves now, metres a second.</summary>
        public float Speed => Body != null ? Body.GetPointVelocity(Body.worldCenterOfMass).magnitude : 0;

        /// <summary>A thing's long axis in the world, from its inertia (the axis it is easiest to spin about):
        /// false for one about as long as it is wide, which lies any way.</summary>
        static bool LongAxis(Rigidbody rb, out Vector3 axis)
        {
            var t = rb.inertiaTensor;
            int i = t.x <= t.y && t.x <= t.z ? 0 : t.y <= t.z ? 1 : 2;
            float least = t[i], next = Mathf.Min(t[(i + 1) % 3], t[(i + 2) % 3]);
            var local = i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
            axis = rb.rotation * rb.inertiaTensorRotation * local;
            return least < next * 0.6f;
        }

        /// <summary>One physics step: false when there is nothing to carry (let go, destroyed, frozen by the
        /// game).</summary>
        public bool Step(float dt)
        {
            var rb = Body;
            if (rb == null) return false;
            if (rb.isKinematic) return true;
            var s = Using;
            var at = rb.worldCenterOfMass;
            // Read through GetPointVelocity: it exists in every Unity this may run in (the velocity
            // property was renamed in Unity 6).
            var velocity = rb.GetPointVelocity(at);
            var want = Vector3.ClampMagnitude((Target - at) * s.Reach, s.MaxSpeed);
            var accel = Vector3.ClampMagnitude((want - velocity) / Mathf.Max(dt, 0.001f), s.MaxAccel);
            if (rb.useGravity) accel -= Physics.gravity;
            rb.AddForce(accel, ForceMode.Acceleration);
            var turn = -rb.angularVelocity * s.SpinDamping;
            if (s.Level > 0f && LongAxis(rb, out var axis))
            {
                // Its long axis toward the level: about the axis that brings it there, by how far it is off.
                var flat = new Vector3(axis.x, 0, axis.z);
                if (flat.sqrMagnitude < 1e-4f) flat = Vector3.Cross(axis, Vector3.right);
                turn += Vector3.Cross(axis, flat.normalized) * s.Level;
            }
            rb.AddTorque(Vector3.ClampMagnitude(turn, 20f), ForceMode.Acceleration);
            rb.WakeUp();
            return true;
        }
    }
}
