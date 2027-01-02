using System;
using System.Collections.Generic;
using Astra.Bridge;
using Astra.Repo.Shared;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// Her work for you in a level (<c>danger = "game"</c> tools of <see cref="RepoLink"/>): one job at a
    /// time, the newest ask replacing the other. A job moves HER in the frame (<see cref="Step"/>, from
    /// <see cref="RepoBrain"/>) and the game's objects in the physics step (<see cref="Fixed"/>, from the
    /// plugin's FixedUpdate), with forces only, at the pace of play.
    /// <para>It ends on its own (<see cref="Over"/>) when it is done or cannot go on, and at once when you
    /// are no longer alone in your own game, die or leave the level: whatever the Link session does.</para>
    /// <para>A monster near her (<see cref="FrameContext.Alarm"/>) makes it wait: she sets down what she carries
    /// or lets go of the cart, and goes on with it once the monster is gone.</para>
    /// </summary>
    sealed class Work
    {
        /// <summary>How a job ended: the words of <c>work_ended</c> (link-v1.md §5).</summary>
        public enum End { none, done, bag_full, tool_too_weak, nothing_left, too_far, stopped, failed }

        /// <summary>A job's frames and physics steps stop holding if its frame has not run for this long
        /// (she is no longer drawn, the game paused…), seconds.</summary>
        const float StepLapse = 0.5f;

        Job job;
        float lastStep;
        readonly WorkPause pause = new WorkPause();

        /// <summary>A job ended on its own (not by a call: stop_work, a new job or move answer for
        /// themselves): how, and how many it brought.</summary>
        public event Action<End, int> Over;

        public bool Active => job != null;

        /// <summary>What she is doing: <c>idle</c>, <c>pushing_cart</c>, <c>collecting</c>, <c>carrying</c>.</summary>
        public string Task => job?.Task ?? "idle";

        /// <summary>The cart she pushes now, or null.</summary>
        public Component Cart => job is CartJob c ? c.Cart : null;

        public bool PushingCart => job is CartJob c && c.AtHandle;

        public bool Carrying => job is CarryJob c && c.Holding || job is LiftJob l && l.Helping;

        /// <summary>Her grab beam's three points while she holds something (<see cref="GrabBeam"/>): her hand,
        /// the point it is pulled to, and the thing.</summary>
        public bool Beam(out Vector3 hand, out Vector3 bend, out Vector3 at)
        {
            if (job is CarryJob c) return c.Beam(out hand, out bend, out at);
            if (job is LiftJob l) return l.Beam(out hand, out bend, out at);
            hand = bend = at = Vector3.zero;
            return false;
        }

        public void Start(Job next)
        {
            Stop(tell: false);
            job = next;
            pause.Reset();
            lastStep = Time.time;
        }

        /// <summary>End the job: <paramref name="tell"/> when it was not your call that ended it.</summary>
        public void Stop(bool tell)
        {
            if (job == null) return;
            var j = job;
            job = null;
            j.Let();
            if (tell) Over?.Invoke(End.stopped, j.Progress);
        }

        /// <summary>Every frame she is placed, while a job runs: she walks, pushes or carries. False when the
        /// frame is not the job's: it waits while a monster alarms her.</summary>
        public bool Step(FrameContext f, PlayerInfo player)
        {
            if (job == null) return false;
            lastStep = Time.time;
            if (!RepoWorld.InLevel || !RepoWorld.Alone)
            {
                Stop(tell: true);
                return true;
            }
            switch (pause.Step(f.Alarm != null && job.CanWait, job.Progress, Time.time))
            {
                case WorkPause.Turn.Aside:
                    return false;
                case WorkPause.Turn.PutDown:
                    if (job.Rest(f, player))
                    {
                        job.Let();
                        pause.Down();
                        Plugin.Log?.LogInfo($"work: {job.Task} waits: a monster is near");
                        return false;
                    }
                    break;
                case WorkPause.Turn.Resume:
                    Plugin.Log?.LogInfo($"work: {job.Task} goes on");
                    job.Resume();
                    if (job.Ended == End.none) job.Step(f, player);
                    break;
                default:
                    job.Step(f, player);
                    break;
            }
            if (job != null && job.Ended != End.none) Finish();
            return true;
        }

        /// <summary>Every physics step: what she holds moves.</summary>
        public void Fixed(float dt)
        {
            if (job == null || pause.Waiting) return;
            if (Time.time - lastStep > StepLapse)
            {
                // Her frames stopped (she is not drawn, the level is unloading): nothing moves by itself.
                job.Let();
                return;
            }
            job.Fixed(dt);
            if (job != null && job.Ended != End.none) Finish();
        }

        void Finish()
        {
            var j = job;
            job = null;
            j.Let();
            Over?.Invoke(j.Ended, j.Progress);
        }
    }

    /// <summary>One job of <see cref="Work"/>.</summary>
    abstract class Job
    {
        public Work.End Ended = Work.End.none;
        public int Progress;
        public abstract string Task { get; }
        public abstract void Step(FrameContext f, PlayerInfo player);
        public abstract void Fixed(float dt);
        /// <summary>Whether a monster near her makes it wait.</summary>
        public virtual bool CanWait => true;
        /// <summary>One frame of leaving it for a while: true once her hands are free, else the frame was this.</summary>
        public virtual bool Rest(FrameContext f, PlayerInfo player) => true;
        /// <summary>After <see cref="Rest"/>: it goes on from where she and everything else are now.</summary>
        public virtual void Resume() { }
        /// <summary>Let go of everything (it may be called more than once).</summary>
        public abstract void Let();

        protected static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;

        /// <summary>The longest way back to a job that waited, metres: you may have gone far meanwhile.</summary>
        protected const float WayBack = 250f;

        protected static float Length(List<Vector3> way)
        {
            float sum = 0;
            for (int i = 1; i < way.Count; i++) sum += Flat(way[i] - way[i - 1]);
            return sum;
        }

        protected static Vector3 FlatDir(Vector3 v)
        {
            v.y = 0;
            return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.zero;
        }

        /// <summary>A path on the level's navigation mesh, else a straight line when the two are close.</summary>
        /// <summary>A way from <paramref name="from"/> to <paramref name="to"/> on the level's mesh, keeping
        /// <paramref name="clearance"/> metres off its edges (<see cref="NavPath.Options.Clearance"/>); a
        /// straight line when there is none and the two are close.</summary>
        static float nextExplain;
        static int sightMask = -1;
        /// <summary>The level's static geometry, which hides the goal from the end of a part of a way.</summary>
        protected static int SightMask => sightMask >= 0 ? sightMask : sightMask = LayerMask.GetMask("Default");
        protected static readonly float[] WallLooks = { 0.3f, 1.0f, 1.6f };

        static Vector3 standFeet = new Vector3(float.NaN, 0, 0), stand, standLogged = new Vector3(float.NaN, 0, 0);
        static float standAt;

        /// <summary>Where to stand by someone at <paramref name="feet"/>: there, when the level's mesh is
        /// right under them; else (on a table, a bed, crates) the nearest floor within 5 m that they can see,
        /// else the nearest. The nearest alone was in the next room, through the wall, three times (R.E.P.O.:
        /// the cart left there, and she waited there until they got down).</summary>
        public static Vector3 StandFor(Vector3 feet)
        {
            if (Vector3.Distance(feet, standFeet) < 0.3f && Time.time - standAt < 1f) return stand;
            string how;
            // On the floor: the mesh keeps off the walls by its agent's radius, so by a wall or in a corner the
            // nearest of it is up to 0.9 m off (he stood on the floor and was "off it");
            // and only the mesh he sees (the next room's lies a wall's width further).
            if (NavPath.Floor(feet, 0.9f, out var under) && Mathf.Abs(under.y - feet.y) < 0.4f
                && (Flat(under - feet) < 0.3f || Sees(feet + Vector3.up * 1.2f, under, out _))) { stand = feet; how = null; }
            else if (FloorSeenFrom(feet, feet + Vector3.up * 1.2f, 5f, out var seen)) { stand = seen; how = "the nearest floor he sees"; }
            else if (NavPath.Floor(feet, 5f, out var near)) { stand = near; how = $"the nearest floor (none he sees: {lastBlock})"; }
            else { stand = feet; how = null; } // no floor near: the truck, the lobby, a level still loading
            if (how != null && !(Vector3.Distance(stand, standLogged) < 0.5f))
            {
                standLogged = stand;
                Plugin.Log?.LogInfo($"stand: he is off the floor at {feet}; {how}: {stand}, {Vector3.Distance(feet, stand):0.0} m");
            }
            standFeet = feet;
            standAt = Time.time;
            return stand;
        }

        /// <summary>The nearest floor of the level's mesh to <paramref name="p"/>, within <paramref name="radius"/>,
        /// that one sees from <paramref name="eye"/> (nothing of the level between).</summary>
        static string lastBlock;

        /// <summary>Whether one at <paramref name="eye"/> sees one standing on <paramref name="floor"/>: the
        /// chest or the head (to a point half a metre up, desks and crates hid every floor around him).</summary>
        static bool Sees(Vector3 eye, Vector3 floor, out string block)
        {
            block = null;
            if (!Physics.Linecast(eye, floor + Vector3.up * 1.0f, out var hit, SightMask, QueryTriggerInteraction.Ignore)) return true;
            if (!Physics.Linecast(eye, floor + Vector3.up * 1.6f, SightMask, QueryTriggerInteraction.Ignore)) return true;
            block = $"{hit.collider.name} at {hit.distance:0.0} m";
            return false;
        }

        public static bool FloorSeenFrom(Vector3 p, Vector3 eye, float radius, out Vector3 floor)
        {
            floor = p;
            float best = float.MaxValue;
            for (float r = 0.5f; r <= radius + 0.01f; r += 0.5f)
            {
                for (int i = 0; i < 12; i++)
                {
                    var c = p + Quaternion.Euler(0, i * 30f, 0) * Vector3.forward * r;
                    // The floor below the ring, not at his height: up on crates every ring point was over
                    // 0.6 m above the floor and none was found.
                    if (!NavPath.Floor(c, 2.5f, out var m) || Flat(m - c) > 0.6f || m.y > p.y + 0.4f) continue;
                    float d = Vector3.Distance(m, p);
                    if (d >= best) continue;
                    // Seen: the chest or the head of one standing there (to a point half a metre up, the
                    // desks and the crates of a room hid every floor around him on a table).
                    if (!Sees(eye, m, out var block)) { lastBlock = block; continue; }
                    best = d;
                    floor = m;
                }
                if (best < float.MaxValue) return true;
            }
            return false;
        }

        protected static bool Route(Vector3 from, Vector3 to, List<Vector3> corners, float maxLength, float clearance = 0f)
        {
            var o = NavPath.Options.Default;
            o.Snap = 2f;
            o.MaxLength = maxLength;
            o.Clearance = clearance;
            // R.E.P.O.'s mesh stops at door thresholds: a way that ends just short of the goal, the goal in
            // sight past the threshold, is taken.
            o.Partial = 2.5f;
            o.PartialSight = SightMask;
            if (NavPath.Find(from, to, corners, o)) return true;
            if (Time.time >= nextExplain)
            {
                nextExplain = Time.time + 5f;
                Plugin.Log?.LogInfo($"no way on the mesh ({Flat(to - from):0.0} m{(Flat(to - from) > 6f ? "" : ", straight")}): {NavPath.Explain(from, to, o)}");
            }
            if (Flat(to - from) > 6f) return false;
            corners.Clear();
            corners.Add(from);
            corners.Add(to);
            return true;
        }
    }

    /// <summary>
    /// She pushes a cart by its handle, as you would: up to you (<see cref="Kind.Come"/>), behind you
    /// wherever you go (<see cref="Kind.Follow"/>), or into the extraction zone (<see cref="Kind.ToExtraction"/>).
    /// First she walks to its handle; then, every physics step, the cart is <b>handled</b> (as when a
    /// player holds it: <see cref="Carts.Hold"/>) and pushed by a capped change of its velocity toward the
    /// next corner of its path, turned to face the way it goes.
    /// </summary>
    sealed class CartJob : Job
    {
        public enum Kind { Follow, Come, ToExtraction }

        /// <summary>Her pace to the handle, metres a second.</summary>
        const float WalkPace = 3f;
        /// <summary>The cart's top speed, metres a second (a player walking; the game caps a pushed cart at 5).</summary>
        const float CartPace = 2.4f;
        /// <summary>How hard she speeds it up or brakes it, metres a second squared.</summary>
        const float CartAccel = 3.5f;
        /// <summary>Its fastest turn, radians a second.</summary>
        const float TurnRate = 1.8f;
        /// <summary>Following, the cart stays this far behind you, metres.</summary>
        const float FollowGap = 3.5f;
        /// <summary>Brought to you, it stops this far from you, metres.</summary>
        const float ComeGap = 2.5f;
        /// <summary>Following, a cart this far from you for <see cref="LostFor"/> has lost you, metres.</summary>
        const float LostAt = 30f;
        const float LostFor = 3f;
        /// <summary>No headway for this long: a new path, seconds; for <see cref="GiveUpAfter"/> in all: failed.</summary>
        const float StuckAfter = 4f;
        const float GiveUpAfter = 10f;
        /// <summary>The longest path she takes a cart along, metres.</summary>
        public const float MaxPath = 250f;
        /// <summary>The farthest cart she goes for, metres.</summary>
        public const float Reach = 40f;

        public readonly Component Cart;
        readonly Rigidbody rb;
        public readonly Kind What;
        readonly Component point;

        readonly Walker herWay = new Walker();
        readonly Walker cartWay = new Walker();
        readonly List<Vector3> corners = new List<Vector3>();

        public bool AtHandle { get; private set; }
        /// <summary>It waited for a monster: she comes back to it from wherever you went.</summary>
        bool back;
        float handleFor = 25f;
        float started, nextPath, lostSince = -1, noWaySince = -1, backUntil, headway, blockedSince = -1;
        /// <summary>Going up stairs: the height to lift the cart to (NaN on the level), and how high it rides
        /// above the floor where the floor is level.</summary>
        float climbTo = float.NaN, ride = float.NaN;
        /// <summary>Following: where you stood when the cart could get no closer; it waits until you move on.</summary>
        Vector3? waitingFrom;
        /// <summary>Her push when the cart is held back (going at less than 40% of the pace it should for a
        /// quarter of a second), metres a second squared: about a hand's (the game's own push reaches
        /// 5 m/s at once).</summary>
        const float BlockedAccel = 25f;
        /// <summary>How long a stuck cart backs off before a new way, seconds.</summary>
        const float BackFor = 0.8f;

        void End(Work.End why, string what)
        {
            Plugin.Log?.LogInfo($"cart: {why}: {what}");
            Ended = why;
        }
        /// <summary>How long she goes on without a way before she gives up, seconds.</summary>
        const float NoWayFor = 3f;
        Vector3 pathGoal;
        bool wantMove;
        bool straight = true;
        float nextStraight;
        Vector3 stuckFrom;
        float stuckSince, stuckTotal;

        public override string Task => "pushing_cart";

        /// <summary>How far its path keeps off walls: half its width and a margin, metres (the mesh is baked
        /// for creatures narrower than a cart, so a path along the mesh's own corners scrapes it along door
        /// frames).</summary>
        float Clearance
        {
            get
            {
                Carts.Box(Cart, out _, out _, out var size);
                return Mathf.Clamp(Mathf.Min(size.x, size.z) * 0.5f + 0.2f, 0.45f, 1f);
            }
        }

        public CartJob(Component cart, Kind what, Component point)
        {
            Cart = cart;
            rb = Carts.Body(cart);
            What = what;
            this.point = point;
            started = Time.time;
        }

        /// <summary>Where she stands to push: just behind the handle, the cart ahead of her.</summary>
        Vector3 Spot(out Vector3 forward)
        {
            var handle = Carts.Handle(Cart);
            forward = FlatDir(Cart.transform.position - handle);
            if (forward == Vector3.zero) forward = FlatDir(Cart.transform.forward);
            return handle - forward * 0.45f;
        }

        Vector3 Goal(PlayerInfo player)
        {
            if (What == Kind.ToExtraction) return RepoWorld.ZoneFloor(point);
            return Job.StandFor(player.Feet);
        }

        public override void Step(FrameContext f, PlayerInfo player)
        {
            if (Cart == null || rb == null)
            {
                End(Work.End.failed, "the cart is gone");
                return;
            }
            if (Carts.HeldByPlayer(Cart))
            {
                // You took the cart yourself: it is yours to push now.
                Ended = Work.End.stopped;
                return;
            }
            var spot = Spot(out var forward);
            var her = f.Her;
            if (!AtHandle)
            {
                if (!herWay.HasPath || Flat(herWay.End - spot) > 0.8f)
                {
                    if (!Route(her.Position, spot, corners, back ? WayBack : Reach * 2)) { End(Work.End.failed, $"no way from her to the handle ({Flat(spot - her.Position):0.0} m)"); return; }
                    herWay.Set(corners);
                    handleFor = Mathf.Max(handleFor, Length(corners) * 1.5f / WalkPace);
                }
                if (herWay.Step(f, WalkPace) || Flat(her.Position - spot) < 0.35f)
                {
                    AtHandle = true;
                    stuckFrom = Cart.transform.position;
                    stuckSince = Time.time;
                }
                else if (Time.time - started > handleFor) End(Work.End.failed, $"did not reach the handle in {handleFor:0} s ({Flat(spot - her.Position):0.0} m left)");
                return;
            }

            // At the handle: she stays with it, facing the way it goes.
            Walker.Place(f, spot, forward, 10f);

            var at = Cart.transform.position;
            var goal = Goal(player);
            float toGoal = Flat(goal - at);
            // Near only with no wall between: the cart was left in the next room, its wall within ComeGap
            // of him (twice).
            if (Time.time >= nextStraight)
            {
                nextStraight = Time.time + 0.25f;
                straight = NavPath.Straight(at, goal, 1.5f);
            }
            switch (What)
            {
                case Kind.Follow:
                    if (toGoal > LostAt)
                    {
                        if (lostSince < 0) lostSince = Time.time;
                        else if (Time.time - lostSince > LostFor) { End(Work.End.too_far, $"you are {toGoal:0} m from the cart"); return; }
                    }
                    else lostSince = -1;
                    wantMove = toGoal > FollowGap || !straight && toGoal > 1f;
                    // Parked by you after it could get no closer: it waits until you move on.
                    if (waitingFrom is Vector3 w)
                    {
                        if (Flat(player.Feet - w) < 2.5f) wantMove = false;
                        else waitingFrom = null;
                    }
                    break;
                case Kind.Come:
                    wantMove = toGoal > ComeGap || !straight && toGoal > 1f;
                    if (!wantMove && Speed < 0.3f) { Ended = Work.End.done; return; }
                    break;
                default:
                    if (RepoWorld.PointFinished(point)) { Ended = Work.End.done; return; }
                    // All of it in, not just its middle: what sticks out is not counted, and a full
                    // cart's load may be crushed at the edge. Or, a zone smaller than the cart: at its middle.
                    wantMove = !Carts.WhollyInZone(Cart, point) && toGoal > 0.4f;
                    if (!wantMove && Speed < 0.3f) { Ended = Work.End.done; return; }
                    break;
            }
            if (!wantMove)
            {
                cartWay.Clear();
                stuckSince = Time.time;
                stuckFrom = at;
                return;
            }
            if (Time.time >= nextPath && (!cartWay.HasPath || cartWay.Done || Flat(goal - pathGoal) > 1.5f))
            {
                nextPath = Time.time + 1f;
                if (Route(at, goal, corners, MaxPath, Clearance))
                {
                    cartWay.Set(corners);
                    pathGoal = goal;
                    noWaySince = -1;
                }
                else
                {
                    // No way this time: the old one is kept and asked again in a second; only after
                    // NoWayFor without one does she give up.
                    if (noWaySince < 0) noWaySince = Time.time;
                    else if (Time.time - noWaySince > NoWayFor)
                    {
                        End(What == Kind.Follow ? Work.End.too_far : Work.End.failed, $"no way for the cart for {NoWayFor:0} s");
                        return;
                    }
                    if (!cartWay.HasPath || cartWay.Done) return;
                }
            }
            // Stairs: the height the cart should have a little way on, from the floor the path runs on (its
            // corners lie on the mesh) and how high the cart rides above the floor where it is level.
            climbTo = float.NaN;
            if (cartWay.HasPath && NavPath.Floor(at, 1.5f, out var floor))
            {
                var ahead = cartWay.Peek(new Vector3(at.x, floor.y, at.z), 0.9f);
                float rise = ahead.y - floor.y;
                if (Mathf.Abs(rise) < 0.05f) ride = Mathf.Lerp(float.IsNaN(ride) ? at.y - floor.y : ride, at.y - floor.y, 0.2f);
                if (rise > 0.1f && !float.IsNaN(ride)) climbTo = ahead.y + ride + 0.05f;
            }
            // Headway: a cart that has not moved half a metre in StuckAfter gets a new path; one that is
            // stuck for GiveUpAfter in all is left where it is.
            if (Flat(at - stuckFrom) > 0.5f)
            {
                headway += Flat(at - stuckFrom);
                stuckFrom = at;
                stuckSince = Time.time;
                // Three metres of headway since: what held it before is behind it.
                if (headway > 3f) stuckTotal = 0;
            }
            else if (Time.time - stuckSince > StuckAfter)
            {
                if (What == Kind.Follow && toGoal < 8f)
                {
                    // Near you and no closer to get (you went under a table, or where a cart does not
                    // pass): it waits here until you move on, rather than give up.
                    Plugin.Log?.LogInfo($"cart: no closer to you than {toGoal:0.0} m: waits until you move");
                    waitingFrom = player.Feet;
                    stuckSince = Time.time;
                    stuckTotal = 0;
                    cartWay.Clear();
                    return;
                }
                stuckTotal += Time.time - stuckSince;
                stuckSince = Time.time;
                headway = 0;
                Plugin.Log?.LogInfo($"cart: no headway for {StuckAfter:0} s at {at} ({stuckTotal:0} s in all): backs off, new way");
                // Caught on a door frame or a corner: back off a little, then a new way.
                backUntil = Time.time + BackFor;
                cartWay.Clear();
                nextPath = backUntil;
                if (stuckTotal > GiveUpAfter) End(Work.End.failed, $"stuck for {stuckTotal:0} s");
            }
        }

        /// <summary>The cart stays where it is; she walks back to its handle after.</summary>
        public override bool Rest(FrameContext f, PlayerInfo player)
        {
            AtHandle = wantMove = false;
            herWay.Clear();
            cartWay.Clear();
            return true;
        }

        public override void Resume()
        {
            back = true;
            handleFor = 25f;
            started = Time.time;
            lostSince = noWaySince = blockedSince = -1;
            backUntil = nextPath = stuckTotal = headway = 0;
            waitingFrom = null;
            climbTo = float.NaN;
        }

        float Speed => rb != null ? Flat(rb.GetPointVelocity(rb.worldCenterOfMass)) : 0;

        public override void Fixed(float dt)
        {
            if (!AtHandle || Cart == null || rb == null) return;
            Carts.Hold(Cart);
            var at = Cart.transform.position;
            var v = rb.GetPointVelocity(rb.worldCenterOfMass);
            var flatV = new Vector3(v.x, 0, v.z);
            Vector3 want = Vector3.zero, dir = Vector3.zero;
            if (Time.time < backUntil)
            {
                // Backing off: straight back, toward the handle, slowly; no turn.
                var back = FlatDir(Carts.Handle(Cart) - at);
                want = back * 0.8f;
                rb.AddTorque(Vector3.up * -rb.angularVelocity.y, ForceMode.VelocityChange);
            }
            else if (wantMove && cartWay.HasPath)
            {
                var aim = cartWay.Aim(at, 1.3f);
                dir = FlatDir(aim - at);
                float left = cartWay.Remaining(at);
                float pace = Mathf.Min(CartPace, 0.5f + left * 0.8f);
                // A sharp turn first, then speed: never swing a loaded cart round at full pace.
                var forward = FlatDir(at - Carts.Handle(Cart));
                float cos = forward == Vector3.zero ? 1f : Vector3.Dot(forward, dir);
                want = dir * pace * Mathf.Clamp01((cos + 0.2f) / 1.2f);
                float yawError = forward == Vector3.zero ? 0 : Vector3.SignedAngle(forward, dir, Vector3.up) * Mathf.Deg2Rad;
                float wantYaw = Mathf.Clamp(yawError * 2.5f, -TurnRate, TurnRate);
                rb.AddTorque(Vector3.up * (wantYaw - rb.angularVelocity.y), ForceMode.VelocityChange);
            }
            else
            {
                // Holding still at the handle: no spin.
                rb.AddTorque(Vector3.up * -rb.angularVelocity.y, ForceMode.VelocityChange);
            }
            // Against a lip (a door threshold, a seam in the floor) a gentle push dies: there it pushes as
            // hard as your hand does (PhysGrabCart.CartSteer sets the speed outright), never past `want`.
            float wanted = want.magnitude;
            bool blocked = wanted > 0.3f && Vector3.Dot(flatV, want / wanted) < wanted * 0.4f;
            if (!blocked) blockedSince = -1;
            else if (blockedSince < 0) blockedSince = Time.time;
            float accel = blocked && Time.time - blockedSince > 0.25f ? BlockedAccel : CartAccel;
            var change = Vector3.ClampMagnitude(want - flatV, accel * dt);
            if (!float.IsNaN(climbTo) && want != Vector3.zero)
            {
                // Up stairs she lifts the front over the steps, as you would by the handle: the cart rises
                // toward the height of the floor just ahead, never faster than 2.5 m/s.
                float vy = Mathf.Clamp((climbTo - at.y) * 6f, 0f, 2.5f);
                change.y = Mathf.Clamp(vy - v.y, -BlockedAccel * dt, BlockedAccel * dt);
            }
            rb.AddForce(change, ForceMode.VelocityChange);
        }

        public override void Let()
        {
            if (Cart != null) Carts.Release(Cart);
        }
    }

    /// <summary>
    /// She carries valuables, gently: one (<see cref="CarryJob(Component, Dest, Component, Component)"/>:
    /// the one you look at or hold), or one after another (collect: the ones you have found, or she has
    /// seen, near you or the cart), into a cart, into the extraction zone, or to you. She walks up to it,
    /// lifts it in front of her (<see cref="RigidbodyCarry"/>: a spring toward a point before her, capped
    /// speed and acceleration, slower for what breaks easily), walks there with it, sets it down and lets go.
    /// </summary>
    /// <summary>
    /// Lifting together: you hold a valuable too heavy for one, she takes its other side with her beam. Two
    /// players' grabs add up in R.E.P.O. (each pulls with the force of its strength, the thing's mass
    /// against them all); hers is a second grab as strong as yours: while both hold it, the game's own mass
    /// override (as for a handled cart) makes it as light to your grab as half of it. She stands beside it,
    /// on your right; you let go, she lets go.
    /// </summary>
    sealed class LiftJob : Job
    {
        /// <summary>How long you may let go before it is over, seconds.</summary>
        const float LetGoFor = 1.0f;
        /// <summary>How near the thing she must be for her beam to reach it, metres.</summary>
        const float BeamReach = 3f;
        /// <summary>How long she may take to get to it, seconds.</summary>
        const float GetThereIn = 12f;
        const float WalkPace = 3.5f;

        readonly Component item, grabObject;
        readonly Rigidbody body;
        readonly float mass;
        readonly Walker way = new Walker();
        readonly List<Vector3> corners = new List<Vector3>();
        float started, letGoSince = -1, nextWay, helpedFor;
        Vector3 hand, smoothSpot;
        bool reached, walking;

        /// <summary>Lifting with you what you hold: <paramref name="grabObject"/> is the game's grab object (a
        /// valuable's or any other thing's).</summary>
        public LiftJob(Component grabObject)
        {
            item = grabObject;
            this.grabObject = grabObject;
            body = Valuables.GrabBody(grabObject);
            mass = Valuables.GrabMass(grabObject);
            started = Time.time;
        }

        public override string Task => "lifting_together";

        /// <summary>She holds it with you: she does not let its whole weight drop on you; you let go, and she is free.</summary>
        public override bool CanWait => false;

        /// <summary>Her beam is on it and both of you hold it.</summary>
        public bool Helping { get; private set; }

        public bool Beam(out Vector3 from, out Vector3 bend, out Vector3 at)
        {
            from = hand;
            at = body != null ? body.worldCenterOfMass : Vector3.zero;
            bend = Vector3.Lerp(from, at, 0.5f) + Vector3.up * 0.35f;
            return Helping;
        }

        public override void Step(FrameContext f, PlayerInfo player)
        {
            if (item == null || body == null || Valuables.GrabDead(grabObject))
            {
                Ended = Work.End.failed;
                return;
            }
            bool youHold = RepoPlayer.HeldOrLookedAt(out bool held) is Component h && held && h == grabObject;
            if (!youHold)
            {
                if (letGoSince < 0) letGoSince = Time.time;
                else if (Time.time - letGoSince > LetGoFor)
                {
                    Plugin.Log?.LogInfo($"lift: you let go of {item.name} after {helpedFor:0} s together");
                    Progress = helpedFor > 1f ? 1 : 0;
                    Ended = helpedFor > 1f ? Work.End.done : Work.End.stopped;
                    return;
                }
            }
            else letGoSince = -1;

            // Her place: beside it, on your right, a little nearer you than it is.
            var at = body.worldCenterOfMass;
            var away = FlatDir(at - player.Feet);
            if (away == Vector3.zero) away = FlatDir(player.Forward);
            var right = Vector3.Cross(Vector3.up, away);
            var spot = new Vector3(at.x, player.Feet.y, at.z) + right * 1.3f - away * 0.4f;
            if (NavPath.Floor(spot, 1.5f, out var onFloor)) spot = onFloor;
            // Smoothed: the spot follows your every step and turn, she should not (R.E.P.O.:
            // set anew each frame, she twitched and flickered).
            smoothSpot = smoothSpot == Vector3.zero ? spot : Vector3.Lerp(smoothSpot, spot, f.DeltaTime * 3f);
            var her = f.Her;
            float off = Flat(her.Position - smoothSpot);
            if (off > 2.5f)
            {
                // Far: along the level's paths, facing the way she goes.
                if (Time.time >= nextWay || !way.HasPath || way.Done)
                {
                    nextWay = Time.time + 0.75f;
                    if (Route(her.Position, smoothSpot, corners, 60f)) way.Set(corners);
                }
                if (way.HasPath && !way.Done) way.Step(f, WalkPace);
                walking = true;
            }
            else
            {
                way.Clear();
                // Near: she keeps up beside you, walking when it moves away (more than half a metre, and
                // then until she stands there), by her gait, facing the way she walks; standing, she turns
                // to it. Facing it while she went sideways, her walk ran at it.
                if (off > 0.5f) walking = true;
                if (walking && Walker.StepTo(f, smoothSpot, WalkPace, 8f)) walking = false;
                if (!walking) Walker.Place(f, her.Position, FlatDir(at - her.Position), 4f);
            }
            var facing = FlatDir(at - her.Position);
            hand = her.Position + Vector3.up * 1.0f + facing * 0.3f + Vector3.Cross(Vector3.up, facing) * 0.18f;
            bool near = Vector3.Distance(hand, at) < BeamReach;
            if (near && !reached)
            {
                reached = true;
                Plugin.Log?.LogInfo($"lift: her beam is on {item.name} ({mass:0.0} kg; to each of you {mass * 0.5f:0.0})");
            }
            if (!reached && Time.time - started > GetThereIn)
            {
                Plugin.Log?.LogInfo($"lift: could not get to {item.name} in {GetThereIn:0} s ({Flat(spot - her.Position):0.0} m left)");
                Ended = Work.End.failed;
                return;
            }
            Helping = near && youHold;
            if (Helping) helpedFor += Time.deltaTime;
        }

        public override void Fixed(float dt)
        {
            // Every physics step while both hold it: the game drops the override 0.2 s after the last.
            if (Helping) Carts.OverrideMass(grabObject, mass * 0.5f, 0.2f);
        }

        public override void Let() => Helping = false;
    }

    sealed class CarryJob : Job
    {
        public enum Dest { Cart, Extraction, Player }

        enum Phase { ToItem, WaitRelease, Lift, Haul, Over, Down, Settle, PutBack }

        /// <summary>Her pace to an item, metres a second.</summary>
        const float WalkPace = 3f;
        /// <summary>The farthest item she goes for, metres.</summary>
        public const float Reach = 30f;
        /// <summary>Collecting, she takes what lies this close to you (or to the cart), metres.</summary>
        public const float CollectRange = 15f;
        /// <summary>The heaviest she lifts with a grab of strength 1 (it grows with your strength upgrades),
        /// kg. To tune in the game.</summary>
        public const float MaxMassPerStrength = 4.5f;
        /// <summary>The highest above the floor she stands on that she takes a thing from, metres.</summary>
        const float ReachUp = 2.5f;
        /// <summary>How long one item may take, seconds.</summary>
        const float ItemTimeout = 45f;
        /// <summary>Items in a row she could not bring before collecting gives up.</summary>
        const int FailuresInARow = 3;

        readonly Dest dest;
        readonly Component cart;
        readonly Component point;
        readonly bool collect;
        readonly int maxItems;
        readonly bool aroundCart;
        readonly HashSet<int> skipped = new HashSet<int>();
        int failuresInARow;

        Component item; // its ValuableObject
        Rigidbody body;
        float halfHeight, halfWidth;
        /// <summary>Its value a frame ago: a drop is logged with where it happened.</summary>
        int lastValue;
        float valueAtStart;
        Phase phase;
        float phaseAt, itemAt;
        readonly HashSet<int> passedOver = new HashSet<int>();
        readonly RigidbodyCarry carry = new RigidbodyCarry();
        readonly Walker way = new Walker();
        readonly List<Vector3> corners = new List<Vector3>();
        Vector3 holdAt, hand;
        /// <summary>Lifting: it is up at her chest's height, now on to her.</summary>
        bool raised, outOver, outWayKnown, cartSpotKnown;
        /// <summary>Where in the cart it goes, in the cart box's own frame (it moves with the cart).</summary>
        Vector3 cartSpot;
        Vector3 liftFrom, outDir, drawTo, outWay;
        string putBackWhy;
        /// <summary>Setting it down only for a while: a monster is near.</summary>
        bool resting;
        /// <summary>It waited for a monster: she comes back to it from wherever you went.</summary>
        bool back;
        float itemFor = ItemTimeout;
        float raisedFor = -1;

        public bool Beam(out Vector3 from, out Vector3 bend, out Vector3 at)
        {
            from = hand;
            bend = holdAt;
            at = body != null ? body.worldCenterOfMass : Vector3.zero;
            return carry.Holding && body != null && item != null;
        }
        bool wayToItem;

        public override string Task => collect ? "collecting" : "carrying";

        public bool Holding => carry.Holding;

        /// <summary>One item: <paramref name="first"/>; or, collecting (<paramref name="maxItems"/> &gt; 0), the
        /// first of several.</summary>
        public CarryJob(Component first, Dest dest, Component cart, Component point, int maxItems = 0, bool aroundCart = false)
        {
            this.dest = dest;
            this.cart = cart;
            this.point = point;
            collect = maxItems > 0;
            this.maxItems = maxItems;
            this.aroundCart = aroundCart;
            Begin(first);
        }

        void Begin(Component v)
        {
            item = v;
            body = v != null ? Valuables.Body(v) : null;
            halfHeight = v != null ? Mathf.Max(0.1f, Valuables.BoundsOf(v).extents.y) : 0.2f;
            valueAtStart = v != null ? Valuables.Value(v) : 0;
            lastValue = Mathf.RoundToInt(valueAtStart);
            var ext = v != null ? Valuables.BoundsOf(v).extents : Vector3.one * 0.2f;
            halfWidth = Mathf.Max(ext.x, ext.z);
            way.Clear();
            wayToItem = false;
            resting = back = false;
            itemFor = ItemTimeout;
            phase = v != null && Valuables.Grabbed(v) ? Phase.WaitRelease : Phase.ToItem;
            phaseAt = itemAt = Time.time;
        }

        void Go(Phase p)
        {
            phase = p;
            phaseAt = Time.time;
            way.Clear();
        }

        float InPhase => Time.time - phaseAt;

        /// <summary>How fast and how hard what she carries may move: what breaks easily, slower.</summary>
        static RigidbodyCarry.Settings Gentle(Component v)
        {
            var s = RigidbodyCarry.Settings.Gentle;
            if (Valuables.FragilityOf(v) >= 90f)
            {
                s.MaxSpeed = 1.1f;
                s.MaxAccel = 1.6f;
            }
            return s;
        }

        /// <summary>Whether she can lift it at all (your own grab's strength).</summary>
        public static bool Liftable(Component v) => Valuables.Mass(v) <= MaxMassPerStrength * RepoPlayer.GrabStrength;

        /// <summary>Whether it fits in the cart's box (its sizes against the box's, largest to largest).</summary>
        public static bool Fits(Component v, Component cart)
        {
            Carts.Box(cart, out _, out _, out var box);
            var b = Valuables.BoundsOf(v).size;
            float[] i = { b.x, b.y, b.z }, c = { box.x, box.y, box.z };
            Array.Sort(i);
            Array.Sort(c);
            for (int k = 0; k < 3; k++)
                if (i[k] > c[k] * 1.15f) return false;
            return true;
        }

        public override void Step(FrameContext f, PlayerInfo player)
        {
            if (item == null)
            {
                if (!collect)
                {
                    // Gone from the level (a monster broke it while it lay there): it was not brought.
                    Plugin.Log?.LogInfo("carry: it is gone");
                    Ended = Work.End.failed;
                    return;
                }
                // Collecting, the last one done or given up: the next.
                Next(f, player);
                return;
            }
            if (body == null || Valuables.Broken(item))
            {
                ItemFailed(body == null ? "it has no body" : "it broke");
                return;
            }
            if (Time.time - itemAt > itemFor && phase != Phase.PutBack)
            {
                GiveUp("it took too long");
                return;
            }
            var her = f.Her;
            var at = Valuables.Centre(item);
            int value = Valuables.Value(item);
            if (value < lastValue)
                Plugin.Log?.LogWarning($"carry: {item.name} lost ${lastValue - value} while {phase} at {at}, moving {carry.Speed:0.0} m/s, her at {her.Position}, facing {her.Facing}; touching {Touching()}");
            lastValue = value;
            switch (phase)
            {
                case Phase.WaitRelease:
                    // You hold it: she takes it once you let go.
                    f.Hold(at);
                    if (!Valuables.Grabbed(item)) Go(Phase.ToItem);
                    else if (InPhase > 8f) Ended = Work.End.stopped;
                    return;
                case Phase.ToItem:
                {
                    if (Valuables.Grabbed(item))
                    {
                        // You took it after all.
                        ItemFailed("you took it", skipOnly: true);
                        return;
                    }
                    var spot = at - FlatDir(at - her.Position) * 0.8f;
                    // Up on a high shelf or a ledge: she stands on the floor below and reaches up with her
                    // beam, as you would; out of reach above 2.5 m.
                    if (!NavPath.Floor(spot, 1.2f, out _) && NavPath.Floor(spot, 3f, out var below))
                    {
                        if (at.y - below.y > ReachUp) { ItemFailed($"it is {at.y - below.y:0.0} m above the floor she can stand on"); return; }
                        spot = below;
                    }
                    if (!wayToItem)
                    {
                        spot = OffCarts(at, her.Position, spot);
                        if (!Route(her.Position, spot, corners, back ? WayBack : Reach * 3)) { ItemFailed($"no way from her to it ({Flat(spot - her.Position):0.0} m, her {her.Position}, it {at})"); return; }
                        way.Set(corners);
                        if (back) itemFor = ItemTimeout + Length(corners) * 1.5f / WalkPace;
                        wayToItem = true;
                    }
                    if (way.Step(f, WalkPace) || Flat(her.Position - at) < 1.1f)
                    {
                        // Only what she can reach and see: where her way ended behind a wall, she pulled
                        // things through it.
                        float off = Flat(her.Position - at);
                        // Only from the floor it lies on or one she reaches up from (2.5 m): once she stood 8 m
                        // over a thing and pulled it up to her.
                        float up = at.y - her.Position.y;
                        if (up > ReachUp + 0.3f || up < -1.5f)
                        {
                            ItemFailed($"she cannot get to it: it is {Mathf.Abs(up):0.0} m {(up > 0 ? "over" : "under")} her");
                            return;
                        }
                        // Her beam's reach from where her way ends (a high shelf: the floor under it, up to 3 m off).
                        if (off > 3f)
                        {
                            ItemFailed($"she cannot get to it: {off:0.0} m off where her way ends");
                            return;
                        }
                        // A wall is the level's own (no rigidbody: a chair or a box is not one), between it and
                        // her at every height (under a table it is seen from low, on a shelf from high), and
                        // not what it lies on or in (within half a metre of it: a shelf, a table; a bonsai on
                        // a shelf was given up for "Colliders").
                        string wallName = null;
                        foreach (float h in WallLooks)
                        {
                            if (!Physics.Linecast(her.Position + Vector3.up * h, at, out var wall, SightMask, QueryTriggerInteraction.Ignore)
                                || wall.rigidbody != null || Vector3.Distance(wall.point, at) < 0.5f)
                            {
                                wallName = null;
                                break;
                            }
                            wallName = $"{wall.collider.name} ({Vector3.Distance(wall.point, at):0.0} m from it)";
                        }
                        if (wallName != null)
                        {
                            ItemFailed($"she cannot get to it: {wallName} between");
                            return;
                        }
                        carry.Take(body, Gentle(item));
                        raised = false;
                        outOver = false;
                        liftFrom = body.worldCenterOfMass;
                        outDir = FlatDir(her.Position - liftFrom);
                        drawTo = liftFrom + outDir * 0.5f;
                        outWayKnown = false;
                        cartSpotKnown = false;
                        raisedFor = -1;
                        Go(Phase.Lift);
                    }
                    return;
                }
            }

            // From here on she holds it, in front of her chest.
            if (Valuables.Grabbed(item))
            {
                // You grabbed it from her: hers no longer.
                carry.Release();
                ItemFailed("you grabbed it from her", skipOnly: true);
                return;
            }
            float chest = Mathf.Max(1.1f, halfHeight + 0.8f);
            holdAt = her.Position + her.Facing.normalized * (0.7f + halfHeight * 0.5f) + Vector3.up * chest;
            // Her right hand, held out a little: where her beam starts.
            var facing = FlatDir(her.Facing);
            hand = her.Position + Vector3.up * 1.0f + facing * 0.3f + Vector3.Cross(Vector3.up, facing) * 0.18f;
            switch (phase)
            {
                case Phase.Lift:
                {
                    var com = body.worldCenterOfMass;
                    // Stands on the level's floor, not on what she lifts: drawn out from a lower shelf
                    // under her feet, a calculator lifted her with it, 8 m up.
                    Stand(f, her, at);
                    // High up (a shelf over her head): she steps back while she takes it, so that what she
                    // lowers comes down in front of the shelf, not onto it (R.E.P.O.: a kettle
                    // from a 2.9 m shelf, pulled down toward her chest under it, caught and lost value).
                    bool high = liftFrom.y - her.Position.y > chest + 0.5f;
                    if (high)
                    {
                        var back = new Vector3(liftFrom.x, her.Position.y, liftFrom.z) + outDir * 1.7f;
                        if (NavPath.Floor(back, 1f, out var onFloor)) back = onFloor;
                        float off = Flat(back - her.Position);
                        var face = FlatDir(at - her.Position);
                        if (off > 0.05f) Walker.Place(f, her.Position + FlatDir(back - her.Position) * Mathf.Min(off, 1.2f * f.DeltaTime), face, 6f);
                    }
                    bool under = false;
                    if (!raised)
                    {
                        // Out first: half a metre toward her, a little up to clear a shelf's or a sill's lip
                        // (only sliding when something is right over it: a table top, a window's head), as
                        // high as her chest when it lies lower. Pulled straight at her chest, a thing on a
                        // shelf or under a table catches on the edge.
                        // "Over it" reaches as high as it is lifted to: a table top 0.7 m over a thing on the
                        // floor, a shelf over one on a table, were missed by a 0.6 m look, and it was pulled up
                        // into them (R.E.P.O.: a calculator, a USB stick). While something is over
                        // it, it slides on toward her, out from under.
                        under = Physics.Raycast(com, Vector3.up, Mathf.Max(0.6f, holdAt.y + 0.3f - com.y), SightMask, QueryTriggerInteraction.Ignore);
                        var toHer = FlatDir(her.Position - liftFrom);
                        if (under)
                        {
                            // The way out from under: toward her, unless a side is clear sooner (a thing on a
                            // shelving unit's lower shelf, reached from its end, comes out at the front).
                            if (!outWayKnown)
                            {
                                outWay = OutWay(com, toHer, Mathf.Max(0.6f, holdAt.y + 0.3f - com.y));
                                outWayKnown = true;
                            }
                            drawTo = new Vector3(com.x, liftFrom.y + 0.05f, com.z) + outWay * 0.4f;
                            carry.Target = drawTo;
                        }
                        else
                        {
                            float y = Mathf.Max(liftFrom.y + 0.15f, holdAt.y);
                            carry.Target = new Vector3(drawTo.x, y, drawTo.z);
                            // Out, or as near it as it gets (a 2 kg gold bar stayed 0.31 m short and was given
                            // up).
                            if (carry.Gap < 0.2f || carry.Gap < 0.5f && InPhase > 2f && carry.Speed < 0.3f) raised = true;
                        }
                    }
                    else
                    {
                        // Then to her chest, and only there does she walk off with it. The gap is to what it is
                        // pulled to now: on the frame it came out, it was still the way out (a kettle from a
                        // 2.9 m shelf was hauled from up there and lost value).
                        // From high up: out over where she holds things first, at the height it came out at,
                        // then down.
                        if (high && !outOver)
                        {
                            carry.Target = new Vector3(holdAt.x, Mathf.Max(com.y, holdAt.y), holdAt.z);
                            if (Flat(com - holdAt) < 0.25f) outOver = true;
                        }
                        else
                        {
                            // Near enough to her chest, or as near as it gets (a big soft toy stayed 0.37 m off
                            // and was given up): Haul carries it on and waits for it if
                            // it lags.
                            carry.Target = holdAt;
                            if (raisedFor < 0) raisedFor = Time.time;
                            if (carry.Gap < 0.3f || carry.Gap < 0.8f && Time.time - raisedFor > 1.5f && carry.Speed < 0.3f)
                            {
                                Go(Phase.Haul);
                                return;
                            }
                        }
                    }
                    if (InPhase > (high ? 9f : 6f))
                        GiveUp($"it did not lift (gap {carry.Gap:0.00} m{(raised ? "" : under ? ", drawing it out from under something" : ", drawing it out")}; "
                            + $"moved {Vector3.Distance(com, liftFrom):0.00} m, from {liftFrom} toward {carry.Target}, her at {her.Position}"
                            + $"{(body.isKinematic ? ", kinematic" : "")}{(body.useGravity ? "" : ", no gravity")}, {body.mass:0.0} kg)");
                    return;
                }
                case Phase.Haul:
                {
                    var target = Destination(player, out float arriveWithin);
                    if (!way.HasPath)
                    {
                        // Her way keeps what she holds off the walls: it is in front of her, as wide as it is.
                        float clear = Mathf.Clamp(halfWidth + 0.3f, 0.45f, 1f);
                        if (!Route(her.Position, target, corners, Reach * 8, clear)) { GiveUp($"no way from her to where it goes ({Flat(target - her.Position):0.0} m)"); return; }
                        way.Set(corners);
                    }
                    // Near the cart, over its rim before she gets there: carried at her chest it reached the
                    // cart's side before she did, and hit it (R.E.P.O.: a fossil lost $232).
                    var hold = holdAt;
                    bool lifting = false;
                    if (dest == Dest.Cart && Flat(her.Position - target) < arriveWithin + 1.6f)
                    {
                        Carts.Box(cart, out var box, out _, out var boxSize);
                        float over = box.y + boxSize.y * 0.5f + halfHeight + 0.25f;
                        if (hold.y < over) hold.y = over;
                        lifting = body.worldCenterOfMass.y < over - 0.15f;
                    }
                    carry.Target = hold;
                    // She waits for what she carries when it lags behind (it caught on something), and while
                    // it goes up over the cart's rim.
                    float pace = carry.Gap > 1.0f || lifting ? 0 : carry.Using.MaxSpeed * 0.85f;
                    if (carry.Gap > 3f && InPhase > 2f) { GiveUp($"it fell behind ({carry.Gap:0.0} m)"); return; }
                    // Not round bodies: what she carries is the body nearest on her way.
                    if (way.Step(f, pace, roundBodies: false) || Flat(her.Position - target) < arriveWithin)
                    {
                        if (dest == Dest.Cart) ChooseCartSpot();
                        Go(Phase.Over);
                    }
                    return;
                }
                case Phase.Over:
                {
                    // Over the cart's rim (or a little over the floor), then down.
                    var above = DropPoint(player) + Vector3.up * (halfHeight + 0.3f + (dest == Dest.Cart ? CartDepth() : 0f));
                    f.Hold(above);
                    carry.Target = above;
                    if (carry.Gap < 0.2f || InPhase > 3f) Go(Phase.Down);
                    return;
                }
                case Phase.Down:
                {
                    // Set down, not dropped: lowered until its underside is on what lies below it (the
                    // floor, the cart's bottom, what is already in it), and let go only there, still
                    // (R.E.P.O.: a guitar let go above the floor fell and lost value).
                    var drop = DropPoint(player);
                    var com = body.worldCenterOfMass;
                    var b = Valuables.BoundsOf(item);
                    float below = GapBelow(b.center, b.min.y);
                    float y = float.IsInfinity(below) ? drop.y + halfHeight + 0.05f : com.y - (below - 0.02f);
                    var down = new Vector3(drop.x, y, drop.z);
                    f.Hold(down);
                    carry.Target = down;
                    bool there = dest == Dest.Player || InPlace(at);
                    bool resting = below < 0.05f && carry.Speed < 0.25f;
                    // Stuck short of it: let go once it is low enough not to hurt (a few cm), or at last.
                    bool late = InPhase > 6f && below < 0.12f || InPhase > 10f;
                    if (there && resting || late)
                    {
                        if (!resting) Plugin.Log?.LogInfo($"carry: let {item.name} go {below:0.00} m above what is under it, after {InPhase:0} s");
                        carry.Release();
                        Go(Phase.Settle);
                    }
                    return;
                }
                case Phase.PutBack:
                {
                    // Given up while she holds it: set down where it is, not dropped (R.E.P.O.:
                    // a calculator she could not get out was let go in the air and lost value).
                    f.Hold(at);
                    var b = Valuables.BoundsOf(item);
                    float below = GapBelow(b.center, b.min.y);
                    if (float.IsInfinity(below) || (below < 0.04f && carry.Speed < 0.2f) || InPhase > 3f)
                    {
                        if (resting)
                        {
                            carry.Release();
                            // Set down where it goes: delivered.
                            if (InPlace(at)) { resting = false; Go(Phase.Settle); }
                            else Begin(item);
                            return;
                        }
                        ItemFailed(putBackWhy);
                        return;
                    }
                    var c = body.worldCenterOfMass;
                    carry.Target = new Vector3(c.x, c.y - (below - 0.02f), c.z);
                    return;
                }
                case Phase.Settle:
                    f.Hold(at);
                    if (InPhase < 0.6f) return;
                    Delivered(f, player);
                    return;
            }
        }

        /// <summary>Where she walks with it: beside the cart, to the zone, to you.</summary>
        Vector3 Destination(PlayerInfo player, out float arriveWithin)
        {
            switch (dest)
            {
                case Dest.Cart:
                    Carts.Box(cart, out var centre, out _, out var size);
                    arriveWithin = Mathf.Max(size.x, size.z) * 0.5f + 0.9f;
                    return new Vector3(centre.x, cart.transform.position.y, centre.z);
                case Dest.Extraction:
                    arriveWithin = 1.5f;
                    return RepoWorld.ZoneFloor(point);
                default:
                    arriveWithin = 1.7f;
                    return player.Feet;
            }
        }

        /// <summary>Where it goes down: the middle of the cart's box, of the zone, before you.</summary>
        Vector3 DropPoint(PlayerInfo player)
        {
            switch (dest)
            {
                case Dest.Cart:
                {
                    Carts.Box(cart, out var centre, out var rotation, out var size);
                    return cartSpotKnown ? centre + rotation * cartSpot : centre - Vector3.up * (size.y * 0.5f);
                }
                case Dest.Extraction:
                    return RepoWorld.ZoneFloor(point);
                default:
                    // Before you, clear of you however wide it is.
                    return player.Feet + FlatDir(player.Forward) * (0.9f + halfWidth);
            }
        }

        static readonly RaycastHit[] hitsBelow = new RaycastHit[16];
        static readonly Collider[] inTheWay = new Collider[16];

        /// <summary>
        /// Where in the cart it goes: of a grid over the cart's floor (3 across, 4 along, kept its own
        /// half-width and 6 cm from the sides), the spot where it would come to rest lowest, nearer the
        /// middle first (8 cm of height for a metre off it). Set down at the middle every time, things went on top of one another (R.E.P.O.:
        /// a cocktail glass set on another thing tipped over and lost value).
        /// </summary>
        void ChooseCartSpot()
        {
            Carts.Box(cart, out var centre, out var rotation, out var size);
            var b = Valuables.BoundsOf(item);
            // Kept well off the sides: its whole half-width and a hand more (at 0.8 of it, plus 3 cm, things
            // were set down at the very edge, nearly falling outside).
            float half = Mathf.Max(b.extents.x, b.extents.z) + 0.06f;
            // The cart's own parts over its floor (its handle at one end) are not things in it: those spots
            // looked full, and everything went to the other end on top of one another.
            // Of the cart, only its floor counts.
            // Of the cart, its every collider (its own rigidbody's, or under its object) is the cart: with
            // only its rigidbody's, half the spots looked full of the cart's own parts.
            var cartBody = Carts.Body(cart);
            var cartRoot = cart.transform;
            float floorY = centre.y - size.y * 0.5f + 0.1f;
            // The cart's "in the cart" box, the one the game counts loot by; at the handle's end a hand more
            // (things went too near that end; walls cast for were not found).
            float xNeg = size.x * 0.5f, xPos = xNeg, zNeg = size.z * 0.5f, zPos = zNeg;
            var handleAt = Quaternion.Inverse(rotation) * (Carts.Handle(cart) - centre);
            float handleZ = handleAt.z;
            // At the handle's end a hand more, and never past the handle point (it lies at that end's wall of
            // the game's box: 0.31 m from the middle of a box 0.61 m deep).
            if (handleZ > 0) zPos = Mathf.Min(zPos, handleZ) - 0.15f; else zNeg = Mathf.Min(zNeg, -handleZ) - 0.15f;
            float xMin = -xNeg + half, xMax = xPos - half, zMin = -zNeg + half, zMax = zPos - half;
            if (xMin > xMax) xMin = xMax = (xMin + xMax) * 0.5f;
            if (zMin > zMax) zMin = zMax = (zMin + zMax) * 0.5f;
            var middle = new Vector2((xMin + xMax) * 0.5f, (zMin + zMax) * 0.5f);
            float fh = Mathf.Min(half, Mathf.Min(xPos + xNeg, zPos + zNeg) * 0.5f);
            var extents = new Vector3(fh, 0.05f, fh);
            float best = float.MaxValue;
            cartSpot = new Vector3(middle.x, -size.y * 0.5f, middle.y);
            int full = 0;
            var lands = new System.Text.StringBuilder();
            for (int ix = 0; ix < 3; ix++)
                for (int iz = 0; iz < 4; iz++)
                {
                    float lx = Mathf.Lerp(xMin, xMax, ix / 2f), lz = Mathf.Lerp(zMin, zMax, iz / 3f);
                    var top = centre + rotation * new Vector3(lx, size.y * 0.5f + 0.3f, lz);
                    float land = top.y;
                    bool blocked = false;
                    int k = Physics.OverlapBoxNonAlloc(top, extents, inTheWay, rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < k; i++)
                        if (inTheWay[i].attachedRigidbody != body && !OfCart(inTheWay[i], cartBody, cartRoot)) blocked = true;
                    if (blocked) full++;
                    if (!blocked)
                    {
                        int n = Physics.BoxCastNonAlloc(top, extents, Vector3.down, hitsBelow, rotation, size.y + 0.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        float d = float.PositiveInfinity;
                        for (int i = 0; i < n; i++)
                        {
                            var h = hitsBelow[i];
                            if (h.rigidbody == body || h.distance <= 0f) continue;
                            if (OfCart(h.collider, cartBody, cartRoot) && h.point.y > floorY) continue;
                            d = Mathf.Min(d, h.distance);
                        }
                        if (!float.IsInfinity(d)) land = top.y - d; // nothing under it: no floor seen there, not a place
                    }
                    float score = land + 0.08f * (new Vector2(lx, lz) - middle).magnitude;
                    lands.Append(blocked ? " x" : $" {land:0.00}");
                    if (iz == 3) lands.Append(" |");
                    if (score < best)
                    {
                        best = score;
                        cartSpot = new Vector3(lx, -size.y * 0.5f, lz);
                    }
                }
            cartSpotKnown = true;
            Plugin.Log?.LogInfo($"carry: {item.name} goes to ({cartSpot.x:0.00}, {cartSpot.z:0.00}) in the cart, landing {best:0.00} "
                + $"(floor {floorY - 0.1f:0.00}; box {size.x:0.00}x{size.z:0.00}, handle at ({handleAt.x:0.00}, {handleAt.y:0.00}, {handleAt.z:0.00}); {full} of 12 spots full; x {xMin:0.00}..{xMax:0.00}, z {zMin:0.00}..{zMax:0.00}; lands{lands})");
        }

        /// <summary>How far off a cart's colliders the spot she takes a thing from keeps, metres: her body
        /// (0.25), the room her way round a body keeps off it (0.2), and a little.</summary>
        const float OffCart = 0.5f;
        static readonly Collider[] nearSpot = new Collider[24];

        /// <summary>Where she stands to take the thing at <paramref name="at"/>: <paramref name="spot"/> (short of
        /// it on her side), or, when that is in a cart or against one, the nearest spot as far off the thing,
        /// round it, that is not. A thing lying right behind a cart put the end of her way in the cart: a way
        /// round a body does not end in it, and she walked through the cart.</summary>
        Vector3 OffCarts(Vector3 at, Vector3 from, Vector3 spot)
        {
            if (!ByCart(spot)) return spot;
            var toIt = FlatDir(at - from);
            float off = Flat(at - spot);
            if (toIt == Vector3.zero || off < 0.05f) return spot;
            for (int i = 1; i <= 4; i++)
                for (int side = 1; side >= -1; side -= 2)
                {
                    if (i == 4 && side < 0) break; // straight behind it: once
                    var p = at - Quaternion.AngleAxis(side * 45f * i, Vector3.up) * toIt * off;
                    if (!NavPath.Floor(p, 1.2f, out _) || ByCart(p)) continue;
                    Plugin.Log?.LogInfo($"collect: short of {item.name} on her side is in a cart or against one; she takes it from {45 * i} degrees round it");
                    return p;
                }
            Plugin.Log?.LogInfo($"collect: all round {item.name} is in a cart or against one; she takes it from where her way ends");
            return spot;
        }

        /// <summary>A cart's collider within <see cref="OffCart"/> of her standing at <paramref name="p"/>
        /// (her height, from the floor under it).</summary>
        static bool ByCart(Vector3 p)
        {
            float y = NavPath.Floor(p, 1.2f, out var floor) ? floor.y : p.y;
            int n = Physics.OverlapCapsuleNonAlloc(new Vector3(p.x, y + 0.3f + OffCart, p.z), new Vector3(p.x, y + 1.6f - OffCart, p.z),
                OffCart, nearSpot, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var rb = nearSpot[i].attachedRigidbody;
                if (rb == null || rb.isKinematic) continue;
                foreach (var cart in Carts.All())
                    if (Carts.Body(cart) == rb) return true;
            }
            return false;
        }

        static bool OfCart(Collider c, Rigidbody cartBody, Transform cartRoot) =>
            c != null && (cartBody != null && c.attachedRigidbody == cartBody || c.transform.IsChildOf(cartRoot));

        /// <summary>How far its underside (<paramref name="bottom"/>, a height) is above whatever lies under
        /// <paramref name="from"/> (not itself); infinite with nothing within 4 m.</summary>
        float GapBelow(Vector3 from, float bottom)
        {
            int n = Physics.RaycastNonAlloc(from, Vector3.down, hitsBelow, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float gap = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (hitsBelow[i].rigidbody == body) continue;
                gap = Mathf.Min(gap, bottom - hitsBelow[i].point.y);
            }
            return gap;
        }

        /// <summary>How deep the cart's box is, metres.</summary>
        float CartDepth()
        {
            Carts.Box(cart, out _, out _, out var size);
            return size.y;
        }

        /// <summary>It lies in the cart or the extraction zone it goes to.</summary>
        bool InPlace(Vector3 at) => dest == Dest.Cart
            ? Carts.Holds(cart, Valuables.GrabObject(item)) || Valuables.InCart(item)
            : dest == Dest.Extraction && RepoWorld.InZone(point, at);

        void Delivered(FrameContext f, PlayerInfo player)
        {
            int lost = Mathf.RoundToInt(valueAtStart) - Valuables.Value(item);
            if (lost > 0) Plugin.Log?.LogWarning($"Astra carried a valuable and it lost ${lost} on the way (worth ${valueAtStart} when she took it)");
            Progress++;
            failuresInARow = 0;
            skipped.Add(item.GetInstanceID());
            if (!collect)
            {
                Ended = Work.End.done;
                return;
            }
            Next(f, player);
        }

        /// <summary>Collecting: the next known loose valuable near you (or the cart), else the end.</summary>
        void Next(FrameContext f, PlayerInfo player)
        {
            if (Progress >= maxItems)
            {
                Ended = Work.End.done;
                return;
            }
            if (cart == null)
            {
                Ended = Work.End.failed;
                return;
            }
            if (Carts.Fill(cart) >= Carts.Full)
            {
                Ended = Work.End.bag_full;
                return;
            }
            var next = PickNext(f.Her.Position, player.Feet);
            if (next == null)
            {
                // Nothing brought, and what there was she could not bring: that is a failure, not an
                // empty room (the AI would otherwise say there was nothing to collect).
                Ended = Progress == 0 && skipped.Count > 0 && failuresInARow > 0 ? Work.End.failed : Work.End.nothing_left;
                return;
            }
            Plugin.Log?.LogInfo($"collect: next {next.name} (${Valuables.Value(next)}, {Flat(Valuables.Centre(next) - f.Her.Position):0.0} m; {Valuables.HowKnown(next)})");
            Begin(next);
        }

        Component PickNext(Vector3 her, Vector3 playerFeet)
        {
            var around = aroundCart ? cart.transform.position : playerFeet;
            foreach (var v in Valuables.LooseNear(around, CollectRange))
            {
                if (skipped.Contains(v.GetInstanceID())) continue;
                if (!Liftable(v) || !Fits(v, cart))
                {
                    if (passedOver.Add(v.GetInstanceID()))
                    {
                        Carts.Box(cart, out _, out _, out var box);
                        Plugin.Log?.LogInfo($"collect: passed over {v.name}: {Valuables.Mass(v):0.0} kg of {MaxMassPerStrength * RepoPlayer.GrabStrength:0.0} she lifts, size {Valuables.BoundsOf(v).size} against the cart's box {box}");
                    }
                    continue;
                }
                return v;
            }
            return null;
        }

        /// <summary>This item could not be brought: collecting goes on with another (up to
        /// <see cref="FailuresInARow"/>), one item ends failed.</summary>
        readonly Collider[] touching = new Collider[12];

        /// <summary>What lies within 5 cm of what she carries (not itself): what it hit, when it loses value.</summary>
        string Touching()
        {
            if (item == null) return "-";
            var b = Valuables.BoundsOf(item);
            int n = Physics.OverlapBoxNonAlloc(b.center, b.extents + Vector3.one * 0.05f, touching, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var names = new System.Collections.Generic.List<string>();
            for (int i = 0; i < n; i++)
                if (touching[i].attachedRigidbody != body) names.Add(touching[i].name);
            return names.Count == 0 ? "nothing" : string.Join(", ", names);
        }

        /// <summary>She stands where she is, on the level's mesh floor (never on a thing the physics moves),
        /// facing <paramref name="at"/>.</summary>
        static void Stand(FrameContext f, Her her, Vector3 at)
        {
            var p = her.Position;
            if (NavPath.Floor(p, 1.5f, out var floor)) p.y = floor.y;
            Walker.Place(f, p, FlatDir(at - p), 6f);
        }

        /// <summary>Gives up on what she holds: set down first when it is up in the air (<see cref="Phase.PutBack"/>).</summary>
        void GiveUp(string why)
        {
            if (phase != Phase.PutBack && carry.Body != null && item != null)
            {
                var b = Valuables.BoundsOf(item);
                if (GapBelow(b.center, b.min.y) > 0.04f)
                {
                    Plugin.Log?.LogInfo($"carry: setting {item.name} down before giving up: {why}");
                    putBackWhy = why;
                    Go(Phase.PutBack);
                    return;
                }
            }
            ItemFailed(why);
        }

        /// <summary>The way out from under whatever is over a thing at <paramref name="com"/>: of eight
        /// directions (the first <paramref name="toHer"/>), the one where nothing is over it soonest, with
        /// nothing in the way to there (a wall, a shelving unit's side).</summary>
        static Vector3 OutWay(Vector3 com, Vector3 toHer, float upTo)
        {
            var best = toHer;
            float bestScore = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                var dir = Quaternion.Euler(0, i * 45f, 0) * toHer;
                for (float d = 0.3f; d <= 1.5f; d += 0.3f)
                {
                    if (Physics.Raycast(com + Vector3.up * 0.05f, dir, d, SightMask, QueryTriggerInteraction.Ignore)) break;
                    if (Physics.Raycast(com + dir * d, Vector3.up, upTo, SightMask, QueryTriggerInteraction.Ignore)) continue;
                    float score = d + (i == 0 ? 0f : 0.15f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = dir;
                    }
                    break;
                }
            }
            return best;
        }

        void ItemFailed(string why, bool skipOnly = false)
        {
            Plugin.Log?.LogInfo($"carry: gave up on {(item != null ? item.name : "it")}: {why}");
            carry.Release();
            if (item != null) skipped.Add(item.GetInstanceID());
            if (!collect)
            {
                Ended = skipOnly ? Work.End.stopped : Work.End.failed;
                return;
            }
            if (!skipOnly && ++failuresInARow >= FailuresInARow)
            {
                Ended = Work.End.failed;
                return;
            }
            item = null;
            body = null;
        }

        public override void Fixed(float dt)
        {
            if (!carry.Holding) return;
            if (!carry.Step(dt)) carry.Release();
        }

        public override void Let() => carry.Release();

        /// <summary>What she holds is set down where she stands, as gently as ever; what is all but delivered is
        /// delivered.</summary>
        public override bool Rest(FrameContext f, PlayerInfo player)
        {
            if (item == null || body == null || phase == Phase.WaitRelease || phase == Phase.ToItem) return true;
            if ((phase == Phase.Lift || phase == Phase.Haul) && !Valuables.Broken(item) && !Valuables.Grabbed(item))
            {
                resting = true;
                Go(Phase.PutBack);
            }
            Step(f, player);
            return false;
        }

        /// <summary>To the same thing again, from where it and she are now; one you took meanwhile is yours.</summary>
        public override void Resume()
        {
            if (item == null || body == null) return;
            bool yours = collect && Valuables.Grabbed(item);
            if (!Valuables.Grabbed(item) && InPlace(Valuables.Centre(item)))
            {
                ItemFailed("you put it there yourself", skipOnly: true);
                return;
            }
            Begin(item);
            back = true;
            if (yours) phase = Phase.ToItem;
        }
    }
}
