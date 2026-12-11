using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// R.E.P.O.'s local player, as the Astra SDK sees a player, and what Astra's tools read of them: their
    /// health, the object they look at or hold, how strong their grab is. Reached by NAME
    /// (<see cref="Astra.Sdk.GameType"/>): this plugin never compiles against the game's own assemblies
    /// (verified against the installed game with <c>members.tsv</c>).
    /// </summary>
    static class RepoPlayer
    {
        static readonly GameType PlayerControllerType = GameType.Find("PlayerController");
        static readonly GameType PlayerAvatarType = GameType.Find("PlayerAvatar");
        static readonly GameType PlayerCollisionControllerType = GameType.Find("PlayerCollisionController");
        static readonly GameType PlayerHealthType = GameType.Find("PlayerHealth");
        static readonly GameType PhysGrabberType = GameType.Find("PhysGrabber");

        static readonly Member<object> PlayerAvatarScript = PlayerControllerType.Member<object>("playerAvatarScript");
        static readonly Member<object> CollisionController = PlayerControllerType.Member<object>("CollisionController");

        /// <summary>Raw facts <see cref="AstraRepo.Plugin"/> reads every frame.</summary>
        public static readonly Member<bool> Crouching = PlayerControllerType.Member<bool>("Crouching");
        public static readonly Member<bool> Crawling = PlayerControllerType.Member<bool>("Crawling");

        static readonly Member<bool> DeadSet = PlayerAvatarType.Member<bool>("deadSet");
        static readonly Member<bool> IsDisabled = PlayerAvatarType.Member<bool>("isDisabled");
        public static readonly Member<bool> IsSliding = PlayerAvatarType.Member<bool>("isSliding");
        public static readonly Member<bool> IsTumbling = PlayerAvatarType.Member<bool>("isTumbling");
        public static readonly Member<bool> IsSprinting = PlayerAvatarType.Member<bool>("isSprinting");
        static readonly Member<object> PlayerHealth = PlayerAvatarType.Member<object>("playerHealth");

        static readonly Member<int> Health = PlayerHealthType.Member<int>("health");
        static readonly Member<int> MaxHealth = PlayerHealthType.Member<int>("maxHealth");

        static readonly Member<bool> Grounded = PlayerCollisionControllerType.Member<bool>("Grounded");

        static readonly Member<object> LookingAt = PhysGrabberType.Member<object>("currentlyLookingAtPhysGrabObject");
        static readonly Member<object> Holding = PhysGrabberType.Member<object>("grabbedPhysGrabObject");
        static readonly Member<bool> Grabbing = PhysGrabberType.Member<bool>("grabbed");
        static readonly Member<float> GrabStrengthM = PhysGrabberType.Member<float>("grabStrength");

        static object cachedPc;
        static CapsuleCollider body;

        // An explicit static constructor: these lookups run at first use, after the game has loaded.
        static RepoPlayer() { }

        /// <summary>The player controller of THIS machine, alive or not, or null outside a level.</summary>
        static object Controller => PlayerControllerType.Static<object>("instance");

        /// <summary>YOUR player (never another one), or null in the menu, while loading, dead or
        /// disabled (she then stays where she is).</summary>
        public static object Local
        {
            get
            {
                var pc = Controller;
                if (pc == null) return null;
                var avatar = PlayerAvatarScript.Get(pc);
                return avatar != null && !DeadSet.Get(avatar) && !IsDisabled.Get(avatar) ? pc : null;
            }
        }

        /// <summary>Your player is in the game but dead (a head waiting to be revived). Only the game's own
        /// death flag: it also DISABLES an avatar that is not dead (between scenes), and that is no death.</summary>
        public static bool Dead
        {
            get
            {
                var pc = Controller;
                if (pc == null) return false;
                var avatar = PlayerAvatarScript.Get(pc);
                return avatar != null && DeadSet.Get(avatar);
            }
        }

        /// <summary>The avatar script (a game-specific type, read only through further
        /// <see cref="GameType"/> members) behind <paramref name="player"/>.</summary>
        public static object Avatar(object player) => PlayerAvatarScript.Get(player);

        /// <summary>Your health and its maximum, in the game's points; (0, 0) when unknown.</summary>
        public static (int now, int max) HealthOf(object player)
        {
            var h = PlayerHealth.Get(Avatar(player));
            return h == null ? (0, 0) : (Health.Get(h), MaxHealth.Get(h));
        }

        /// <summary>Your grab beam (the game keeps the local one in <c>PhysGrabber.instance</c>).</summary>
        static object Grabber => PhysGrabberType.Static<object>("instance");

        /// <summary>The object your beam holds now, else the one your crosshair is on; null for none.</summary>
        public static Component HeldOrLookedAt(out bool held)
        {
            held = false;
            var g = Grabber;
            if (g == null) return null;
            if (Grabbing.Get(g) && Holding.Get(g) is Component h && h != null)
            {
                held = true;
                return h;
            }
            return LookingAt.Get(g) is Component c && c != null ? c : null;
        }

        /// <summary>How strong your grab is (1 without upgrades): what she can lift follows it.</summary>
        public static float GrabStrength
        {
            get
            {
                float s = GrabStrengthM.Get(Grabber, 1f);
                return s > 0 ? s : 1f;
            }
        }

        public static PlayerInfo? Locate()
        {
            var pc = Local;
            var root = pc as Component;
            if (root == null) return null;
            if (pc != cachedPc)
            {
                cachedPc = pc;
                body = root.GetComponentInChildren<CapsuleCollider>();
            }
            var cc = CollisionController.Get(pc);
            bool grounded = cc == null || Grounded.Get(cc);
            if (body == null)
                return new PlayerInfo { Feet = root.transform.position, Forward = root.transform.forward, Root = root.gameObject, Grounded = grounded };
            var b = body.bounds;
            return new PlayerInfo
            {
                Feet = new Vector3(b.center.x, b.min.y, b.center.z),
                Forward = root.transform.forward,
                Root = root.gameObject,
                Grounded = grounded,
                // Her size follows the player's STANDING height only (a crouch or a crawl shrinks the capsule).
                Height = !Crouching.Get(pc) && !Crawling.Get(pc) ? b.size.y : 0,
            };
        }
    }
}
