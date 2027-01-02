using Astra.Repo.Shared;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// How she goes through a R.E.P.O. level with you. Every ordinary frame is the foundation's follower;
    /// this brain adds what her AI asks through Astra Link (<see cref="Orders"/>: wait, come, look) and her
    /// work for you (<see cref="Work"/>: while she pushes a cart or carries loot, that is all she does).
    /// While a monster alarms her (<see cref="FrameContext.Alarm"/>) her work waits and she keeps by you.
    /// Every frame she also looks around (<see cref="Valuables.Look"/>): loot in her sight is loot she knows.
    /// </summary>
    sealed class RepoBrain : IBrain
    {
        /// <summary>Walking up to you, she is there this much farther off than where her walk stops, metres...</summary>
        const float ArriveSlack = 0.2f;
        // ...which is short of your feet by her personal space and a little (TruckLaw.StopAt), along the way, so
        // she is all but stopped when she gets that close: aimed at your feet, she was still walking at 1.6 m/s
        // there and stopped dead; ended 1.4 short, inside her personal space, she was halted at its edge still
        // walking.
        /// <summary>Her pace walking up to you when told to come, metres a second (walking back to you on her
        /// own, <see cref="CatchUpLaw"/>).</summary>
        const float WalkSpeed = 3f;
        /// <summary>Your pace as she paces you: eased over this long, seconds (the follower's).</summary>
        const float PaceTau = 0.35f;
        Vector3 lastFeet;
        bool haveFeet;
        float yourPace;

        readonly Orders orders;
        readonly Work work;
        readonly float heightShare;
        readonly Walker way = new Walker();
        readonly Truck truck = new Truck();
        readonly System.Collections.Generic.List<Vector3> corners = new System.Collections.Generic.List<Vector3>();
        float nextWay;
        /// <summary>Walking back to you herself, within this of you, metres, she hands over to the stock
        /// follower, which brings her the rest of the way.</summary>
        const float CatchUpAt = 3.5f;
        /// <summary>Farther than this (or 0.6 of the follower's teleport distance) she walks back herself.</summary>
        const float FarAt = 8f;
        bool catchingUp;
        /// <summary>Her height at size 1 by your last known height, metres: crouched or crawling, yours is not told,
        /// and her size does not change with it.</summary>
        float plainHeight;

        public RepoBrain(Orders orders, Work work, float heightShare)
        {
            this.orders = orders;
            this.work = work;
            this.heightShare = heightShare;
        }

        public void Step(FrameContext f)
        {
            orders.Check(RepoPlayer.Local);
            var was = f.Her.Position;
            Pace(f);
            if (f.Player is PlayerInfo p && p.Height > 0) plainHeight = p.Height * heightShare;
            Decide(f);
            f.Params.Set("pushing_cart", work.PushingCart).Set("carrying", work.Carrying);
            var her = f.Her;
            if (her.Placed && f.Player != null && RepoWorld.InLevel && RepoWorld.Alone)
                Doors.Push(was, her.Position - was, f.DeltaTime, f.HerHeight);
            orders.HerPlaced = her.Placed;
            orders.HerPosition = her.Position;
            if (f.HerHeight > 0) orders.HerHeight = f.HerHeight;
            if (her.Placed && RepoWorld.InLevel) Valuables.Look(orders.HerEyes);
        }

        /// <summary>Your pace this frame, eased as the follower eases it; a jump of yours (a teleport, a
        /// respawn) is no pace.</summary>
        void Pace(FrameContext f)
        {
            if (!(f.Player is PlayerInfo p))
            {
                haveFeet = false;
                yourPace = 0;
                return;
            }
            float dt = f.DeltaTime;
            if (haveFeet && dt > 0)
            {
                var d = p.Feet - lastFeet;
                d.y = 0;
                float v = d.magnitude / dt;
                if (v < 15f) yourPace += (v - yourPace) * (1 - Mathf.Exp(-dt / PaceTau));
            }
            lastFeet = p.Feet;
            haveFeet = true;
        }

        void Decide(FrameContext f)
        {
            var her = f.Her;
            if (f.Player == null || !her.Placed)
            {
                // No player (dead, a loading screen): her work stops here (RepoLink says so too, when
                // Link is on); she waits under gravity or the follower places her.
                if (work.Active && f.Player == null) work.Stop(tell: true);
                f.Default.Step(f);
                return;
            }
            var player = f.Player.Value;
            // Her puff into the truck, once begun, ends whatever else she was asked.
            if (truck.Puffing(f, player)) return;
            if (work.Active && work.Step(f, player)) return;
            // Told to look or to stay while walking: she stops in her stride, as a person does (Halt).
            if (orders.Looking)
            {
                f.Halt(orders.LookAt.Value);
                return;
            }
            if (orders.Current == Orders.Mode.Stay)
            {
                f.Halt(player.Feet);
                return;
            }
            // You in the truck, or she on her way out of it: no way on the level's mesh leads in or out (Truck).
            // Called while you wait in it, she comes by the truck's own way.
            if (orders.Current == Orders.Mode.Come) truck.Called();
            if (truck.Step(f, player, out bool beside))
            {
                catchingUp = false;
                way.Clear();
                if (orders.Current == Orders.Mode.Come && (beside || orders.ComeExpired)) orders.Arrived();
                return;
            }
            // A monster near: by you, turned to it, until it is gone (on her way to you, the ordinary way below).
            if (f.Wary())
            {
                catchingUp = false;
                way.Clear();
                if (orders.Current == Orders.Mode.Come && orders.ComeExpired) orders.Arrived();
                return;
            }
            if (orders.Current == Orders.Mode.Come)
            {
                if (orders.ComeExpired || WalkUp(f, player, _ => WalkSpeed)) orders.Arrived();
                return;
            }
            // Far from you (after a job, left by a cart): she walks back along the level's paths, rather
            // than be put near you in her puff. Nearer, the foundation's follower
            // brings her, round walls and through doors on the path hint (Plugin: UsePathHint; before
            // foundation 0.11.0, this brain walked the paths itself whenever the way was not straight).
            // Where she stands by you: by your feet, or when you are up on a table or crates, the floor by
            // you that you see (she once waited in the next room until you got down).
            var to = Job.StandFor(player.Feet);
            float apart = new Vector3(her.Position.x - to.x, 0, her.Position.z - to.z).magnitude;
            float farAt = Mathf.Min(FarAt, f.Follow.TeleportDistance * 0.6f);
            if (catchingUp && apart < CatchUpAt) catchingUp = false;
            if (catchingUp || apart > farAt)
            {
                float metre = CatchUpLaw.Metre(f.HerHeight, plainHeight), stopAt = TruckLaw.StopAt(f.Follow.KeepDistance);
                catchingUp = !WalkUp(f, player, left => CatchUpLaw.Pace(yourPace, apart, stopAt, metre, left));
                return;
            }
            f.Default.Step(f);
        }

        /// <summary>One frame of walking up to you along the level's paths at <paramref name="pace"/> (of the
        /// metres left of her way; her gait runs her no faster than her run); true once she is beside you.</summary>
        bool WalkUp(FrameContext f, PlayerInfo player, System.Func<float, float> pace)
        {
            var her = f.Her;
            var to = Job.StandFor(player.Feet);
            float stopAt = TruckLaw.StopAt(f.Follow.KeepDistance);
            if (new Vector3(her.Position.x - to.x, 0, her.Position.z - to.z).magnitude < stopAt + ArriveSlack)
            {
                way.Clear();
                f.Halt(player.Feet);
                return true;
            }
            if (!way.HasPath || way.Done || Time.time >= nextWay)
            {
                nextWay = Time.time + 0.75f;
                var o = NavPath.Options.Default;
                o.MaxLength = 120f;
                if (NavPath.Find(her.Position, to, corners, o))
                {
                    way.Set(corners, stopAt);
                    // Her way shorter than where she stops short of its end (its end snapped onto the mesh near
                    // her, you off it): she is there already. Done at once, it stopped her dead and asked again
                    // every frame until the order ran out, 10 s.
                    if (way.Done)
                    {
                        way.Clear();
                        f.Halt(player.Feet);
                        return true;
                    }
                }
                else
                {
                    // No path (off the mesh): the follower brings her.
                    f.Default.Step(f);
                    return false;
                }
            }
            way.Step(f, pace(way.Remaining(her.Position)));
            return false;
        }
    }
}
