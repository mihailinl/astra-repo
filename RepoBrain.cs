using Astra.Repo.Shared;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// How she goes through a R.E.P.O. level with you. Every ordinary frame is the foundation's follower;
    /// this brain adds what her AI asks through Astra Link (<see cref="Orders"/>: wait, come, look) and her
    /// work for you (<see cref="Work"/>: while she pushes a cart or carries loot, that is all she does).
    /// Every frame she also looks around (<see cref="Valuables.Look"/>): loot in her sight is loot she knows.
    /// </summary>
    sealed class RepoBrain : IBrain
    {
        /// <summary>Walking up to you, she stops this close, metres.</summary>
        const float ArriveDistance = 1.6f;
        /// <summary>Her pace walking up to you, metres a second.</summary>
        const float WalkSpeed = 3f;

        readonly Orders orders;
        readonly Work work;
        readonly float heightShare;
        readonly Walker way = new Walker();
        readonly System.Collections.Generic.List<Vector3> corners = new System.Collections.Generic.List<Vector3>();
        float nextWay;
        /// <summary>Farther than this from you she walks the level's paths to you, metres: nearer, the stock follower,
        /// which brings her to you at once when she is stuck (live check 2026-12-11: stuck behind the cart, she
        /// appeared beside him).</summary>
        const float CatchUpAt = 3.5f;
        bool catchingUp, straight = true;
        float nextStraight;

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
            Decide(f);
            f.Params.Set("pushing_cart", work.PushingCart).Set("carrying", work.Carrying);
            var her = f.Her;
            if (her.Placed && f.Player is PlayerInfo walker && RepoWorld.InLevel && RepoWorld.Alone)
                Doors.Push(was, her.Position - was, f.DeltaTime, walker.Height * heightShare);
            orders.HerPlaced = her.Placed;
            orders.HerPosition = her.Position;
            if (f.Player is PlayerInfo p && p.Height > 0) orders.HerHeight = p.Height * heightShare;
            if (her.Placed && RepoWorld.InLevel) Valuables.Look(orders.HerEyes);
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
            if (work.Active)
            {
                work.Step(f, player);
                return;
            }
            if (orders.Looking)
            {
                f.Hold(orders.LookAt.Value);
                return;
            }
            if (orders.Current == Orders.Mode.Stay)
            {
                f.Hold(player.Feet);
                return;
            }
            if (orders.Current == Orders.Mode.Come)
            {
                if (orders.ComeExpired || WalkUp(f, player)) orders.Arrived();
                return;
            }
            // Far from you (after a job, left by a cart): along the level's paths, as for "come". The
            // stock follower goes straight at you and stops at whatever stands between (live check
            // 2026-12-11: she stayed by the cart after "stop", then walked into a chair).
            // Also when the way to you is not straight (a door, a corner): the follower walked into the
            // door's frame and the bumps along the walls until it brought her to you at once (live check
            // 2026-12-11, the new gait: stuck at nearly every door, pressed into the doorway). Back to the
            // follower once she is near and the way is straight again.
            // Where she stands by you: by your feet, or when you are up on a table or crates, the floor by
            // you that you see (she once waited in the next room until he got down, live check 2026-12-11).
            var to = Job.StandFor(player.Feet);
            float apart = new Vector3(her.Position.x - to.x, 0, her.Position.z - to.z).magnitude;
            if (Time.time >= nextStraight)
            {
                nextStraight = Time.time + 0.2f;
                straight = NavPath.Straight(her.Position, to, 1.5f);
            }
            if (catchingUp && apart < CatchUpAt - 1f && straight) catchingUp = false;
            if (catchingUp || apart > CatchUpAt || (!straight && apart > ArriveDistance))
            {
                catchingUp = !WalkUp(f, player);
                return;
            }
            f.Default.Step(f);
        }

        /// <summary>One frame of walking up to you along the level's paths; true once she is beside you.</summary>
        bool WalkUp(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            var to = Job.StandFor(player.Feet);
            if (new Vector3(her.Position.x - to.x, 0, her.Position.z - to.z).magnitude < ArriveDistance)
            {
                way.Clear();
                f.Hold(player.Feet);
                return true;
            }
            if (!way.HasPath || way.Done || Time.time >= nextWay)
            {
                nextWay = Time.time + 0.75f;
                var o = NavPath.Options.Default;
                o.MaxLength = 120f;
                if (NavPath.Find(her.Position, to, corners, o)) way.Set(corners);
                else
                {
                    // No path (off the mesh): the follower brings her.
                    f.Default.Step(f);
                    return false;
                }
            }
            way.Step(f, WalkSpeed);
            return false;
        }
    }
}
