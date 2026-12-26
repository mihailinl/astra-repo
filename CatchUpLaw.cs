using System;

namespace AstraRepo
{
    /// <summary>
    /// How fast she walks back to you from far (<see cref="RepoBrain"/>: after a job, left by a cart, behind a
    /// running player), kept apart from the game so that a test plays it without Unity. It is the law the
    /// foundation's follower brings her by nearer, so one hand-over or the other never changes her pace: you
    /// walking, your pace and a catch-up (0.6, 25 % of your pace and 0.06 a metre past 3, 2 at most), never
    /// slower than a brisk walk back; you standing, the foundation's walk up (0.11.6), of her own metres: 0.55 and
    /// 0.35 a metre past 0.45, 1.7 at most, and past 6 to go faster again, 3.8 at most.
    /// Her gait never runs her past her run (the foundation's <c>Gait.Top</c>): a player who runs faster gets away
    /// from her until she catches up. Why: she walked back at 3 metres a second, however you went —
    /// running away from her, you saw her fall behind at a walk, and beside you, nearer, run past her run.
    /// </summary>
    internal static class CatchUpLaw
    {
        /// <summary>You walk above this pace, metres a second (the follower's).</summary>
        internal const float Walking = 0.8f;
        /// <summary>Walking back she goes at least this fast, metres a second.</summary>
        internal const float Least = 3f;
        const float CatchUpBase = 0.6f, CatchUpPerPace = 0.25f, CatchUpPerMetre = 0.06f, CatchUpTop = 2f;
        const float WalkUpSlowest = 0.55f, WalkUpPerMetre = 0.35f, WalkUpFrom = 0.45f, WalkUpFastest = 1.7f;
        const float WalkUpFar = 6f, WalkUpFarFastest = 3.8f;
        /// <summary>The foundation's follower stands her about this much farther off than her walk ends here, metres:
        /// taken off her way, so that the hand-over to it finds her at its pace.</summary>
        internal const float FollowerStopsShort = 0.5f;

        /// <summary>Her pace walking back to you, metres a second: you at <paramref name="yourPace"/>,
        /// <paramref name="apart"/> metres off in a straight line, her walk stopping <paramref name="stopAt"/> short
        /// of you with <paramref name="left"/> metres of its way still to go, her own metre <paramref name="metre"/>
        /// metres long (<see cref="Metre"/>). You standing, the longer of the two counts: round a wall the line through
        /// it is short and the way is not (the foundation's follower counts the way too).</summary>
        internal static float Pace(float yourPace, float apart, float stopAt, float metre = 1f, float left = 0f)
        {
            if (!(apart >= 0) || float.IsInfinity(apart)) return Least;
            if (!(metre > 0) || float.IsInfinity(metre)) metre = 1f;
            if (yourPace >= Walking && !float.IsInfinity(yourPace))
                return Math.Max(Least, yourPace + Math.Min(CatchUpTop, CatchUpBase + CatchUpPerPace * yourPace + CatchUpPerMetre * Math.Max(0, apart - 3f)));
            float far = left > apart - stopAt && !float.IsInfinity(left) ? left : apart - stopAt;
            float toGo = Math.Max(0, far - FollowerStopsShort);
            return Math.Min(metre * WalkUpFarFastest,
                Math.Min(metre * WalkUpFastest, metre * WalkUpSlowest + Math.Max(0, toGo - metre * WalkUpFrom) * WalkUpPerMetre)
                + Math.Max(0, toGo - metre * WalkUpFar) * WalkUpPerMetre);
        }

        /// <summary>The foundation's body is this tall, metres, at size 1 and scale 1.</summary>
        const float BodyHeight = 1.55f;

        /// <summary>How long her own metre is, by the foundation's rule: her height here at size 1
        /// (<paramref name="plain"/>, metres) over its body's, times the pace of the size the player set
        /// (<paramref name="now"/>, her height with it, over <paramref name="plain"/>): the size itself below 1, its
        /// square root above. 1 when either is unknown.</summary>
        internal static float Metre(float now, float plain)
        {
            if (!(now > 0) || !(plain > 0) || float.IsInfinity(now) || float.IsInfinity(plain)) return 1f;
            float size = now / plain;
            return plain / BodyHeight * (size < 1 ? size : (float)Math.Sqrt(size));
        }
    }
}
