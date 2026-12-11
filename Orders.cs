using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// What Astra's AI asked of her through Astra Link (<see cref="RepoLink"/>), for <see cref="RepoBrain"/>
    /// to carry out, and where she is, for the tools that need it. Main thread only. Everything here is
    /// about HER, on this machine: none of it reaches the game's world.
    /// </summary>
    sealed class Orders
    {
        public enum Mode { Follow, Stay, Come }

        /// <summary>How long she tries to walk up to you before she follows as usual again, seconds.</summary>
        public const float ComeFor = 10f;
        /// <summary>How long she looks at what she was asked to, seconds.</summary>
        public const float LookFor = 4f;
        /// <summary>An order outlives a lost Link session (or her tools switched off) this long, seconds:
        /// long enough for a resume, short enough that she never waits for good.</summary>
        public const float Grace = 10f;

        /// <summary>Whether her AI may still give orders: a live Link session with her tools granted.
        /// Null (no Link at all): never.</summary>
        public System.Func<bool> Allowed;
        float disallowedSince = -1;
        object forPlayer;

        public Mode Current { get; private set; } = Mode.Follow;
        float comeUntil;

        /// <summary>Where she was asked to look, until <see cref="LookUntil"/>; null for nothing.</summary>
        public Vector3? LookAt { get; private set; }
        public float LookUntil { get; private set; }

        /// <summary>Where she stood in the last frame she was drawn, and whether she was placed.</summary>
        public Vector3 HerPosition;
        public bool HerPlaced;
        /// <summary>Her height in the last frame, metres (her eyes for what she sees herself).</summary>
        public float HerHeight = 1.6f;

        public Vector3 HerEyes => HerPosition + Vector3.up * (HerHeight * 0.92f);

        public void Follow()
        {
            Current = Mode.Follow;
            LookAt = null;
        }

        public void Stay() => Current = Mode.Stay;

        public void Come()
        {
            Current = Mode.Come;
            comeUntil = Time.time + ComeFor;
        }

        public void Look(Vector3 at)
        {
            LookAt = at;
            LookUntil = Time.time + LookFor;
        }

        /// <summary>Walking up to you took too long, or she arrived: she follows as usual again.</summary>
        public void Arrived()
        {
            if (Current == Mode.Come) Current = Mode.Follow;
        }

        public bool ComeExpired => Current == Mode.Come && Time.time > comeUntil;

        public bool Looking => LookAt.HasValue && Time.time < LookUntil;

        /// <summary>A new level or a new player: she follows, as at every start.</summary>
        public void Reset()
        {
            Current = Mode.Follow;
            LookAt = null;
            disallowedSince = -1;
        }

        /// <summary>
        /// Every frame she is placed (<see cref="RepoBrain"/>), whether Link is connected or not: an order is
        /// for the player it was given with (a new level starts afresh), and lapses <see cref="Grace"/> after
        /// her AI may no longer give it (Astra closed or restarted, the session ended, her tools switched
        /// off). Without this a "stay" could keep her waiting for good.
        /// </summary>
        public void Check(object localPlayer)
        {
            if (!ReferenceEquals(localPlayer, forPlayer))
            {
                forPlayer = localPlayer;
                Reset();
                return;
            }
            if (Current == Mode.Follow && !Looking)
            {
                disallowedSince = -1;
                return;
            }
            if (Allowed != null && Allowed())
            {
                disallowedSince = -1;
                return;
            }
            if (disallowedSince < 0) disallowedSince = Time.unscaledTime;
            else if (Time.unscaledTime - disallowedSince > Grace) Reset();
        }
    }
}
