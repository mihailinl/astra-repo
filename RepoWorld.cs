using System.Collections;
using System.Collections.Generic;
using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// The run R.E.P.O. is in, as Astra needs it: where the player is (a level, the shop, the truck between
    /// levels), whether they play alone in a game they host, and the round's haul and extraction points.
    /// Read-only, by NAME (<see cref="Repo"/>).
    /// </summary>
    static class RepoWorld
    {
        static readonly GameType SemiFuncT = GameType.Find("SemiFunc");
        static readonly StaticCall<bool> IsMultiplayerF = new StaticCall<bool>(SemiFuncT, "IsMultiplayer");
        static readonly StaticCall<bool> IsMasterOrSoloF = new StaticCall<bool>(SemiFuncT, "IsMasterClientOrSingleplayer");
        static readonly StaticCall<bool> RunIsLevelF = new StaticCall<bool>(SemiFuncT, "RunIsLevel");
        static readonly StaticCall<bool> RunIsShopF = new StaticCall<bool>(SemiFuncT, "RunIsShop");
        static readonly StaticCall<bool> RunIsLobbyF = new StaticCall<bool>(SemiFuncT, "RunIsLobby");
        static readonly StaticCall<bool> LevelGenDoneF = new StaticCall<bool>(SemiFuncT, "LevelGenDone");

        static readonly GameType GameDirectorT = GameType.Find("GameDirector");
        static readonly Member<object> PlayerList = GameDirectorT.Member<object>("PlayerList");

        static readonly GameType RoundDirectorT = GameType.Find("RoundDirector");
        static readonly Member<int> HaulGoal = RoundDirectorT.Member<int>("haulGoal");
        static readonly Member<int> CurrentHaul = RoundDirectorT.Member<int>("currentHaul");
        static readonly Member<int> ExtractionPoints = RoundDirectorT.Member<int>("extractionPoints");
        static readonly Member<int> ExtractionPointsCompleted = RoundDirectorT.Member<int>("extractionPointsCompleted");
        static readonly Member<bool> AllCompleted = RoundDirectorT.Member<bool>("allExtractionPointsCompleted");
        static readonly Member<object> ExtractionPointCurrent = RoundDirectorT.Member<object>("extractionPointCurrent");
        static readonly Member<object> ExtractionPointList = RoundDirectorT.Member<object>("extractionPointList");
        static readonly Member<object> PhysGrabObjects = RoundDirectorT.Member<object>("physGrabObjects");
        static readonly Member<object> DollarHaulList = RoundDirectorT.Member<object>("dollarHaulList");

        static readonly GameType ExtractionPointT = GameType.Find("ExtractionPoint");
        static readonly Member<object> PointState = ExtractionPointT.Member<object>("currentState");
        static readonly Member<int> PointHaulGoal = ExtractionPointT.Member<int>("haulGoal");
        static readonly Member<int> PointHaulCurrent = ExtractionPointT.Member<int>("haulCurrent");
        static readonly Member<bool> PointIsShop = ExtractionPointT.Member<bool>("isShop");
        static readonly Member<GameObject> PointArea = ExtractionPointT.Member<GameObject>("extractionArea");

        // An explicit static constructor: these lookups run at first use, after the game has loaded.
        static RepoWorld() { }

        /// <summary>A level of the run (not the shop, the truck, the menu or the tutorial), generated.</summary>
        public static bool InLevel => RunIsLevelF.Call() && LevelGenDoneF.Call();

        public static bool InShop => RunIsShopF.Call() && LevelGenDoneF.Call();

        /// <summary>The truck between two levels (the game's "lobby").</summary>
        public static bool InTruck => RunIsLobbyF.Call() && LevelGenDoneF.Call();

        /// <summary>Where the player is: <c>level</c>, <c>shop</c>, <c>truck</c> or <c>menu</c> (the main
        /// menu, the lobby menu, a loading screen, the tutorial).</summary>
        public static string Where => InLevel ? "level" : InShop ? "shop" : InTruck ? "truck" : "menu";

        /// <summary>A level, the shop or the truck is being built: neither in it yet nor out of the run.</summary>
        public static bool Loading => (RunIsLevelF.Call() || RunIsShopF.Call() || RunIsLobbyF.Call()) && !LevelGenDoneF.Call();

        /// <summary>How many players are in this game (1 in single player).</summary>
        public static int Players => PlayerList.Get(GameDirectorT.Static<object>("instance")) is IList l ? l.Count : 0;

        /// <summary>
        /// Alone in the sense of Astra Link (link-v1.md §4 <c>world</c>): this game is the player's own (single
        /// player, or a lobby they host) and nobody else is in it. Only then may she move things in it; and
        /// only then is the physics of its objects this machine's to move.
        /// </summary>
        public static bool Alone
        {
            get
            {
                if (!IsMasterOrSoloF.Call()) return false;
                if (!IsMultiplayerF.Call()) return true;
                // A lobby: alone only when its list holds exactly you (a list it cannot read: not alone).
                return Players == 1;
            }
        }

        static object Round => RoundDirectorT.Static<object>("instance");

        /// <summary>This level (each level, the shop and the truck are a scene of their own, with a round of
        /// their own): another object means another level.</summary>
        public static object Level => Round;

        /// <summary>The level's goal: what all its extraction points together ask for, in dollars.</summary>
        public static int LevelGoal => HaulGoal.Get(Round);

        /// <summary>What lies in the active extraction point's zone now, in dollars (0 with none active).</summary>
        public static int InZoneNow => CurrentHaul.Get(Round);

        public static int PointsTotal => ExtractionPoints.Get(Round);
        public static int PointsDone => ExtractionPointsCompleted.Get(Round);
        public static bool AllPointsDone => AllCompleted.Get(Round);

        /// <summary>The extraction point that is open now, or null.</summary>
        public static Component ActivePoint => ExtractionPointCurrent.Get(Round) as Component;

        /// <summary>Every extraction point of this level (the shop's included: <see cref="IsShop"/>).</summary>
        public static IEnumerable<Component> Points()
        {
            if (!(ExtractionPointList.Get(Round) is IList list)) yield break;
            foreach (var o in list)
                if (o is GameObject go && go != null)
                {
                    var p = go.GetComponent(ExtractionPointT.ClrType);
                    if (p != null) yield return p;
                }
        }

        public static string PointStateOf(Component point) => Repo.EnumName(PointState.Get(point));
        public static int PointGoal(Component point) => PointHaulGoal.Get(point);
        public static int PointHaul(Component point) => PointHaulCurrent.Get(point);
        public static bool IsShop(Component point) => PointIsShop.Get(point);
        public static GameObject AreaOf(Component point) => PointArea.Get(point);

        /// <summary>A point whose goal was reached (it extracts, or has).</summary>
        public static bool PointFinished(Component point)
        {
            switch (PointStateOf(point))
            {
                // Idle → Active → Success → (Surplus →) Warning → Extracting → Complete or TaxReturn;
                // Cancel goes back to Active.
                case "Success":
                case "Surplus":
                case "Warning":
                case "Extracting":
                case "Complete":
                case "TaxReturn":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The extraction point to bring loot to: the open one, else the nearest unfinished one to
        /// <paramref name="from"/>. Null when every one is done (or this is not a level).</summary>
        public static Component PointToFill(Vector3 from)
        {
            var active = ActivePoint;
            if (active != null && !PointFinished(active)) return active;
            Component best = null;
            float bestD = float.MaxValue;
            foreach (var p in Points())
            {
                if (IsShop(p) || PointFinished(p)) continue;
                float d = (p.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = p;
                }
            }
            return best;
        }

        /// <summary>Where on the floor of <paramref name="point"/>'s zone loot goes: the middle of its area.</summary>
        public static Vector3 ZoneCentre(Component point)
        {
            var area = AreaOf(point);
            if (area == null) return point.transform.position;
            var col = area.GetComponent<Collider>();
            return col != null ? col.bounds.center : area.transform.position;
        }

        /// <summary>The floor under the middle of <paramref name="point"/>'s zone (its area is a volume: its
        /// centre may be in the air), where loot is set down and a cart parked.</summary>
        public static Vector3 ZoneFloor(Component point)
        {
            var c = ZoneCentre(point);
            var area = AreaOf(point);
            var col = area != null ? area.GetComponent<Collider>() : null;
            float bottom = col != null ? col.bounds.min.y : c.y - 1f;
            int mask = LayerMask.GetMask("Default");
            if (Physics.Raycast(c + Vector3.up * 0.2f, Vector3.down, out var hit, (c.y - bottom) + 2.5f, mask, QueryTriggerInteraction.Ignore))
                return hit.point;
            return new Vector3(c.x, bottom, c.z);
        }

        /// <summary>Whether <paramref name="at"/> lies inside <paramref name="point"/>'s zone (its area's
        /// bounds, a little shrunk).</summary>
        public static bool InZone(Component point, Vector3 at, float margin = 0.4f)
        {
            var area = AreaOf(point);
            var col = area != null ? area.GetComponent<Collider>() : null;
            if (col == null) return (at - point.transform.position).sqrMagnitude < 4f;
            var b = col.bounds;
            b.Expand(new Vector3(-2f * margin, 0, -2f * margin));
            at.y = b.center.y;
            return b.Contains(at);
        }

        /// <summary>Every active grabbable object of the level (valuables, items, carts…), as the round
        /// keeps them.</summary>
        public static IEnumerable<Component> GrabObjects() => Repo.Components(PhysGrabObjects.Get(Round));

        /// <summary>Whether this valuable's object lies in the open extraction point's zone (the round's
        /// list of what it counts).</summary>
        public static bool CountedInZone(GameObject valuable) =>
            DollarHaulList.Get(Round) is IList l && l.Contains(valuable);

        /// <summary>Make every lookup once, so a name this R.E.P.O. build lacks is reported.</summary>
        public static void Probe()
        {
            _ = IsMultiplayerF.Exists && RunIsShopF.Exists && RunIsLobbyF.Exists;
            _ = PointToFill(Vector3.zero);
        }
    }
}
