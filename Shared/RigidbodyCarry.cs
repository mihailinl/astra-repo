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

            public static Settings Gentle => new Settings { MaxSpeed = 1.6f, MaxAccel = 2.5f, Reach = 2.5f, SpinDamping = 4f };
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
            rb.AddTorque(-rb.angularVelocity * s.SpinDamping, ForceMode.Acceleration);
            rb.WakeUp();
            return true;
        }
    }
}
