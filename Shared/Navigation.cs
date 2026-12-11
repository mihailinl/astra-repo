// SPDX-License-Identifier: MIT
// Shared with other game integrations, a candidate for the Astra SDK. astra-repo is its only author:
// others copy it and send changes here. No game types here,
// only UnityEngine and the Astra SDK, and every limit is a parameter.
using System.Collections.Generic;
using Astra.Sdk;
using UnityEngine;
using UnityEngine.AI;

namespace Astra.Repo.Shared
{
    /// <summary>
    /// A way across a game's own baked navigation mesh (Unity's <see cref="NavMesh"/>: the one its creatures
    /// walk), for a companion who is not a body in the game's physics: the path is what keeps her out of
    /// walls. Read-only: asking for a path changes nothing in the game.
    /// </summary>
    public static class NavPath
    {
        public struct Options
        {
            /// <summary>How far from a point the mesh may be and still count as the point, metres.</summary>
            public float Snap;
            /// <summary>The longest path accepted, metres (0: any).</summary>
            public float MaxLength;
            /// <summary>When the start is off the mesh (beside a ledge, on a crate), rings this far around and
            /// below it are tried for a start, metres; null: none.</summary>
            public float[] StartRings;
            /// <summary>How many points on each ring.</summary>
            public int Directions;
            /// <summary>Which of the mesh's areas the path may cross (Unity's area bits); 0: all of them.</summary>
            public int AreaMask;
            /// <summary>How far from the mesh's edges the path keeps, metres (0: as close as the mesh allows).
            /// For something wider than the creatures the mesh was baked for (a pushed cart): its sides stay
            /// off walls and door frames. Where the way is narrower, the path keeps to its middle.</summary>
            public float Clearance;
            /// <summary>When the mesh holds no whole way, a part of one is taken if it ends within this many metres
            /// of the goal and the goal is in sight from there (<see cref="PartialSight"/>): the goal is then its
            /// last point, straight on from where the part ends. For a mesh that stops at door thresholds. 0: whole
            /// ways only.</summary>
            public float Partial;
            /// <summary>The layers that hide the goal from a part's end (<see cref="Partial"/>), a level's static
            /// geometry; 0: the part is taken without looking.</summary>
            public int PartialSight;

            public static Options Default => new Options { Snap = 1.5f, MaxLength = 0, StartRings = new[] { 1.5f, 3f }, Directions = 8, AreaMask = NavMesh.AllAreas };
        }

        static readonly NavMeshPath scratch = new NavMeshPath();
        static readonly List<Vector3> dense = new List<Vector3>();

        /// <summary>
        /// <see cref="Options.Clearance"/>: the path cut into steps of at most a metre, and every point between
        /// its ends moved away from the nearest edge of the mesh until it is <paramref name="clearance"/> from
        /// it, as long as the move stays on the mesh, gets farther from the edges and keeps the point before
        /// it in a straight line on the mesh. A point that cannot move stays where the mesh put it.
        /// </summary>
        static void KeepClear(List<Vector3> path, float clearance, NavMeshQueryFilter filter)
        {
            if (clearance <= 0f || path.Count < 2) return;
            dense.Clear();
            dense.Add(path[0]);
            for (int i = 1; i < path.Count; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b)));
                for (int k = 1; k <= steps; k++) dense.Add(Vector3.Lerp(a, b, k / (float)steps));
            }
            for (int i = 1; i < dense.Count - 1; i++)
            {
                var p = dense[i];
                for (int tries = 0; tries < 3; tries++)
                {
                    if (!NavMesh.FindClosestEdge(p, out var edge, filter) || edge.distance >= clearance) break;
                    var away = p - edge.position;
                    away.y = 0;
                    if (away.sqrMagnitude < 1e-4f) away = new Vector3(edge.normal.x, 0, edge.normal.z);
                    if (away.sqrMagnitude < 1e-4f) break;
                    var moved = p + away.normalized * (clearance - edge.distance);
                    if (!NavMesh.SamplePosition(moved, out var on, 0.3f, filter)) break;
                    if (!NavMesh.FindClosestEdge(on.position, out var after, filter) || after.distance <= edge.distance + 0.02f) break;
                    if (NavMesh.Raycast(dense[i - 1], on.position, out _, filter)) break;
                    p = on.position;
                }
                dense[i] = p;
            }
            path.Clear();
            path.AddRange(dense);
        }
        /// <summary>The agent type whose mesh answered last (a game may bake for several; the first that
        /// answers is tried first next time). Null before any: an agent type's id may be any int, negative
        /// ones included (R.E.P.O.'s cart-wide one is), so no id can stand for "none".</summary>
        static int? lastAgent;

        /// <summary>
        /// A whole path on the mesh from <paramref name="from"/> to the walkable spot nearest
        /// <paramref name="to"/>, into <paramref name="corners"/> (the first is <paramref name="from"/> itself).
        /// False when there is none: no mesh here, the two are not connected, or it is longer than allowed.
        /// </summary>
        public static bool Find(Vector3 from, Vector3 to, List<Vector3> corners, Options o)
        {
            corners.Clear();
            int count = NavMesh.GetSettingsCount();
            if (count == 0) return false;
            if (lastAgent is int last && Try(last, from, to, corners, o)) return true;
            for (int i = 0; i < count; i++)
            {
                int agent = NavMesh.GetSettingsByIndex(i).agentTypeID;
                if (agent == lastAgent) continue;
                if (!Try(agent, from, to, corners, o)) continue;
                lastAgent = agent;
                return true;
            }
            corners.Clear();
            return false;
        }

        static bool Try(int agent, Vector3 from, Vector3 to, List<Vector3> corners, Options o)
        {
            var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = o.AreaMask == 0 ? NavMesh.AllAreas : o.AreaMask };
            if (!NavMesh.SamplePosition(to, out var end, Mathf.Max(0.1f, o.Snap), filter)) return false;
            if (NavMesh.SamplePosition(from, out var start, Mathf.Max(0.1f, o.Snap), filter) && Ask(start.position, end.position, filter, corners, o))
            {
                corners.Insert(0, from);
                KeepClear(corners, o.Clearance, filter);
                return true;
            }
            if (o.StartRings == null) return false;
            int dirs = Mathf.Max(1, o.Directions);
            foreach (float r in o.StartRings)
                for (int i = 0; i < dirs; i++)
                {
                    float a = i * (2f * Mathf.PI / dirs);
                    var p = from + new Vector3(Mathf.Cos(a) * r, -r, Mathf.Sin(a) * r);
                    if (!NavMesh.SamplePosition(p, out var s, r, filter)) continue;
                    if (!Ask(s.position, end.position, filter, corners, o)) continue;
                    corners.Insert(0, from);
                    KeepClear(corners, o.Clearance, filter);
                    return true;
                }
            return false;
        }

        static bool Ask(Vector3 a, Vector3 b, NavMeshQueryFilter filter, List<Vector3> corners, Options o)
        {
            corners.Clear();
            if (!NavMesh.CalculatePath(a, b, filter, scratch) || scratch.status == NavMeshPathStatus.PathInvalid) return false;
            corners.AddRange(scratch.corners);
            if (corners.Count == 0) return false;
            if (scratch.status != NavMeshPathStatus.PathComplete)
            {
                // A part: taken only when it ends near the goal, the goal in sight (Options.Partial).
                var end = corners[corners.Count - 1];
                if (o.Partial <= 0f || Vector3.Distance(end, b) > o.Partial) return false;
                if (o.PartialSight != 0 && Physics.Linecast(end + Vector3.up * 0.5f, b + Vector3.up * 0.5f, o.PartialSight, QueryTriggerInteraction.Ignore))
                    return false;
                corners.Add(b);
            }
            return o.MaxLength <= 0 || Length(corners) <= o.MaxLength;
        }

        /// <summary>
        /// Why <see cref="Find"/> found nothing, for a log: for every agent type the mesh was baked for, whether
        /// the start and the goal are on it and how far they were moved to it, and what a path between them is.
        /// </summary>
        public static string Explain(Vector3 from, Vector3 to, Options o)
        {
            var sb = new System.Text.StringBuilder();
            int count = NavMesh.GetSettingsCount();
            if (count == 0) return "no mesh";
            for (int i = 0; i < count; i++)
            {
                var settings = NavMesh.GetSettingsByIndex(i);
                var filter = new NavMeshQueryFilter { agentTypeID = settings.agentTypeID, areaMask = o.AreaMask == 0 ? NavMesh.AllAreas : o.AreaMask };
                sb.Append(i > 0 ? "; " : "").Append("agent ").Append(settings.agentTypeID).Append(" r").Append(settings.agentRadius.ToString("0.00"));
                bool s = NavMesh.SamplePosition(from, out var start, Mathf.Max(0.1f, o.Snap), filter);
                bool e = NavMesh.SamplePosition(to, out var end, Mathf.Max(0.1f, o.Snap), filter);
                sb.Append(s ? $" start +{Vector3.Distance(from, start.position):0.0}" : " start off").Append(e ? $" goal +{Vector3.Distance(to, end.position):0.0}" : " goal off");
                // Off the mesh: how far the mesh is, and whether above or below (stairs, a table, a ledge).
                if (!s && NavMesh.SamplePosition(from, out var nearS, 10f, filter))
                    sb.Append($" (mesh {Vector3.Distance(from, nearS.position):0.0} m, dy {nearS.position.y - from.y:0.0})");
                if (!e && NavMesh.SamplePosition(to, out var nearE, 10f, filter))
                    sb.Append($" (goal's mesh {Vector3.Distance(to, nearE.position):0.0} m, dy {nearE.position.y - to.y:0.0})");
                if (!s || !e) continue;
                if (!NavMesh.CalculatePath(start.position, end.position, filter, scratch)) { sb.Append(" no path"); continue; }
                sb.Append(' ').Append(scratch.status);
                var c = scratch.corners;
                if (c.Length > 0) sb.Append($", ends {Vector3.Distance(c[c.Length - 1], end.position):0.0} m short");
            }
            return sb.ToString();
        }

        /// <summary>The length of a path, metres.</summary>
        public static float Length(List<Vector3> corners)
        {
            float l = 0;
            for (int i = 1; i < corners.Count; i++) l += Vector3.Distance(corners[i - 1], corners[i]);
            return l;
        }

        /// <summary>The mesh's floor nearest <paramref name="p"/> within <paramref name="radius"/>, on the mesh
        /// of the agent type that answered last (else of any): for a body that rides on it, as a cart does.</summary>
        public static bool Floor(Vector3 p, float radius, out Vector3 onMesh)
        {
            onMesh = p;
            if (lastAgent is int last && NavMesh.SamplePosition(p, out var hit, radius, new NavMeshQueryFilter { agentTypeID = last, areaMask = NavMesh.AllAreas }))
            {
                onMesh = hit.position;
                return true;
            }
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
            {
                var filter = new NavMeshQueryFilter { agentTypeID = NavMesh.GetSettingsByIndex(i).agentTypeID, areaMask = NavMesh.AllAreas };
                if (NavMesh.SamplePosition(p, out hit, radius, filter))
                {
                    onMesh = hit.position;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Whether one can walk straight from <paramref name="from"/> to <paramref name="to"/> on the mesh (of the
        /// agent type that answered last, else of any): both within <paramref name="snap"/> of it, and the line
        /// between crosses no edge (a wall, a door's frame, a corner). A body that goes straight at a point
        /// through physics gets stuck where this is false.
        /// </summary>
        public static bool Straight(Vector3 from, Vector3 to, float snap)
        {
            if (lastAgent is int last && Straight(last, from, to, snap, out bool clear)) return clear;
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
                if (Straight(NavMesh.GetSettingsByIndex(i).agentTypeID, from, to, snap, out clear)) return clear;
            return true; // no mesh here: nothing to say against it
        }

        static bool Straight(int agent, Vector3 from, Vector3 to, float snap, out bool clear)
        {
            clear = true;
            var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(from, out var a, snap, filter) || !NavMesh.SamplePosition(to, out var b, snap, filter)) return false;
            clear = !NavMesh.Raycast(a.position, b.position, out _, filter);
            return true;
        }

        /// <summary>The walkable spot of the mesh nearest <paramref name="p"/> within <paramref name="radius"/>, on
        /// the areas of <paramref name="areaMask"/> (all by default).</summary>
        public static bool Snap(Vector3 p, float radius, out Vector3 onMesh, int areaMask = NavMesh.AllAreas)
        {
            onMesh = p;
            if (NavMesh.SamplePosition(p, out var hit, radius, areaMask))
            {
                onMesh = hit.position;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Walks one point (a companion's feet, or anything that should follow a path at a pace) along a path of
    /// corners from <see cref="NavPath.Find"/>. Holds where it is on the path between frames.
    /// </summary>
    public sealed class Walker
    {
        readonly List<Vector3> path = new List<Vector3>();
        int corner;

        /// <summary>The corners being walked (read-only use).</summary>
        public IReadOnlyList<Vector3> Path => path;

        public bool HasPath => path.Count > 0;

        /// <summary>The last corner was reached.</summary>
        public bool Done => corner >= path.Count;

        public Vector3 End => path.Count > 0 ? path[path.Count - 1] : Vector3.zero;

        public void Set(List<Vector3> corners)
        {
            path.Clear();
            path.AddRange(corners);
            corner = path.Count > 1 ? 1 : path.Count;
        }

        public void Clear()
        {
            path.Clear();
            corner = 0;
        }

        /// <summary>What is left of the path from <paramref name="at"/>, metres.</summary>
        public float Remaining(Vector3 at)
        {
            if (Done) return 0;
            float l = Flat(path[corner] - at);
            for (int i = corner + 1; i < path.Count; i++) l += Vector3.Distance(path[i - 1], path[i]);
            return l;
        }

        /// <summary>
        /// <paramref name="from"/> moved <paramref name="distance"/> metres along the path (corners passed on
        /// the way are spent), its height following the path; <paramref name="dir"/> is the way it went.
        /// </summary>
        public Vector3 Advance(Vector3 from, float distance, out Vector3 dir)
        {
            var p = from;
            dir = Vector3.zero;
            float left = distance;
            while (left > 0 && corner < path.Count)
            {
                var c = path[corner];
                var flat = new Vector3(c.x - p.x, 0, c.z - p.z);
                float d = flat.magnitude;
                if (d <= left)
                {
                    p = c;
                    left -= d;
                    corner++;
                    if (d > 0.001f) dir = flat / d;
                }
                else
                {
                    dir = flat / d;
                    p += dir * left;
                    p.y = Mathf.Lerp(p.y, c.y, left / d);
                    left = 0;
                }
            }
            return p;
        }

        /// <summary>
        /// For something the path does not move itself (a body pushed by forces): the corners
        /// <paramref name="at"/> came within <paramref name="reach"/> metres of are spent, and the next one
        /// is where to head (the end once all are spent).
        /// </summary>
        public Vector3 Aim(Vector3 at, float reach)
        {
            while (corner < path.Count - 1 && Flat(path[corner] - at) < reach) corner++;
            if (corner == path.Count - 1 && Flat(path[corner] - at) < reach) corner = path.Count;
            return path.Count == 0 ? at : path[Mathf.Min(corner, path.Count - 1)];
        }

        /// <summary>The point <paramref name="ahead"/> metres along the path from <paramref name="at"/>,
        /// without spending any corner (where to aim something that follows the walker).</summary>
        public Vector3 Peek(Vector3 at, float ahead)
        {
            int saved = corner;
            var p = Advance(at, ahead, out _);
            corner = saved;
            return p;
        }

        /// <summary>
        /// One frame of the companion walking the path at <paramref name="pace"/> metres a second: her feet on
        /// the ground below the path (<see cref="FrameContext.GroundBelow"/>), turned her way at
        /// <paramref name="turnRate"/> radians a second. True once she is at its end.
        /// </summary>
        public bool Step(FrameContext f, float pace, float turnRate = 6f)
        {
            var her = f.Her;
            var p = Advance(her.Position, pace * f.DeltaTime, out var dir);
            Place(f, p, dir, turnRate);
            return Done;
        }

        /// <summary>Put her at <paramref name="p"/> (on the ground under it), turned toward
        /// <paramref name="dir"/>.</summary>
        /// <summary>The highest step up she takes in one frame, metres.</summary>
        public const float MaxStepUp = 0.5f;

        public static void Place(FrameContext f, Vector3 p, Vector3 dir, float turnRate = 6f)
        {
            var her = f.Her;
            // A step up at most (stairs, a threshold), and down as far as it falls. From 1.2 m over her feet,
            // every frame, she climbed a shelving unit board by board to its top, 8 m up (live check
            // 2026-12-11, R.E.P.O.).
            // Never on a thing that moves (a body the physics moves): what she lifted from under her feet
            // lifted her with it (live check 2026-12-11). There, the level's mesh floor, if any.
            if (f.GroundBelow(p + Vector3.up * MaxStepUp, MaxStepUp + 2f, out var hit))
            {
                if (hit.rigidbody == null || hit.rigidbody.isKinematic) p = hit.point;
                else if (NavPath.Floor(p, 1.5f, out var floor)) p = floor;
            }
            her.Position = p;
            her.Airborne = false;
            dir.y = 0;
            if (dir.sqrMagnitude > 0.0001f) her.Facing = Vector3.RotateTowards(her.Facing, dir.normalized, turnRate * f.DeltaTime, 0f);
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;
    }
}
