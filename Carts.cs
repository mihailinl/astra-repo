using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using HarmonyLib;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// The level's carts (C.A.R.T. and its small sister), read by NAME (<see cref="Repo"/>), and the one
    /// thing this plugin changes about a cart's own logic: while Astra pushes a cart it is <b>handled</b>,
    /// exactly as when a player holds its handle (<see cref="HoldPatch"/>): its wheels roll, its lights turn
    /// green, and it does not brake.
    /// </summary>
    static class Carts
    {
        public static readonly GameType PhysGrabCartT = GameType.Find("PhysGrabCart");
        static readonly Member<Transform> HandlePoint = PhysGrabCartT.Member<Transform>("handlePoint");
        static readonly Member<Transform> InCartBox = PhysGrabCartT.Member<Transform>("inCart");
        static readonly Member<Rigidbody> CartRb = PhysGrabCartT.Member<Rigidbody>("rb");
        static readonly Member<object> ItemsInCart = PhysGrabCartT.Member<object>("itemsInCart");
        static readonly Member<int> ItemsInCartCount = PhysGrabCartT.Member<int>("itemsInCartCount");
        static readonly Member<int> HaulCurrent = PhysGrabCartT.Member<int>("haulCurrent");
        static readonly Member<bool> IsSmall = PhysGrabCartT.Member<bool>("isSmallCart");
        static readonly Member<object> CartGrabObject = PhysGrabCartT.Member<object>("physGrabObject");
        static readonly FieldInfo CartActive = Repo.Field(PhysGrabCartT, "cartActive");

        static readonly MethodInfo OverrideMassM = Repo.Method(Valuables.PhysGrabObjectT, "OverrideMass", false, typeof(float), typeof(float));
        static readonly Member<object> PlayerGrabbing = Valuables.PhysGrabObjectT.Member<object>("playerGrabbing");

        // An explicit static constructor: these lookups run at first use, after the game has loaded.
        static Carts() { }

        /// <summary>Every cart of the level, small ones included.</summary>
        public static IEnumerable<Component> All()
        {
            if (PhysGrabCartT.ClrType == null) yield break;
            foreach (var g in RepoWorld.GrabObjects())
            {
                var cart = g.GetComponent(PhysGrabCartT.ClrType);
                if (cart != null) yield return cart;
            }
        }

        /// <summary>The nearest big cart (a small one never: it is carried, not pushed) within
        /// <paramref name="range"/> metres, or null.</summary>
        public static Component Nearest(Vector3 from, float range, bool smallToo = false)
        {
            Component best = null;
            float bestD = range * range;
            foreach (var c in All())
            {
                if (!smallToo && IsSmall.Get(c)) continue;
                float d = (c.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        public static Rigidbody Body(Component cart) => CartRb.Get(cart) ?? cart.GetComponent<Rigidbody>();

        public static bool Small(Component cart) => IsSmall.Get(cart);

        /// <summary>What lies in it, in dollars, as its own screen shows.</summary>
        public static int Value(Component cart) => HaulCurrent.Get(cart);

        public static int Count(Component cart) => ItemsInCartCount.Get(cart);

        /// <summary>Whether the game counts <paramref name="grabObject"/> as lying in this cart.</summary>
        public static bool Holds(Component cart, Component grabObject) =>
            ItemsInCart.Get(cart) is System.Collections.IList l && grabObject != null && l.Contains(grabObject);

        /// <summary>Where its handle is (the player's grab point), or its back.</summary>
        public static Vector3 Handle(Component cart)
        {
            var h = HandlePoint.Get(cart);
            return h != null ? h.position : cart.transform.position - cart.transform.forward * 0.9f;
        }

        /// <summary>The box loot lies in (the cart's own "In Cart" volume, a BoxCollider): its centre, its
        /// rotation and its size in the world.</summary>
        static readonly System.Collections.Generic.HashSet<int> logged = new System.Collections.Generic.HashSet<int>();

        /// <summary>The same box with its y up: the cart's "In Cart" box lies on its side (its own y runs
        /// along the cart, its z up), and set by its own axes everything went to the handle's end (live check
        /// 2026-12-11). Its longer level axis is z.</summary>
        static void Upright(Quaternion raw, Vector3 rawSize, out Quaternion rotation, out Vector3 size)
        {
            var axes = new[] { raw * Vector3.right, raw * Vector3.up, raw * Vector3.forward };
            var lengths = new[] { rawSize.x, rawSize.y, rawSize.z };
            int up = 0;
            for (int i = 1; i < 3; i++) if (Mathf.Abs(axes[i].y) > Mathf.Abs(axes[up].y)) up = i;
            int a = (up + 1) % 3, b = (up + 2) % 3;
            int along = lengths[a] >= lengths[b] ? a : b, across = along == a ? b : a;
            var forward = new Vector3(axes[along].x, 0, axes[along].z);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            size = new Vector3(lengths[across], lengths[up], lengths[along]);
        }

        public static bool Box(Component cart, out Vector3 centre, out Quaternion rotation, out Vector3 size)
        {
            var box = InCartBox.Get(cart);
            var collider = box != null ? box.GetComponent<BoxCollider>() : null;
            if (collider == null)
            {
                centre = cart.transform.position + Vector3.up * 0.6f;
                rotation = cart.transform.rotation;
                size = new Vector3(0.9f, 0.6f, 1.3f);
                return false;
            }
            // As the game counts loot in it: a box at the transform with its scale for size
            // (PhysGrabCart's Physics.OverlapBox(inCart.position, inCart.localScale / 2, inCart.rotation)), not
            // the collider's centre and size: by those, things went onto the handle (live check 2026-12-11).
            centre = box.position;
            var s = box.lossyScale;
            Upright(box.rotation, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)), out rotation, out size);
            if (!logged.Contains(cart.GetInstanceID()))
            {
                logged.Add(cart.GetInstanceID());
                var by = box.TransformPoint(collider.center);
                var bySize = Vector3.Scale(collider.size, s);
                Plugin.Log?.LogInfo($"cart: its loot box {size.x:0.00}x{size.y:0.00}x{size.z:0.00} at {centre}; the collider's "
                    + $"{Mathf.Abs(bySize.x):0.00}x{Mathf.Abs(bySize.y):0.00}x{Mathf.Abs(bySize.z):0.00} at {by} ({Vector3.Distance(by, centre):0.00} m off)");
            }
            return true;
        }

        /// <summary>Whether the whole of the box loot lies in is inside the extraction point's zone (its four
        /// bottom corners, 15 cm in): only then does the zone count all of it (live check 2026-12-11: a cart
        /// half in the zone).</summary>
        public static bool WhollyInZone(Component cart, Component point)
        {
            Box(cart, out var centre, out var rotation, out var size);
            for (int i = 0; i < 4; i++)
            {
                var corner = centre + rotation * new Vector3((i & 1) == 0 ? -size.x / 2 : size.x / 2, -size.y / 2, (i & 2) == 0 ? -size.z / 2 : size.z / 2);
                if (!RepoWorld.InZone(point, corner, 0.15f)) return false;
            }
            return true;
        }

        /// <summary>
        /// How full it is, 0..1: the volume of what lies in it against its box's (a rough measure: loot
        /// does not pack like sand). Above <see cref="Full"/> she brings no more.
        /// </summary>
        public static float Fill(Component cart)
        {
            Box(cart, out _, out _, out var size);
            float box = Mathf.Max(0.01f, size.x * size.y * size.z);
            float used = 0;
            if (ItemsInCart.Get(cart) is System.Collections.IList l)
                foreach (var o in l)
                    if (o is Component g && g != null)
                    {
                        var v = Valuables.Of(g);
                        var b = v != null ? Valuables.BoundsOf(v) : new Bounds(g.transform.position, Vector3.one * 0.3f);
                        used += b.size.x * b.size.y * b.size.z;
                    }
            return Mathf.Clamp01(used / box);
        }

        public const float Full = 0.75f;

        /// <summary>A player holds it (their beam is on it): she never pushes it against them.</summary>
        public static bool HeldByPlayer(Component cart) =>
            CartGrabObject.Get(cart) is Component g && PlayerGrabbing.Get(g) is System.Collections.IList l && l.Count > 0;

        /// <summary>
        /// This physics step, she holds <paramref name="cart"/>'s handle: it is handled (its wheels roll), and
        /// as light as a cart a player pushes (the game makes it 4 kg while handled).
        /// </summary>
        public static void Hold(Component cart)
        {
            pushed = cart;
            pushedUntil = Time.time + HoldLasts;
            Repo.Set(CartActive, cart, true);
            var g = CartGrabObject.Get(cart);
            if (g != null) Repo.Do(OverrideMassM, g, 4f, 0.2f);
        }

        /// <summary>She let go: the cart's own logic turns it off (it brakes) at its next frame.</summary>
        public static void Release(Component cart)
        {
            if (ReferenceEquals(pushed, cart)) pushed = null;
        }

        static Component pushed;
        static float pushedUntil;
        /// <summary>A hold lapses this long after her last <see cref="Hold"/>, seconds: a job that ends any
        /// way at all never leaves a cart rolling.</summary>
        const float HoldLasts = 0.25f;

        /// <summary>
        /// The cart's own <c>AutoTurnOff</c> switches a cart off in every frame no player holds it; while she
        /// pushes it, it does not. The one change this plugin makes to the game's code, and only to that
        /// cart, only while she holds it.
        /// </summary>
        public static void Patch(Harmony harmony, BepInEx.Logging.ManualLogSource log)
        {
            var target = Repo.Method(PhysGrabCartT, "AutoTurnOff", false);
            if (target == null)
            {
                log.LogWarning("she cannot push a cart in this R.E.P.O.: PhysGrabCart.AutoTurnOff is missing");
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(Carts).GetMethod(nameof(AutoTurnOffPrefix), BindingFlags.NonPublic | BindingFlags.Static)));
        }

        public static bool CanPush => PhysGrabCartT.Exists && CartActive != null;

        static bool AutoTurnOffPrefix(object __instance)
        {
            return !(pushed != null && ReferenceEquals(__instance, pushed) && Time.time < pushedUntil);
        }

        /// <summary>Make every lookup once, so a name this R.E.P.O. build lacks is reported.</summary>
        /// <summary>The game's own mass override on a grab object for <paramref name="time"/> seconds (as for a
        /// handled cart): a thing two hold is as light to each grab as half of it.</summary>
        public static void OverrideMass(Component grabObject, float mass, float time)
        {
            if (grabObject != null) Repo.Do(OverrideMassM, grabObject, mass, time);
        }

        public static void Probe() => _ = CanPush && OverrideMassM != null;
    }
}
