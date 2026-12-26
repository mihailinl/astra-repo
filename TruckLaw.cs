using System;

namespace AstraRepo
{
    /// <summary>
    /// What <see cref="Truck"/> decides at its door, on the floor plan (x, z), kept apart from the game so that
    /// a test plays it without Unity (tests/AstraRepo.Tests); the game's own look along a line comes in as a
    /// <see cref="Line"/>. With you on the truck's step and her on its ramp or the floor at its door (outside
    /// its room), every half step of yours had her walk back to the door's point of the level's paths and
    /// round to where she stood: 13 times in three minutes. Now she stays by you while she sees you, and walks
    /// up to you straight from where she stands when nothing is between you.
    /// </summary>
    static class TruckLaw
    {
        /// <summary>In the truck within this of you, she stands by you, metres.</summary>
        internal const float NearYou = 2.2f;
        /// <summary>Walking up to you, she stops at least this short of your feet, metres...</summary>
        internal const float StopShort = 1.4f;
        /// <summary>...and this far outside her personal space (the foundation's KeepDistance, 1.6 unless set). A
        /// walk in that ended 1.4 short of you ended inside it: halted at its edge still walking, she was stopped
        /// dead there.</summary>
        internal const float Clear = 0.2f;

        /// <summary>How far short of your feet her walk up to you stops, metres: her personal space
        /// <paramref name="keep"/> and <see cref="Clear"/>, <see cref="StopShort"/> at least.</summary>
        internal static float StopAt(float keep) => Math.Max(StopShort, (float.IsNaN(keep) ? 0 : keep) + Clear);
        /// <summary>Outside the truck's room, she walks in to you straight from where she stands within this,
        /// metres; further, by the level's paths to its door.</summary>
        internal const float StraightIn = 6f;

        /// <summary>A line on the floor plan from (<paramref name="ax"/>, <paramref name="az"/>) to
        /// (<paramref name="bx"/>, <paramref name="bz"/>): whether she gets along it, or sees along it.</summary>
        internal delegate bool Line(float ax, float az, float bx, float bz);

        /// <summary>
        /// She is by you, <paramref name="apart"/> metres off: within <see cref="NearYou"/> (walking up, a little
        /// more than <paramref name="stopAt"/>, where her walk up stops: <see cref="StopAt"/>), in the truck's
        /// room, or outside it when she sees you (<paramref name="seesYou"/>: nothing between you at her knee or
        /// at her chest). Not through its wall: a step inside it, you had her stand by you outside it.
        /// </summary>
        internal static bool Beside(float apart, bool walking, bool herIn, bool seesYou, float stopAt) =>
            apart < Within(walking, stopAt) && (herIn || seesYou);

        /// <summary>You wait in the truck: she is by you, and you have not left where you stand for this long,
        /// seconds. Her time is her own then, as anywhere else: the foundation's follower has her stroll, sit down
        /// or come up to you while you are away. It is the one place where you wait long, and she stood there like a
        /// post.</summary>
        internal const float WaitsAfter = 10f;
        /// <summary>...and it ends once you are this far from where you stood, metres: she is kept by you again.</summary>
        internal const float WaitStep = 0.3f;

        /// <summary>Whether you wait in the truck (<see cref="WaitsAfter"/>), frame by frame.</summary>
        internal struct Waiting
        {
            float x, z, stood;
            bool have;

            /// <summary>You wait: her time is her own.</summary>
            internal bool On { get; private set; }

            /// <summary>One frame of you in the truck, where you are on the floor plan; true while you wait.</summary>
            internal bool Step(float dt, float atX, float atZ)
            {
                float dx = atX - x, dz = atZ - z;
                if (!have || !(dx * dx + dz * dz <= WaitStep * WaitStep))
                {
                    x = atX;
                    z = atZ;
                    have = true;
                    stood = 0;
                    On = false;
                }
                else stood += dt;
                return On;
            }

            /// <summary>She is by you: from here on, once you have stood long enough, you wait.</summary>
            internal void ByYou() => On |= stood >= WaitsAfter;

            /// <summary>You are not in the truck.</summary>
            internal void Clear() => this = default;
        }

        /// <summary>Within this of you she is by you (<see cref="Beside"/>), metres.</summary>
        internal static float Within(bool walking, float stopAt) => walking ? stopAt + 0.3f : Math.Max(NearYou, stopAt + 0.4f);

        /// <summary>Where she stops walking up to (<paramref name="tx"/>, <paramref name="tz"/>) from
        /// (<paramref name="fx"/>, <paramref name="fz"/>): <paramref name="stopAt"/> short of it, or where she is
        /// when nearer than that.</summary>
        internal static void ShortOf(float fx, float fz, float tx, float tz, float stopAt, out float sx, out float sz)
        {
            float dx = tx - fx, dz = tz - fz;
            float d = (float)Math.Sqrt(dx * dx + dz * dz);
            float k = d <= stopAt ? 0 : (d - stopAt) / d;
            sx = fx + dx * k;
            sz = fz + dz * k;
        }

        /// <summary>
        /// The end of a way in to you (at <paramref name="px"/>, <paramref name="pz"/>) brought back out of where
        /// she stops short of you: along its last leg from (<paramref name="bx"/>, <paramref name="bz"/>) back
        /// toward (<paramref name="ax"/>, <paramref name="az"/>), the share of the leg to the point
        /// <paramref name="stopAt"/> off you — 0 when its end is that far already, 1 when the whole leg is nearer
        /// (it goes, and the leg before it is looked at). Why: by the door's point of the level's paths, a point
        /// 0.3 from you on its step, her way in ended at that point, in your personal space.
        /// </summary>
        internal static float BackOff(float ax, float az, float bx, float bz, float px, float pz, float stopAt)
        {
            float wx = bx - px, wz = bz - pz, dx = ax - bx, dz = az - bz;
            float r2 = stopAt * stopAt, ww = wx * wx + wz * wz;
            if (!(ww < r2)) return 0;
            if ((ax - px) * (ax - px) + (az - pz) * (az - pz) < r2) return 1;
            float dd = dx * dx + dz * dz, wd = wx * dx + wz * dz;
            if (dd < 1e-8f) return 1;
            float s = (-wd + (float)Math.Sqrt(Math.Max(0, wd * wd - dd * (ww - r2)))) / dd;
            return Math.Max(0, Math.Min(1, s));
        }

        /// <summary>
        /// Where her way in to you (at <paramref name="px"/>, <paramref name="pz"/>; its points
        /// <paramref name="xs"/>, <paramref name="zs"/>) first comes within <paramref name="stopAt"/> of you from
        /// further off, where that counts (<paramref name="counts"/>: in the truck's room; by its wall outside she
        /// does not stop by you): the leg <paramref name="leg"/> (from point leg to leg + 1) and the share
        /// <paramref name="t"/> along it. False when it never does. Why: you stood 1.1 m beside her line to the
        /// door's point of the level's paths, 2.2 m short of it; her way went on past you to that point and back to
        /// where she stops short of you, she came by you at her full pace and was halted 0.45 m into your
        /// personal space.
        /// </summary>
        internal static bool FirstNear(System.Collections.Generic.IReadOnlyList<float> xs, System.Collections.Generic.IReadOnlyList<float> zs,
            float px, float pz, float stopAt, Func<int, float, bool> counts, out int leg, out float t)
        {
            leg = -1;
            t = 0;
            float r2 = stopAt * stopAt;
            int n = Math.Min(xs.Count, zs.Count);
            for (int i = 0; i + 1 < n; i++)
            {
                float ax = xs[i] - px, az = zs[i] - pz, dx = xs[i + 1] - xs[i], dz = zs[i + 1] - zs[i];
                float aa = ax * ax + az * az, dd = dx * dx + dz * dz;
                // A leg from within (where she was by you, or where her way already stops) is no coming near.
                if (!(aa > r2) || !(dd > 1e-8f)) continue;
                float ad = ax * dx + az * dz, disc = ad * ad - dd * (aa - r2);
                if (!(disc >= 0)) continue;
                float s = (-ad - (float)Math.Sqrt(disc)) / dd;
                if (!(s >= 0 && s <= 1) || (counts != null && !counts(i, s))) continue;
                leg = i;
                t = s;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Her way in to you (at <paramref name="yx"/>, <paramref name="yz"/>) starts where she stands (at
        /// <paramref name="hx"/>, <paramref name="hz"/>): in the truck's room; or outside it within
        /// <see cref="StraightIn"/> when she <paramref name="walks"/> to where she stops short of you and
        /// <paramref name="sees"/> you all the way, the last metres she does not walk too. Else it goes by the
        /// door's point of the level's paths. Why: from its step or the floor at its door that point lay behind
        /// her, and she walked back to it; and a line looked at only as far as where she stops left her outside
        /// its wall, you a step inside it.
        /// </summary>
        internal static bool StraightFromHer(bool herIn, float hx, float hz, float yx, float yz, float stopAt, Line walks, Line sees)
        {
            if (herIn) return true;
            float dx = yx - hx, dz = yz - hz;
            if (!(Math.Sqrt(dx * dx + dz * dz) <= StraightIn)) return false;
            ShortOf(hx, hz, yx, yz, stopAt, out float sx, out float sz);
            return sees(hx, hz, yx, yz) && walks(hx, hz, sx, sz);
        }
    }
}
