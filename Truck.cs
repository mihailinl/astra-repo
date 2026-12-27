using System.Collections.Generic;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// The truck a level starts and ends in. Its floor is not on the level's navigation mesh, so no way on the
    /// mesh leads into it or out of it: she stopped at its back walls and was put by you in her puff
    /// ('Left Wall Back' and 'Right Wall Back'). With you in it, she walks the level's way to
    /// a point of the mesh at its door (the game's own point of the level's paths at the truck, else the
    /// nearest she can go in from), and from there straight in by her gait, her foot on what is under it
    /// (<see cref="FrameContext.SupportBelow"/>). Out of it the same way: straight to such a point, then the
    /// level's ways again. When she cannot get in for 3 s, she is put by you in the truck in her puff, never
    /// beside it outside.
    /// </summary>
    sealed class Truck
    {
        /// <summary>Her pace in and out, metres a second.</summary>
        const float Pace = 2.5f;
        /// <summary>The highest rise and the deepest drop between two places of her foot on her way, metres:
        /// a step (the foundation's own), and a little more down.</summary>
        const float StepUp = 0.45f, StepDown = 0.6f;
        /// <summary>Her foot: what a crack narrower than this does not swallow (the foundation's own).</summary>
        const float FootRadius = 0.2f;
        /// <summary>How often along a straight way her foot is looked under, metres.</summary>
        const float Sample = 0.25f;
        /// <summary>The heights (knee, chest) at which nothing of the game's may be on a straight way.</summary>
        static readonly float[] SeeHeights = { 0.5f, 1.1f };
        /// <summary>How short of you she stops walking up, metres: outside her personal space
        /// (<see cref="TruckLaw.StopAt"/>), taken every frame.</summary>
        float stopAt = TruckLaw.StopShort;
        /// <summary>Unable to get in to you this long, she is put by you in the truck, seconds.</summary>
        const float GiveUpAfter = 3f;
        /// <summary>Her puff: vanishing, then until it is let go (the foundation's own timing).</summary>
        const float Vanish = 0.12f, PuffDone = 1f;
        /// <summary>A point by you she may be put at: degrees from straight behind you, as the foundation's
        /// own spots (in front at a side first, where you see her).</summary>
        static readonly float[] SpotAngles = { 140, -140, 110, -110, 80, -80, 180, 40, -40, 0 };

        enum Going { None, In, Out }

        object level;
        readonly List<Collider> volume = new List<Collider>();
        float nextVolumeLook;
        bool haveEntry;
        Vector3 entry;
        string entrySource;
        float nextEntryLook;

        readonly List<Vector3> way = new List<Vector3>();
        readonly List<Vector3> corners = new List<Vector3>();
        int corner, straightFrom;
        readonly List<float> planX = new List<float>(), planZ = new List<float>();
        Vector3 wayEntry;
        // Where her way in began, for its line: the door's point of the level's paths, or where she stood.
        string wayFrom;
        Vector3 plannedFor = new Vector3(float.NaN, 0, 0);
        float nextPlan;
        Going going;
        bool walking;
        Gait gait;
        float straightWalked;
        // Her walk in began outside the truck's room: only such a walk is a way IN worth its line (where
        // its floor carries the level's mesh, a step after you inside it is planned the same way).
        bool fromOutside;
        int lastFrame = -10;
        string planWhy;
        float nextOutLook;
        float cantFor;
        string cantWhy;
        bool outFailedSaid;
        float vanishLeft, doneLeft;
        TruckLaw.Waiting waiting;

        /// <summary>You called her: her time is not her own (<see cref="TruckLaw.Waiting"/>) until you have waited again.</summary>
        public void Called() => waiting.Clear();

        /// <summary>Her puff by you in the truck, under way: true while it has this frame (whatever else
        /// she was about to do). Every frame, before anything else.</summary>
        public bool Puffing(FrameContext f, PlayerInfo player)
        {
            float dt = f.DeltaTime;
            if (doneLeft > 0 && (doneLeft -= dt) <= 0) f.Cues.Trigger("teleport_done");
            if (vanishLeft <= 0) return false;
            f.Hold(player.Feet);
            if ((vanishLeft -= dt) <= 0) PutBy(f, player);
            return true;
        }

        /// <summary>One frame of her with the truck: true when this frame is the truck's (you are in it, or
        /// she is on her way out of it), false when the ordinary follow has it (while you wait in the truck,
        /// <see cref="TruckLaw.Waiting"/>, too). <paramref name="beside"/>:
        /// she stands by you in the truck.</summary>
        public bool Step(FrameContext f, PlayerInfo player, out bool beside)
        {
            beside = false;
            var her = f.Her;
            stopAt = TruckLaw.StopAt(f.Follow.KeepDistance);
            bool skipped = Time.frameCount != lastFrame + 1;
            lastFrame = Time.frameCount;
            // Frames between were another's (her puff, a job, a look, a stay): her walk here is not taken up
            // where it stopped. She was elsewhere since, and the leg from there was never looked at: a job
            // that ended far off had her walk on straight to the old point at the door, through walls.
            if (skipped && (going != Going.None || walking || way.Count > 0))
            {
                Idle();
                nextPlan = 0;
                nextOutLook = 0;
            }
            if (!RepoWorld.InLevel && !RepoWorld.InShop)
            {
                Forget();
                return false;
            }
            NewLevel();
            bool youIn = TruckGame.YouIn();
            if (youIn) LearnVolume();
            if (!youIn) waiting.Clear();
            else if (waiting.Step(f.DeltaTime, player.Feet.x, player.Feet.z))
            {
                Idle();
                return false;
            }
            bool herIn = HerIn(her.Position);
            bool mine = youIn ? WithYou(f, player, herIn, out beside) : (herIn || going == Going.Out) && Out(f);
            if (beside) waiting.ByYou();
            if (!mine) Idle();
            return mine;
        }

        bool WithYou(FrameContext f, PlayerInfo player, bool herIn, out bool beside)
        {
            beside = false;
            var her = f.Her;
            var feet = player.Feet;
            float apart = Flat(feet - her.Position);
            if (going == Going.Out) Idle();
            // By you: in the truck, or outside its room (its step, its ramp, the floor at its door) while she sees
            // you, never through its wall (TruckLaw.Beside). The rays only where they decide.
            bool sees = !herIn && apart < TruckLaw.Within(walking, stopAt) && Sees(f, her.Position, feet);
            if (TruckLaw.Beside(apart, walking, herIn, sees, stopAt))
            {
                if (going == Going.In && fromOutside)
                    Plugin.Log?.LogInfo($"truck: in by {wayEntry} ({wayFrom}), {straightWalked:0.0} m straight");
                Idle();
                cantFor = 0;
                beside = true;
                // Come in walking (the ordinary follow, her walk in): she stops in her stride, not dead.
                f.Halt(feet);
                return true;
            }
            if (apart > f.Follow.TeleportDistance)
            {
                Puff(f, $"you are in it {apart:0.0} m away");
                return true;
            }
            if (!Plan(f, herIn, feet, out string why))
            {
                Cant(f, why);
                f.Halt(feet);
                return true;
            }
            if (!Walk(f, out bool there))
            {
                Cant(f, $"no ground under her foot at {her.Position}");
                f.Hold(feet);
                return true;
            }
            cantFor = 0;
            // At the end of her way (you moved under a metre since): she stands by you there.
            if (there)
            {
                if (going == Going.In && fromOutside)
                    Plugin.Log?.LogInfo($"truck: in by {wayEntry} ({wayFrom}), {straightWalked:0.0} m straight");
                Idle();
                beside = true;
            }
            return true;
        }

        /// <summary>Out of the truck without you: straight to a point of the mesh at its door; there the
        /// ordinary follow takes her on.</summary>
        bool Out(FrameContext f)
        {
            var her = f.Her;
            if (going != Going.Out)
            {
                if (Time.time < nextOutLook) return false;
                if (!WayOut(f, her.Position, out string why))
                {
                    if (!outFailedSaid)
                        Plugin.Log?.LogInfo($"truck: no straight way out from {her.Position} ({why}); the follower takes her");
                    outFailedSaid = true;
                    nextOutLook = Time.time + 1f;
                    return false;
                }
                outFailedSaid = false;
            }
            if (!Walk(f, out _))
            {
                Plugin.Log?.LogInfo($"truck: no ground under her foot on her way out at {her.Position}; the follower takes her");
                nextOutLook = Time.time + 1f;
                return false;
            }
            if (Flat(wayEntry - her.Position) < 0.4f)
            {
                Plugin.Log?.LogInfo($"truck: out by {wayEntry} ({entrySource}), {straightWalked:0.0} m straight");
                Idle();
            }
            return true;
        }

        /// <summary>The way to you: in the truck, straight to you; outside it with a straight way to you from
        /// where she stands (its step, its ramp, the floor at its door), straight from there too; else the level's
        /// way to its door, and straight in from there. Asked again when you have moved a metre, at most twice a
        /// second.</summary>
        bool Plan(FrameContext f, bool herIn, Vector3 feet, out string why)
        {
            why = null;
            if (way.Count > 0 && (Flat(feet - plannedFor) < 1f || Time.time < nextPlan)) return true;
            if (way.Count == 0 && Time.time < nextPlan)
            {
                why = planWhy;
                return false;
            }
            nextPlan = Time.time + 0.5f;
            var her = f.Her.Position;
            if (herIn)
            {
                var stop = ShortOf(her, feet);
                if (!Straight(f, her, stop, out why)) return Drop(out why, $"no straight way to you in the truck: {why}");
                // Already in on her way in (you moved): the line for the way in is still to come.
                if (going == Going.In) BeginKeep();
                else Begin(Going.None);
                way.Add(her);
                way.Add(stop);
                straightFrom = 0;
                plannedFor = feet;
                return true;
            }
            // Outside its room with a straight way to you from where she stands, and nothing between you all the
            // way: straight in from there (TruckLaw.StraightFromHer). By the door's point of the level's paths,
            // behind her on its step, she walked back to it and round.
            var near = ShortOf(her, feet);
            float herY = her.y, yourY = feet.y;
            if (TruckLaw.StraightFromHer(false, her.x, her.z, feet.x, feet.z, stopAt,
                    walks: (ax, az, bx, bz) => Straight(f, new Vector3(ax, herY, az), new Vector3(bx, herY, bz), out _),
                    sees: (ax, az, bx, bz) => Sees(f, new Vector3(ax, herY, az), new Vector3(bx, yourY, bz))))
            {
                if (going != Going.In)
                {
                    Begin(Going.In);
                    fromOutside = volume.Count > 0 && !InVolume(her);
                }
                else BeginKeep();
                way.Add(her);
                way.Add(near);
                straightFrom = 0;
                wayEntry = her;
                wayFrom = "straight from where she stood";
                plannedFor = feet;
                return true;
            }
            if (!Entry(f, feet, out var at, out why)) return Drop(out why, why);
            var o = NavPath.Options.Default;
            o.Snap = 2f;
            o.MaxLength = 120f;
            if (!NavPath.Find(her, at, corners, o)) return Drop(out why, $"no way on the mesh to the truck's door at {at}");
            if (going != Going.In)
            {
                Begin(Going.In);
                fromOutside = volume.Count > 0 && !InVolume(her);
            }
            else BeginKeep();
            way.AddRange(corners);
            if (Flat(way[way.Count - 1] - at) > 0.05f) way.Add(at);
            straightFrom = way.Count - 1;
            var stopIn = ShortOf(at, feet);
            if (Flat(stopIn - at) > 0.05f) way.Add(stopIn);
            // The door's point itself may be in your personal space (by you on its step): her way ends before it.
            EndShortOf(feet);
            // You beside her line to the door's point, short of it: her way ends where it first comes near you.
            EndWhereNear(feet);
            wayEntry = at;
            wayFrom = entrySource;
            plannedFor = feet;
            return true;
        }

        bool Drop(out string why, string reason)
        {
            why = planWhy = reason;
            way.Clear();
            corner = 0;
            walking = false;
            return false;
        }

        /// <summary>A way in to <paramref name="feet"/>: a point of the level's mesh she walks straight in
        /// from, to where she stops short of you. The one found last in this level first, then the game's
        /// own point of its paths at the truck, then the nearest point of the mesh round you.</summary>
        bool Entry(FrameContext f, Vector3 feet, out Vector3 at, out string why)
        {
            why = null;
            if (haveEntry && Straight(f, entry, ShortOf(entry, feet), out why))
            {
                at = entry;
                return true;
            }
            at = feet;
            if (Time.time < nextEntryLook)
            {
                why = why ?? "no way in found yet";
                return false;
            }
            nextEntryLook = Time.time + 1f;
            if (TruckGame.PathPoint(out var point) && NavPath.Floor(point, 2f, out var onMesh)
                && Straight(f, onMesh, ShortOf(onMesh, feet), out why))
                return Found(onMesh, "the truck's point of the level's paths", out at);
            if (Nearest(f, feet, toIt: false, out var near, out string nearWhy))
                return Found(near, "the nearest point of the mesh", out at);
            why = $"no point of the mesh to walk straight in from ({why ?? nearWhy})";
            return false;
        }

        bool Found(Vector3 p, string source, out Vector3 at)
        {
            haveEntry = true;
            entry = p;
            entrySource = source;
            at = p;
            return true;
        }

        /// <summary>The way out from <paramref name="her"/>: straight to the way in of this level, else to
        /// the game's point of its paths at the truck, else to the nearest point of the mesh.</summary>
        bool WayOut(FrameContext f, Vector3 her, out string why)
        {
            why = null;
            Vector3 at;
            if (haveEntry && Straight(f, her, entry, out why)) at = entry;
            else if (TruckGame.PathPoint(out var point) && NavPath.Floor(point, 2f, out var onMesh) && Straight(f, her, onMesh, out why))
            {
                at = onMesh;
                entrySource = "the truck's point of the level's paths";
            }
            else if (Nearest(f, her, toIt: true, out at, out string nearWhy)) entrySource = "the nearest point of the mesh";
            else
            {
                why = why ?? nearWhy;
                return false;
            }
            Begin(Going.Out);
            way.Add(her);
            way.Add(at);
            straightFrom = 0;
            wayEntry = at;
            return true;
        }

        /// <summary>The nearest point of the level's mesh round <paramref name="p"/> (rings of 1.5 to 7 m)
        /// that she walks straight to it from (<paramref name="toIt"/>: from p to the point) or in from.</summary>
        bool Nearest(FrameContext f, Vector3 p, bool toIt, out Vector3 at, out string why)
        {
            at = p;
            why = "no mesh round the truck";
            for (float r = 1.5f; r <= 7f; r += 0.75f)
            {
                float best = float.MaxValue;
                for (int i = 0; i < 12; i++)
                {
                    var c = p + Quaternion.Euler(0, i * 30f, 0) * Vector3.forward * r;
                    if (!NavPath.Floor(c, 1.5f, out var m) || Flat(m - c) > 0.75f) continue;
                    float d = Flat(m - p);
                    if (d >= best) continue;
                    bool clear = toIt ? Straight(f, p, m, out why) : Straight(f, m, ShortOf(m, p), out why);
                    if (!clear) continue;
                    best = d;
                    at = m;
                }
                if (best < float.MaxValue) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether she walks straight from <paramref name="a"/> to <paramref name="b"/>: nothing of the
        /// game's at her knee or her chest between them (<see cref="FrameContext.Raycast"/>), and ground under
        /// her foot every <see cref="Sample"/> (<see cref="FrameContext.SupportBelow"/>), never higher than a
        /// step above the last, nor lower than <see cref="StepDown"/> below it.
        /// </summary>
        static bool Straight(FrameContext f, Vector3 a, Vector3 b, out string why)
        {
            why = null;
            float length = Flat(b - a);
            if (length < 0.05f) return true;
            foreach (float h in SeeHeights)
            {
                var from = a + Vector3.up * h;
                var d = b + Vector3.up * h - from;
                float l = d.magnitude;
                if (f.Raycast(from, d / l, l, out var hit))
                {
                    why = $"'{hit.collider.name}' {hit.distance:0.0} m on at {h:0.0} m up";
                    return false;
                }
            }
            var dir = new Vector3(b.x - a.x, 0, b.z - a.z) / length;
            float y = a.y;
            for (float s = Sample; ; s += Sample)
            {
                if (s > length) s = length;
                var p = a + dir * s;
                if (!f.SupportBelow(new Vector3(p.x, y + StepUp, p.z), StepUp + StepDown, FootRadius, out var g, skipMovingBodies: true))
                {
                    why = $"no ground {s:0.0} m on";
                    return false;
                }
                y = g.point.y;
                if (s >= length) return true;
            }
        }

        /// <summary>One frame of her walk along <see cref="way"/> by her gait, her foot on what is under it.
        /// False with no ground under her next step (she stays). <paramref name="there"/>: at its end.</summary>
        bool Walk(FrameContext f, out bool there)
        {
            there = false;
            var her = f.Her;
            var at = her.Position;
            if (!walking)
            {
                // Setting off in the stride she already had (the ordinary follow's), the way she went: no stop to
                // start.
                gait = Gait.Moving(f);
                gait.Speed = Mathf.Min(gait.Speed, Pace);
                walking = true;
            }
            while (corner < way.Count - 1 && Passed(at, corner)) corner++;
            var c = way[corner];
            bool last = corner == way.Count - 1;
            // A corner on the way at the gait's corner pace (at full pace she swung wide of it, into a door
            // frame); the last one with a stop there, but on her way out (the follow takes her on).
            var step = last ? gait.Walk(at, c, Pace, f.DeltaTime, stopThere: going != Going.Out)
                : gait.Walk(at, c, way[corner + 1], Pace, f.DeltaTime);
            var p = at + step;
            if (!f.SupportBelow(new Vector3(p.x, at.y + StepUp, p.z), StepUp + StepDown, FootRadius, out var g, skipMovingBodies: true))
            {
                gait.Stop();
                return false;
            }
            p.y = g.point.y;
            if (corner > straightFrom) straightWalked += Flat(step);
            her.Position = p;
            her.Airborne = false;
            if (gait.Speed > 0.05f) her.Facing = Vector3.RotateTowards(her.Facing, gait.Direction, 6f * f.DeltaTime, 0f);
            there = last && Flat(c - p) <= Gait.ArrivedWithin && gait.Speed < 0.2f;
            return true;
        }

        /// <summary>Corner <paramref name="i"/> is behind her: within 0.4 m, or gone past along the leg into it
        /// (within a metre: her gait's arc swung round it).</summary>
        bool Passed(Vector3 at, int i)
        {
            var c = way[i];
            float d = Flat(c - at);
            if (d < 0.4f) return true;
            if (i == 0 || d > 1f) return false;
            var prev = way[i - 1];
            return (at.x - c.x) * (c.x - prev.x) + (at.z - c.z) * (c.z - prev.z) > 0;
        }

        void Cant(FrameContext f, string why)
        {
            cantFor += f.DeltaTime;
            if (why != null) cantWhy = why;
            if (cantFor > GiveUpAfter) Puff(f, $"she cannot get in to you for {cantFor:0.0} s: {cantWhy ?? "no way in"}");
        }

        void Puff(FrameContext f, string why)
        {
            Plugin.Log?.LogInfo($"truck: {why}; put by you in the truck in her puff");
            f.Cues.Trigger("teleport_out");
            vanishLeft = Vanish;
            doneLeft = 0;
            Idle();
            cantFor = 0;
            cantWhy = null;
        }

        /// <summary>Put her by you in the truck: a spot a metre or so from you inside it with ground under it
        /// at your feet' height and nothing between (in front at a side first), else the foundation's spot by
        /// you, else your feet.</summary>
        void PutBy(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            var feet = player.Feet;
            var back = Horizontal(-player.Forward);
            if (back == Vector3.zero) back = Vector3.back;
            var chest = feet + Vector3.up * 1.2f;
            var spot = feet;
            bool found = false;
            foreach (float distance in new[] { 1.2f, 0.9f })
            {
                foreach (float angle in SpotAngles)
                {
                    var dir = Quaternion.AngleAxis(angle, Vector3.up) * back;
                    var c = feet + dir * distance;
                    if (volume.Count > 0 && !InVolume(c)) continue;
                    if (f.Raycast(chest, dir, distance, out _)) continue;
                    if (!f.SupportBelow(c + Vector3.up * StepUp, StepUp + StepDown, FootRadius, out var g, skipMovingBodies: true)
                        || Mathf.Abs(g.point.y - feet.y) > 0.3f) continue;
                    spot = g.point;
                    found = true;
                    break;
                }
                if (found) break;
            }
            if (!found && f.TrySpotNear(feet, player.Forward, 1.2f, out var near) && (volume.Count == 0 || InVolume(near))) spot = near;
            her.Position = spot;
            var look = Horizontal(feet - spot);
            her.Facing = look == Vector3.zero ? Horizontal(player.Forward) : look;
            her.Placed = true;
            her.Airborne = false;
            Plugin.Log?.LogInfo($"truck: put by you at {spot}, {Flat(feet - spot):0.0} m from you");
            // ...in her puff (raised before her new place goes out: the engine throws it where she appears).
            f.Cues.Trigger("teleport_in");
            doneLeft = PuffDone;
        }

        /// <summary>She at <paramref name="her"/> sees you at <paramref name="feet"/>: nothing of the game's
        /// between you at her knee or at her chest, each to yours (your own colliders are skipped). A wall shuts
        /// both; a cart only the knee, a screen overhead only the chest.</summary>
        static bool Sees(FrameContext f, Vector3 her, Vector3 feet)
        {
            foreach (float h in SeeHeights)
            {
                var from = her + Vector3.up * h;
                var d = feet + Vector3.up * h - from;
                float l = d.magnitude;
                if (l < 0.05f || !f.Raycast(from, d / l, l, out _)) return true;
            }
            return false;
        }

        /// <summary>Where she stops walking up to <paramref name="to"/> from <paramref name="from"/>:
        /// <see cref="stopAt"/> short of it, or <paramref name="from"/> when nearer than that.</summary>
        Vector3 ShortOf(Vector3 from, Vector3 to)
        {
            float d = Flat(to - from);
            if (d <= stopAt) return from;
            return Vector3.Lerp(from, to, (d - stopAt) / d);
        }

        /// <summary>Her way ended where it first comes within <see cref="stopAt"/> of you in the truck's room
        /// (<see cref="TruckLaw.FirstNear"/>): not past you to the door's point and back, at her full pace by you.</summary>
        void EndWhereNear(Vector3 feet)
        {
            if (way.Count < 2) return;
            planX.Clear();
            planZ.Clear();
            foreach (var p in way)
            {
                planX.Add(p.x);
                planZ.Add(p.z);
            }
            if (!TruckLaw.FirstNear(planX, planZ, feet.x, feet.z, stopAt,
                    (i, s) => InVolume(Vector3.Lerp(way[i], way[i + 1], s)), out int leg, out float t)) return;
            var end = Vector3.Lerp(way[leg], way[leg + 1], t);
            way.RemoveRange(leg + 1, way.Count - leg - 1);
            way.Add(end);
            straightFrom = Mathf.Min(straightFrom, way.Count - 1);
        }

        /// <summary>Her way's end brought back along it out of where she stops short of you
        /// (<see cref="TruckLaw.BackOff"/>).</summary>
        void EndShortOf(Vector3 feet)
        {
            while (way.Count > 1)
            {
                var a = way[way.Count - 2];
                var b = way[way.Count - 1];
                float s = TruckLaw.BackOff(a.x, a.z, b.x, b.z, feet.x, feet.z, stopAt);
                if (s <= 0) return;
                if (s >= 1)
                {
                    way.RemoveAt(way.Count - 1);
                    continue;
                }
                way[way.Count - 1] = Vector3.Lerp(b, a, s);
                return;
            }
        }

        void Begin(Going g)
        {
            way.Clear();
            corner = 0;
            going = g;
            straightWalked = 0;
        }

        /// <summary>A new way in on the same walk in (you moved): the metres walked straight are kept.</summary>
        void BeginKeep()
        {
            way.Clear();
            corner = 0;
        }

        void Idle()
        {
            way.Clear();
            corner = 0;
            going = Going.None;
            walking = false;
            plannedFor = new Vector3(float.NaN, 0, 0);
        }

        void Forget()
        {
            Idle();
            waiting.Clear();
            level = null;
            volume.Clear();
            haveEntry = false;
            cantFor = 0;
        }

        /// <summary>Another level: its truck, its door, its way in are new.</summary>
        void NewLevel()
        {
            var now = RepoWorld.Level;
            if (ReferenceEquals(now, level)) return;
            Forget();
            level = now;
            outFailedSaid = false;
        }

        /// <summary>The truck's room (the game's room volume marked as the truck): learned from the rooms
        /// you are in while you are in it, else from the truck's point of the level's paths.</summary>
        void LearnVolume()
        {
            if (volume.Count > 0 || Time.time < nextVolumeLook) return;
            nextVolumeLook = Time.time + 1f;
            var room = TruckGame.RoomOfYours() ?? TruckGame.RoomOfPathPoint();
            if (room == null) return;
            foreach (var c in room.GetComponentsInChildren<Collider>(true))
                if (c.isTrigger) volume.Add(c);
            if (volume.Count == 0) volume.AddRange(room.GetComponentsInChildren<Collider>(true));
            if (volume.Count == 0) return;
            var b = volume[0].bounds;
            foreach (var c in volume) b.Encapsulate(c.bounds);
            Plugin.Log?.LogInfo($"truck: its room '{room.name}', {volume.Count} volume(s), {b.min}..{b.max}");
        }

        /// <summary>She is in the truck: in its room, and not on the level's mesh.</summary>
        bool HerIn(Vector3 p)
        {
            if (volume.Count == 0 || !InVolume(p)) return false;
            return !(NavPath.Floor(p, 0.6f, out var m) && Mathf.Abs(m.y - p.y) < 0.3f);
        }

        bool InVolume(Vector3 p)
        {
            var q = p + Vector3.up * 0.3f;
            foreach (var c in volume)
            {
                if (c == null) continue;
                if (c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex))
                {
                    if ((c.ClosestPoint(q) - q).sqrMagnitude < 1e-6f) return true;
                }
                else if (c.bounds.Contains(q)) return true;
            }
            return false;
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;

        static Vector3 Horizontal(Vector3 v)
        {
            v.y = 0;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.zero;
        }

        /// <summary>What the truck reads of the game, by name.</summary>
        static class TruckGame
        {
            static readonly GameType PlayerAvatarT = GameType.Find("PlayerAvatar");
            static readonly Member<object> AvatarRooms = PlayerAvatarT.Member<object>("RoomVolumeCheck");
            static readonly GameType RoomVolumeCheckT = GameType.Find("RoomVolumeCheck");
            static readonly Member<bool> InTruck = RoomVolumeCheckT.Member<bool>("inTruck");
            static readonly Member<object> CurrentRooms = RoomVolumeCheckT.Member<object>("CurrentRooms");
            static readonly GameType RoomVolumeT = GameType.Find("RoomVolume");
            static readonly Member<bool> RoomIsTruck = RoomVolumeT.Member<bool>("Truck");
            static readonly GameType LevelGeneratorT = GameType.Find("LevelGenerator");
            static readonly Member<object> LevelPathTruck = LevelGeneratorT.Member<object>("LevelPathTruck");
            static readonly GameType LevelPointT = GameType.Find("LevelPoint");
            static readonly Member<object> PointRoom = LevelPointT.Member<object>("Room");

            // An explicit static constructor: these lookups run at first use, after the game has loaded.
            static TruckGame() { }

            static object YourRooms
            {
                get
                {
                    var pc = RepoPlayer.Local;
                    return pc == null ? null : AvatarRooms.Get(RepoPlayer.Avatar(pc));
                }
            }

            /// <summary>You are in the truck, by the game's own reckoning (its room volumes).</summary>
            public static bool YouIn() => InTruck.Get(YourRooms);

            public static Component RoomOfYours()
            {
                foreach (var room in Repo.Components(CurrentRooms.Get(YourRooms)))
                    if (RoomIsTruck.Get(room)) return room;
                return null;
            }

            static Component PointOfPaths => LevelPathTruck.Get(LevelGeneratorT.Static<object>("Instance")) as Component;

            public static Component RoomOfPathPoint()
            {
                var point = PointOfPaths;
                return point != null && PointRoom.Get(point) is Component room && room != null && RoomIsTruck.Get(room) ? room : null;
            }

            /// <summary>The game's own point of the level's paths at the truck (its creatures' way there).</summary>
            public static bool PathPoint(out Vector3 at)
            {
                var point = PointOfPaths;
                at = point != null ? point.transform.position : Vector3.zero;
                return point != null;
            }
        }
    }
}
