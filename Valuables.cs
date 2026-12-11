using System.Collections.Generic;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// The valuables of the level as Astra knows them. She knows only what a player of the level has
    /// found (the game's own <c>discovered</c>: what shows on the map) and what she has seen herself: a
    /// valuable in her line of sight within <see cref="SightRange"/> (the owner's decision, 2026-12-11: no
    /// x-ray). Read-only, by NAME (<see cref="Repo"/>).
    /// </summary>
    static class Valuables
    {
        /// <summary>How far she sees a valuable herself, metres.</summary>
        public const float SightRange = 12f;
        /// <summary>How often she looks around, seconds.</summary>
        const float LookEvery = 0.25f;

        static readonly GameType ValuableDirectorT = GameType.Find("ValuableDirector");
        static readonly Member<object> ValuableList = ValuableDirectorT.Member<object>("valuableList");

        public static readonly GameType ValuableObjectT = GameType.Find("ValuableObject");
        static readonly Member<object> GrabObjectOf = ValuableObjectT.Member<object>("physGrabObject");
        static readonly Member<bool> Discovered = ValuableObjectT.Member<bool>("discovered");
        static readonly Member<float> ValueNow = ValuableObjectT.Member<float>("dollarValueCurrent");
        static readonly Member<float> ValueOriginal = ValuableObjectT.Member<float>("dollarValueOriginal");
        static readonly Member<object> VolumeType = ValuableObjectT.Member<object>("volumeType");
        static readonly Member<object> DurabilityPreset = ValuableObjectT.Member<object>("durabilityPreset");

        static readonly GameType DurabilityT = GameType.Find("Durability");
        static readonly Member<float> Fragility = DurabilityT.Member<float>("fragility");

        public static readonly GameType PhysGrabObjectT = GameType.Find("PhysGrabObject");
        static readonly Member<Rigidbody> Rb = PhysGrabObjectT.Member<Rigidbody>("rb");
        static readonly Member<bool> Dead = PhysGrabObjectT.Member<bool>("dead");
        static readonly Member<object> PlayerGrabbing = PhysGrabObjectT.Member<object>("playerGrabbing");
        static readonly Member<float> MassOriginal = PhysGrabObjectT.Member<float>("massOriginal");
        static readonly Member<bool> IsEnemy = PhysGrabObjectT.Member<bool>("isEnemy");
        static readonly Member<bool> IsPlayer = PhysGrabObjectT.Member<bool>("isPlayer");
        static readonly Member<object> ImpactDetector = PhysGrabObjectT.Member<object>("impactDetector");

        static readonly GameType ImpactDetectorT = GameType.Find("PhysGrabObjectImpactDetector");
        static readonly Member<bool> InCartM = ImpactDetectorT.Member<bool>("inCart");

        /// <summary>The ones she saw herself this level (instance ids of their ValuableObject).</summary>
        static readonly HashSet<int> seen = new HashSet<int>();
        static float nextLook;

        // An explicit static constructor: these lookups run at first use, after the game has loaded.
        static Valuables() { }

        /// <summary>A new level: she has seen nothing of it yet.</summary>
        public static void Forget() => seen.Clear();

        /// <summary>Every valuable of the level, found or not.</summary>
        public static IEnumerable<Component> All() =>
            Repo.Components(ValuableList.Get(ValuableDirectorT.Static<object>("instance")));

        /// <summary>The valuable an object of the game is (its ValuableObject), or null for an item, a cart…</summary>
        public static Component Of(Component grabObject) =>
            grabObject == null || ValuableObjectT.ClrType == null ? null : grabObject.GetComponent(ValuableObjectT.ClrType);

        public static Component GrabObject(Component v) => GrabObjectOf.Get(v) as Component;

        public static Rigidbody Body(Component v)
        {
            var g = GrabObject(v);
            var rb = g != null ? Rb.Get(g) : null;
            return rb != null ? rb : v.GetComponent<Rigidbody>();
        }

        /// <summary>Its value now, whole dollars.</summary>
        public static int Value(Component v) => Mathf.RoundToInt(ValueNow.Get(v));

        /// <summary>Its value when it was found, whole dollars.</summary>
        public static int OriginalValue(Component v) => Mathf.RoundToInt(ValueOriginal.Get(v));

        /// <summary>Its size class, as the AI is told: tiny, small, medium, big, wide, tall, very_tall.</summary>
        public static string Size(Component v)
        {
            switch (Repo.EnumName(VolumeType.Get(v)))
            {
                case "Tiny": return "tiny";
                case "Small": return "small";
                case "Medium": return "medium";
                case "Big": return "big";
                case "Wide": return "wide";
                case "Tall": return "tall";
                case "VeryTall": return "very_tall";
                default: return "unknown";
            }
        }

        /// <summary>How easily it breaks, 0..100+ (the game's own number: 100 is its default).</summary>
        public static float FragilityOf(Component v)
        {
            var d = DurabilityPreset.Get(v);
            return d != null ? Fragility.Get(d, 100f) : 100f;
        }

        /// <summary>Its mass as the game made it (without a cart's or a grab's override), kg.</summary>
        public static float Mass(Component v)
        {
            var g = GrabObject(v);
            float m = g != null ? MassOriginal.Get(g) : 0;
            if (m > 0) return m;
            var rb = Body(v);
            return rb != null ? rb.mass : 1f;
        }

        public static Vector3 Centre(Component v)
        {
            var rb = Body(v);
            return rb != null ? rb.worldCenterOfMass : v.transform.position;
        }

        /// <summary>Its size in the world (the bounds of its colliders), metres.</summary>
        public static Bounds BoundsOf(Component v)
        {
            var cols = v.GetComponentsInChildren<Collider>();
            var b = new Bounds(Centre(v), Vector3.zero);
            bool any = false;
            foreach (var c in cols)
            {
                if (c == null || c.isTrigger) continue;
                if (!any) b = c.bounds;
                else b.Encapsulate(c.bounds);
                any = true;
            }
            return b;
        }

        public static bool Broken(Component v) => GrabObject(v) is Component g && Dead.Get(g);

        // Any thing a player grabs (a PhysGrabObject), a valuable or not: a crate of skins, a tool.
        public static Rigidbody GrabBody(Component g)
        {
            var rb = Rb.Get(g);
            return rb != null ? rb : g.GetComponent<Rigidbody>();
        }

        public static float GrabMass(Component g)
        {
            float m = MassOriginal.Get(g);
            if (m > 0) return m;
            var rb = GrabBody(g);
            return rb != null ? rb.mass : 1f;
        }

        public static bool GrabDead(Component g) => Dead.Get(g);

        /// <summary>A monster or a player (their bodies can be grabbed too): not a thing she helps lift.</summary>
        public static bool GrabIsBeing(Component g) => IsEnemy.Get(g) || IsPlayer.Get(g);

        public static bool InCart(Component v)
        {
            var g = GrabObject(v);
            var d = g != null ? ImpactDetector.Get(g) : null;
            return d != null && InCartM.Get(d);
        }

        /// <summary>Someone's grab beam is on it (yours or another player's).</summary>
        public static bool Grabbed(Component v) =>
            GrabObject(v) is Component g && PlayerGrabbing.Get(g) is System.Collections.IList l && l.Count > 0;

        public static bool Known(Component v) => Discovered.Get(v) || seen.Contains(v.GetInstanceID());

        /// <summary>How she knows of it, for the log: the game marked it found, or she saw it herself.</summary>
        public static string HowKnown(Component v) =>
            Discovered.Get(v) ? "found in the game" : seen.Contains(v.GetInstanceID()) ? "she saw it" : "unknown";

        /// <summary>Known, whole, not in a cart, not in the open extraction zone, not in anyone's hands: the
        /// loot still to bring.</summary>
        public static bool Loose(Component v) =>
            v != null && v.gameObject.activeInHierarchy && Known(v) && !Broken(v) && !InCart(v) && !Grabbed(v) &&
            !RepoWorld.CountedInZone(v.gameObject);

        /// <summary>The loose valuables within <paramref name="range"/> metres of <paramref name="from"/>, nearest
        /// first.</summary>
        public static List<Component> LooseNear(Vector3 from, float range)
        {
            var list = new List<Component>();
            float r2 = range * range;
            foreach (var v in All())
                if (Loose(v) && (Centre(v) - from).sqrMagnitude <= r2) list.Add(v);
            list.Sort((a, b) => (Centre(a) - from).sqrMagnitude.CompareTo((Centre(b) - from).sqrMagnitude));
            return list;
        }

        /// <summary>
        /// She looks around from <paramref name="eye"/> (a few times a second): a valuable in her line of
        /// sight within <see cref="SightRange"/> is one she knows from now on. Walls and doors block her
        /// sight; loot in front of another hides it, as it would hide it from you.
        /// </summary>
        public static void Look(Vector3 eye)
        {
            if (Time.time < nextLook) return;
            nextLook = Time.time + LookEvery;
            int mask = LayerMask.GetMask("Default", "StaticGrabObject", "PhysGrabObjectHinge", "PhysGrabObject");
            float r2 = SightRange * SightRange;
            foreach (var v in All())
            {
                if (seen.Contains(v.GetInstanceID()) || Discovered.Get(v)) continue;
                var c = Centre(v);
                if ((c - eye).sqrMagnitude > r2) continue;
                if (Physics.Linecast(eye, c, out var hit, mask, QueryTriggerInteraction.Ignore) &&
                    !hit.transform.IsChildOf(v.transform) && hit.transform != v.transform) continue;
                seen.Add(v.GetInstanceID());
            }
        }

        /// <summary>Make every lookup once, so a name this R.E.P.O. build lacks is reported.</summary>
        public static void Probe()
        {
            _ = ValuableObjectT.Exists && PhysGrabObjectT.Exists && DurabilityT.Exists && ImpactDetectorT.Exists;
        }
    }
}
