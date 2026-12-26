using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace AstraRepo.Tests
{
    /// <summary>
    /// The truck at its door, played on the floor plan (metres, x and z). The game's look along a line is a
    /// line the plan's walls do not cross. Some cases are from a log: you on the truck's step, she on its ramp
    /// or the floor at its door, outside its room, and every half step of yours she walked back to the door's
    /// point of the level's paths and round to where she stood (her way 3 to 7 m, where it left her 0.1 to
    /// 0.8 m from where she was).
    /// </summary>
    public class TruckLawTests
    {
        readonly struct P
        {
            public readonly float X, Z;
            public P(float x, float z) { X = x; Z = z; }
            public static P operator +(P a, P b) => new P(a.X + b.X, a.Z + b.Z);
            public static P operator -(P a, P b) => new P(a.X - b.X, a.Z - b.Z);
            public static P operator *(P a, float k) => new P(a.X * k, a.Z * k);
            public float Length => MathF.Sqrt(X * X + Z * Z);
            public override string ToString() => $"({X:0.00}, {Z:0.00})";
        }

        /// <summary>Whether segment a–b crosses segment c–d.</summary>
        static bool Crosses(P a, P b, P c, P d)
        {
            static float Side(P o, P p, P q) => (p.X - o.X) * (q.Z - o.Z) - (p.Z - o.Z) * (q.X - o.X);
            float d1 = Side(c, d, a), d2 = Side(c, d, b), d3 = Side(a, b, c), d4 = Side(a, b, d);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        /// <summary>A look along the plan: clear where none of <paramref name="walls"/> crosses the line.</summary>
        static TruckLaw.Line Plan(params (P a, P b)[] walls) =>
            (ax, az, bx, bz) => !walls.Any(w => Crosses(new P(ax, az), new P(bx, bz), w.a, w.b));

        // A truck: its room x in [-1.2, 1.2], z in [0, 6], walls left, right and front, its back open at z = 0
        // (the door, with its ramp outside); the door's point of the level's paths 2 m out.
        static readonly (P, P) LeftWall = (new P(-1.2f, 0), new P(-1.2f, 6)),
            RightWall = (new P(1.2f, 0), new P(1.2f, 6)), FrontWall = (new P(-1.2f, 6), new P(1.2f, 6));
        static readonly P Door = new P(0, -2);
        static readonly TruckLaw.Line Truck = Plan(LeftWall, RightWall, FrontWall), Open = Plan();

        static bool InTheRoom(P p) => p.X > -1.2f && p.X < 1.2f && p.Z > 0 && p.Z < 6;

        /// <summary>The door's point of the paths in the log, and the nearest point of the level's mesh she was
        /// taken in from later.</summary>
        static readonly P PathPoint = new P(0.00f, 21.77f), MeshPoint = new P(-1.90f, 12.56f);

        static float Angle(P a, P b)
        {
            float la = a.Length, lb = b.Length;
            if (la < 1e-4f || lb < 1e-4f) return 0;
            float c = (a.X * b.X + a.Z * b.Z) / (la * lb);
            return MathF.Acos(Math.Clamp(c, -1f, 1f)) * 180f / MathF.PI;
        }

        /// <summary>Her personal space (the foundation's KeepDistance) and where her walk up to you stops.</summary>
        const float Keep = 1.6f;
        static readonly float Stop = TruckLaw.StopAt(Keep);

        static P ShortOf(P from, P to, float stop = -1)
        {
            TruckLaw.ShortOf(from.X, from.Z, to.X, to.Z, stop < 0 ? Stop : stop, out float x, out float z);
            return new P(x, z);
        }

        /// <summary>The way's end brought back out of where she stops short of <paramref name="you"/>, as the
        /// truck does (TruckLaw.BackOff).</summary>
        static List<P> EndShortOf(List<P> way, P you)
        {
            while (way.Count > 1)
            {
                P a = way[way.Count - 2], b = way[way.Count - 1];
                float s = TruckLaw.BackOff(a.X, a.Z, b.X, b.Z, you.X, you.Z, Stop);
                if (s <= 0) break;
                if (s >= 1)
                {
                    way.RemoveAt(way.Count - 1);
                    continue;
                }
                way[way.Count - 1] = b + (a - b) * s;
                break;
            }
            return way;
        }

        static bool Sees(TruckLaw.Line sees, P her, P you) => sees(her.X, her.Z, you.X, you.Z);

        /// <summary>Her way in from outside the truck's room, as the truck builds it: straight from where she
        /// stands when the law says so, else by the door's point to where she stops short of you.</summary>
        static List<P> WayIn(P her, P you, P door, TruckLaw.Line walks, TruckLaw.Line sees)
        {
            if (TruckLaw.StraightFromHer(false, her.X, her.Z, you.X, you.Z, Stop, walks, sees)) return new List<P> { her, ShortOf(her, you) };
            return EndShortOf(new List<P> { her, door, ShortOf(door, you) }, you);
        }

        static float Length(List<P> way)
        {
            float l = 0;
            for (int i = 1; i < way.Count; i++) l += (way[i] - way[i - 1]).Length;
            return l;
        }

        static void Say(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);

        /// <summary>Her place and your eyes' at each walk in of the log, and the door's point it went by.</summary>
        public static TheoryData<float, float, float, float, bool> FromTheLog => new TheoryData<float, float, float, float, bool>
        {
            { -0.15f, 20.31f, -0.42f, 18.59f, true },
            { -0.21f, 19.98f, -0.38f, 18.21f, true },
            { -0.14f, 19.94f, -0.25f, 18.26f, true },
            { -0.16f, 19.58f, -0.29f, 17.65f, true },
            { -0.20f, 19.55f, -0.30f, 17.87f, true },
            { -0.19f, 19.16f, -0.30f, 17.33f, true },
            { -0.11f, 19.37f, -0.33f, 17.61f, true },
            { -0.22f, 19.62f, -0.29f, 17.86f, true },
            { -0.17f, 19.38f, -0.31f, 17.66f, true },
            { -0.20f, 19.02f, -0.51f, 17.37f, true },
            { -0.24f, 18.32f, -0.45f, 16.65f, true },
            { -0.34f, 17.97f, -0.34f, 16.21f, true },
            { -0.24f, 17.71f, -0.19f, 15.94f, true },
            { -0.93f, 14.17f, 0.00f, 16.16f, false },
            { -0.67f, 14.88f, 0.19f, 16.42f, false },
        };

        [Theory]
        [MemberData(nameof(FromTheLog))]
        public void At_its_door_she_no_longer_walks_back_round_the_doors_point(float hx, float hz, float yx, float yz, bool byPathPoint)
        {
            var her = new P(hx, hz);
            var you = new P(yx, yz);
            var door = byPathPoint ? PathPoint : MeshPoint;
            var toYou = you - her;
            float apart = toYou.Length;

            // The old way (always by the door's point): back first, round, and to where she stood.
            var old = new List<P> { her, door, ShortOf(door, you, TruckLaw.StopShort) };
            float oldTurn = Angle(old[1] - old[0], toYou);
            float oldLeft = (old[old.Count - 1] - her).Length;
            Assert.True(oldTurn > 120f, $"the old way went {oldTurn:0}° off the way to you");
            Assert.True(oldLeft < 1f, $"the old way left her {oldLeft:0.0} m from where she stood");
            Assert.True(Length(old) > 2f * oldLeft + 1.5f, $"the old way was {Length(old):0.0} m");

            // Now, the door open and nothing between you: by you, or a straight step up to you.
            bool beside = TruckLaw.Beside(apart, walking: false, herIn: false, seesYou: Sees(Open, her, you), Stop);
            float walked = 0, turn = 0;
            if (!beside)
            {
                var now = WayIn(her, you, door, Open, Open);
                walked = Length(now);
                turn = Angle(now[1] - now[0], toYou);
                Assert.True(turn < 10f, $"her way now goes {turn:0}° off the way to you");
                Assert.True(walked <= apart - Stop + 0.01f, $"her way now is {walked:0.0} m, {apart:0.0} m from you");
            }
            Say($"{apart:0.00} m from you: the old way {Length(old):0.0} m, {oldTurn:0}° back, left her {oldLeft:0.0} m from her place; now {(beside ? "she stays" : $"{walked:0.0} m straight, {turn:0}°")}");
        }

        [Fact]
        public void Behind_its_wall_she_neither_stands_by_you_nor_walks_up_straight()
        {
            // You a step inside the truck by its left wall; she outside that wall.
            var you = new P(-0.2f, 1.8f);
            var her = new P(-2.6f, 1.0f);
            float apart = (you - her).Length;
            // Looked at only as far as where she stops (the old check), the way was straight, and it ended
            // outside the wall.
            var oldNear = ShortOf(her, you);
            Assert.True(TruckLaw.StraightFromHer(false, her.X, her.Z, you.X, you.Z, Stop, Truck, sees: (a, b, c, d) => true));
            Assert.False(InTheRoom(oldNear), $"the old way's end {oldNear} is in the room");
            // Seen all the way to you, it is not straight: by the door's point, and into the room.
            var way = WayIn(her, you, Door, Truck, Truck);
            Assert.Equal(3, way.Count);
            Assert.True(InTheRoom(way[2]), $"her way ends at {way[2]}, not in the room");
            // Nearer, just outside the wall: no longer by you (within 1.8 m she was, by the door's old rule).
            var close = new P(-1.7f, 1.6f);
            float closeApart = (you - close).Length;
            Assert.True(closeApart < TruckLaw.StopShort + 0.4f);
            Assert.False(TruckLaw.Beside(closeApart, walking: false, herIn: false, seesYou: Sees(Truck, close, you), Stop));
            Assert.False(TruckLaw.Beside(apart, walking: false, herIn: false, seesYou: Sees(Truck, her, you), Stop));
        }

        [Fact]
        public void At_its_open_door_she_walks_up_straight_from_where_she_stands()
        {
            var you = new P(0.1f, 2.5f);
            var her = new P(0.3f, -1.0f);
            float apart = (you - her).Length;
            Assert.False(TruckLaw.Beside(apart, walking: false, herIn: false, seesYou: Sees(Truck, her, you), Stop));
            var way = WayIn(her, you, Door, Truck, Truck);
            Assert.Equal(2, way.Count);
            Assert.True(Angle(way[1] - way[0], you - her) < 1f);
            Assert.True(InTheRoom(way[1]), $"she stops at {way[1]}");
            // Arrived, she is by you.
            Assert.True(TruckLaw.Beside((you - way[1]).Length, walking: false, herIn: false, seesYou: Sees(Truck, way[1], you), Stop));
        }

        [Fact]
        public void She_walks_only_to_where_she_stops_but_must_see_you_all_the_way()
        {
            // A cart: in her way it stops her walk; she sees over it.
            var you = new P(0, 3);
            var her = new P(0, -1.5f);
            var cartBetween = (new P(-0.5f, 0.5f), new P(0.5f, 0.5f));   // between her and where she stops
            var cartByYou = (new P(-0.5f, 2.2f), new P(0.5f, 2.2f));     // in the last 1.4 m, which she does not walk
            Assert.False(TruckLaw.StraightFromHer(false, her.X, her.Z, you.X, you.Z, Stop, walks: Plan(cartBetween), sees: Open));
            Assert.True(TruckLaw.StraightFromHer(false, her.X, her.Z, you.X, you.Z, Stop, walks: Plan(cartByYou), sees: Open));
            // A wall in those last metres: she does not see you, so not straight.
            Assert.False(TruckLaw.StraightFromHer(false, her.X, her.Z, you.X, you.Z, Stop, walks: Plan(cartByYou), sees: Plan(cartByYou)));
        }

        /// <summary>
        /// You edge into the truck on its step: half a step in, a quarter back, ten times (2.5 m in all, as in
        /// the log). She stood where her walk in ended, short of you on the line from the door's point.
        /// </summary>
        static (int walks, int back, float walked, float worstTurn) PlayStep(bool now)
        {
            var axis = new P(0, -1); // into the truck
            var you = new P(-0.33f, 18.6f);
            var her = ShortOf(PathPoint, you, TruckLaw.StopShort);
            int walks = 0, back = 0;
            float walked = 0, worstTurn = 0;
            for (int i = 0; i < 20; i++)
            {
                you += axis * (i % 2 == 0 ? 0.5f : -0.25f);
                float apart = (you - her).Length;
                // Before: by you within 1.8 m outside its room, and always in by the door's point.
                bool beside = now ? TruckLaw.Beside(apart, false, false, Sees(Open, her, you), Stop) : apart < TruckLaw.StopShort + 0.4f;
                if (beside) continue;
                var way = now ? WayIn(her, you, PathPoint, Open, Open) : new List<P> { her, PathPoint, ShortOf(PathPoint, you, TruckLaw.StopShort) };
                float turn = Angle(way[1] - way[0], you - her);
                walks++;
                if (turn > 90f) back++;
                walked += Length(way);
                worstTurn = Math.Max(worstTurn, turn);
                her = way[way.Count - 1];
            }
            return (walks, back, walked, worstTurn);
        }

        [Fact]
        public void You_edging_in_on_its_step_never_has_her_walk_back_round_and_only_straight_after_you()
        {
            var old = PlayStep(now: false);
            var now = PlayStep(now: true);
            Say($"old: {old.walks} walks, {old.back} back first, {old.walked:0.0} m, worst {old.worstTurn:0}°");
            Say($"now: {now.walks} walks, {now.back} back first, {now.walked:0.0} m, worst {now.worstTurn:0}°");
            Assert.True(old.back >= 4, $"the old rule walked her back {old.back} times");
            Assert.Equal(0, now.back);
            Assert.True(now.worstTurn < 10f, $"now her way went {now.worstTurn:0}° off the way to you");
            Assert.True(now.walked <= 2.5f + 0.01f, $"now she walked {now.walked:0.0} m after your 2.5 m");
            Assert.True(now.walks < old.walks, $"now {now.walks} walks, before {old.walks}");
        }

        [Fact]
        public void Walking_up_or_far_off_or_in_the_room_the_rules_stay()
        {
            // Walking up to you she goes on to where she stops and a little, wherever she is.
            Assert.False(TruckLaw.Beside(Stop + 0.4f, walking: true, herIn: true, seesYou: true, Stop));
            Assert.True(TruckLaw.Beside(Stop + 0.2f, walking: true, herIn: false, seesYou: true, Stop));
            // In the truck's room she is by you within NearYou, whatever is between (as ever).
            Assert.True(TruckLaw.Beside(2.0f, walking: false, herIn: true, seesYou: false, Stop));
            // Outside its room, from afar: by the level's paths, however clear the line.
            Assert.False(TruckLaw.StraightFromHer(false, 0, 0, 0, TruckLaw.StraightIn + 1f, Stop, Open, Open));
            Assert.True(TruckLaw.StraightFromHer(false, 0, 0, 0, TruckLaw.StraightIn - 1f, Stop, Open, Open));
            // In it: straight, as ever.
            Assert.True(TruckLaw.StraightFromHer(true, 0, 0, 0, 10, Stop, Truck, Truck));
        }
    

        [Fact]
        public void Her_way_in_ends_outside_your_personal_space_even_by_the_doors_point_beside_you()
        {
            // You on its step, the door's point 0.3 from you; she far out on the level.
            var you = new P(0, 2.0f);
            var door = new P(0, 1.7f);
            var her = new P(0.5f, -6f);
            Assert.True(Stop >= Keep + 0.15f, $"her walk stops {Stop} short of you");
            var way = WayIn(her, you, door, Truck, Truck);
            float end = (way[way.Count - 1] - you).Length;
            Assert.InRange(end, Stop - 0.01f, Stop + 0.01f);
            // Before: it ended at the door's point, in your personal space.
            var old = new List<P> { her, door, ShortOf(door, you, TruckLaw.StopShort) };
            Assert.True((old[old.Count - 1] - you).Length < Keep, "the old way ended outside");
            // Two corners in there: the last goes, the one before comes back along its leg.
            var two = EndShortOf(new List<P> { new P(0, -4), new P(0, 0.8f), new P(0.3f, 1.6f) }, you);
            Assert.Equal(2, two.Count);
            Assert.InRange((two[1] - you).Length, Stop - 0.01f, Stop + 0.01f);
            // Already that far off: nothing to bring back; standing in it, all of the way goes.
            Assert.Equal(0f, TruckLaw.BackOff(0, -5, 0, -1, 0, 2, Stop));
            Assert.Equal(1f, TruckLaw.BackOff(0, 1, 0, 1.5f, 0, 2, Stop));
            Assert.Equal(TruckLaw.StopShort, TruckLaw.StopAt(float.NaN));
        }

        /// <summary>Her way in brought to an end where it first comes within <see cref="Stop"/> of
        /// <paramref name="you"/> in the truck's room (<paramref name="inRoom"/>), as the truck does
        /// (TruckLaw.FirstNear).</summary>
        static List<P> EndWhereNear(List<P> way, P you, Func<P, bool> inRoom)
        {
            var xs = way.Select(p => p.X).ToList();
            var zs = way.Select(p => p.Z).ToList();
            if (!TruckLaw.FirstNear(xs, zs, you.X, you.Z, Stop, (i, s) => inRoom(way[i] + (way[i + 1] - way[i]) * s), out int leg, out float t))
                return way;
            var end = way[leg] + (way[leg + 1] - way[leg]) * t;
            var cut = way.Take(leg + 1).ToList();
            cut.Add(end);
            return cut;
        }

        static float Nearest(List<P> way, P you)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < way.Count; i++)
                for (int k = 0; k <= 100; k++)
                    best = Math.Min(best, (way[i] + (way[i + 1] - way[i]) * (k / 100f) - you).Length);
            return best;
        }

        [Fact]
        public void Walking_in_past_you_to_the_doors_point_her_way_ends_where_it_first_comes_near_you()
        {
            // The log: she came from the level's start (0, 0) by the truck's door (0, 10.5) to the door's point of
            // the paths (0, 21.77); you stood 1.1 m beside that line and 2.2 m short of the point. The truck's room:
            // x in [-2.38, 2.37], z in [10.03, 24.15].
            static bool Room(P p) => p.X > -2.38f && p.X < 2.37f && p.Z > 10.03f && p.Z < 24.15f;
            var you = new P(-1.12f, 19.58f);
            var her = new P(0, 0);
            var built = EndShortOf(new List<P> { her, new P(0, 10.5f), PathPoint, ShortOf(PathPoint, you) }, you);
            // As it was: it ended Stop off you, but past you, and went by you in your personal space.
            Assert.InRange((built[built.Count - 1] - you).Length, Stop - 0.01f, Stop + 0.01f);
            Assert.True(built[built.Count - 1].Z > you.Z, $"the old way ended at {built[built.Count - 1]}");
            Assert.True(Nearest(built, you) < Keep, $"the old way came {Nearest(built, you)} near you");
            // Now: it ends where it first comes Stop near you, on her side of you, and never nearer.
            var way = EndWhereNear(built, you, Room);
            var end = way[way.Count - 1];
            Say($"her way ends at {end}, {(end - you).Length:0.00} off you; nearest {Nearest(way, you):0.00}");
            Assert.InRange((end - you).Length, Stop - 0.01f, Stop + 0.01f);
            Assert.True(end.Z < you.Z && MathF.Abs(end.X) < 0.01f, $"ended at {end}");
            Assert.True(Nearest(way, you) >= Stop - 0.01f, $"came {Nearest(way, you)} near you");
            // By the truck's wall outside its room it does not count: a way along its outside, you a step in, is kept.
            var along = new List<P> { new P(-3f, 15f), new P(-3f, 22f) };
            Assert.Equal(2, EndWhereNear(along, new P(-1.8f, 18f), Room).Count);
            Assert.Equal(new P(-3f, 22f).Z, EndWhereNear(along, new P(-1.8f, 18f), Room)[1].Z);
            // A way that ends Stop off you already, or starts by you, or goes off: nothing changes.
            var straight = new List<P> { new P(0, 12f), ShortOf(new P(0, 12f), new P(0, 18f)) };
            Assert.Equal(straight.Count, EndWhereNear(straight, new P(0, 18f), Room).Count);
            Assert.False(TruckLaw.FirstNear(new float[] { 0, 0 }, new float[] { 17f, 12f }, 0, 18f, Stop, null, out _, out _));
            Assert.False(TruckLaw.FirstNear(new float[] { 0, 0 }, new float[] { 10f, 12f }, 0, 18f, Stop, null, out _, out _));
        }
    
        [Fact]
        public void Waiting_in_the_truck_leaves_her_time_to_her_until_you_step_off()
        {
            var w = new TruckLaw.Waiting();
            bool Stand(float seconds, float x, bool byYou)
            {
                bool on = false;
                for (float t = 0; t < seconds; t += 0.1f)
                {
                    on = w.Step(0.1f, x, 0);
                    if (byYou && !on) w.ByYou();
                }
                return on;
            }
            Assert.False(Stand(TruckLaw.WaitsAfter - 1, 1, true));
            Assert.True(Stand(2, 1, true));
            Assert.True(Stand(60, 1.1f, false)); // she is off on a stroll: that does not end it
            Assert.False(Stand(0.1f, 2, false)); // you step off: she is kept by you again
            Assert.False(Stand(60, 2, false));   // not by you yet
            Assert.True(Stand(0.3f, 2, true));
            w.Clear();
            Assert.False(Stand(1, 2, true));
        }
    }
}
