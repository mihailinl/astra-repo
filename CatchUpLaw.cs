using System;

namespace AstraRepo
{
    /// <summary>
    /// How fast she walks back to you from far (<see cref="RepoBrain"/>: after a job, left by a cart, behind a
    /// running player), kept apart from the game so that a test plays it without Unity. It is the law the
    /// foundation's follower brings her by nearer, so one hand-over or the other never changes her pace: you
    /// walking, your pace and a catch-up (0.6, 25 % of your pace and 0.06 a metre past 3, 2 at most); you
    /// standing, a walk up (1.2 and 0.35 a metre past one, 3.8 at most). Never slower than a brisk walk back,
    /// and her gait never runs her past her run (the foundation's <c>Gait.Top</c>): a player who runs faster
    /// gets away from her until she catches up. Why: she walked back at 3 metres a second, however you went —
    /// running away from her, you saw her fall behind at a walk, and beside you, nearer, run past her run.
    /// </summary>
    internal static class CatchUpLaw
    {
        /// <summary>You walk above this pace, metres a second (the follower's).</summary>
        internal const float Walking = 0.8f;
        /// <summary>Walking back she goes at least this fast, metres a second.</summary>
        internal const float Least = 3f;
        const float CatchUpBase = 0.6f, CatchUpPerPace = 0.25f, CatchUpPerMetre = 0.06f, CatchUpTop = 2f;
        const float WalkUp = 1.2f, WalkUpPerMetre = 0.35f, WalkUpTop = 3.8f;

        /// <summary>Her pace walking back to you, metres a second: you at <paramref name="yourPace"/>,
        /// <paramref name="apart"/> metres off, her walk stopping <paramref name="stopAt"/> short of you.</summary>
        internal static float Pace(float yourPace, float apart, float stopAt)
        {
            if (!(apart >= 0) || float.IsInfinity(apart)) return Least;
            float pace;
            if (yourPace >= Walking && !float.IsInfinity(yourPace))
                pace = yourPace + Math.Min(CatchUpTop, CatchUpBase + CatchUpPerPace * yourPace + CatchUpPerMetre * Math.Max(0, apart - 3f));
            else
                pace = Math.Min(WalkUpTop, WalkUp + Math.Max(0, apart - stopAt - 1f) * WalkUpPerMetre);
            return Math.Max(Least, pace);
        }
    }
}
