using System.Collections.Generic;
using Astra.Bridge;
using Astra.Repo.Shared;
using Astra.Sdk;
using BepInEx.Logging;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// R.E.P.O. through Astra Link (AstraPlugins <c>spec/games/link-v1.md</c>): what her AI may do here, and
    /// what it is told. The table that declares all of it is <c>[integration.link]</c> in <c>astra-gi.toml</c>,
    /// with its schemas in <c>astra/</c>; this class answers it.
    /// <para><b>Off unless Astra turns it on.</b> The foundation connects only when Astra started R.E.P.O.
    /// with a link file for this integration, and Astra grants only what you switched on for the game.</para>
    /// <para><b>What changes your game, only when you ask, and only alone.</b> Most of her tools move or turn
    /// HER, or read the game: the haul, the loot you have found or she has seen (never what nobody found), the
    /// extraction points, the carts. The <c>danger = "game"</c> ones (<c>cart</c>, <c>collect</c>, <c>carry</c>)
    /// move the game's own objects, with forces, at a player's pace: Astra offers them only in a turn YOU
    /// started, with "She may act in the game" on, and this game refuses them anywhere but a level of a game
    /// you play alone (<see cref="Game"/>). Everything told to the AI is facts (enum names, numbers,
    /// booleans), never text from the game or from another player.</para>
    /// </summary>
    sealed class RepoLink
    {
        /// <summary>A hit that takes at least this share of your health is an event.</summary>
        const float HurtShare = 0.15f;
        /// <summary>Between two <c>player_hurt</c> events at least this long, seconds.</summary>
        const float HurtEvery = 5f;
        /// <summary>The context is looked at this often, and sent only when it changed, seconds.</summary>
        const float ContextEvery = 1f;
        /// <summary>Loot "near you" is within this, metres.</summary>
        const float NearbyRange = 20f;
        /// <summary>The cart "near you" is within this, metres.</summary>
        const float CartRange = 40f;

        enum State { Out, Alive, Dead }

        readonly GameIntegration astra;
        readonly GameLink link;
        readonly Orders orders;
        readonly Work work;
        readonly ManualLogSource log;

        State state = State.Out;
        bool startPending;
        object level;
        int highHealth = -1, pointsDone, lastHealth;
        bool allDone;
        float highHealthAt, lastHurt = -100, nextContext, settleUntil;
        string lastContext;
        readonly HashSet<string> warnedStep = new HashSet<string>();

        public RepoLink(GameIntegration astra, Orders orders, Work work, ManualLogSource log)
        {
            this.astra = astra;
            link = astra.Link;
            this.orders = orders;
            this.work = work;
            this.log = log;
            work.Over += WorkEnded;
            link.Tool("move", a => Her(() => Move(a.Str("to"))))
                .Tool("look_at", a => Her(() => LookAt(a.Str("target"))))
                .Tool("haul_status", _ => InRun(HaulStatus))
                .Tool("valuables_nearby", _ => InLevel(ValuablesNearby))
                .Tool("monsters_nearby", _ => InLevel(MonstersNearby))
                .Tool("what_is_this", _ => InRun(WhatIsThis))
                .Tool("where_is", a => InLevel(() => WhereIs(a.Str("what"))))
                .Tool("cart", a => Game(() => CartOrder(a.Str("action"))))
                .Tool("collect", a => Game(() => Collect(a.Str("around"), a.Num("max_items"))))
                .Tool("carry", a => Game(() => Carry(a.Str("to"))))
                .Tool("help_lift", _ => Game(HelpLift))
                .Tool("stop_work", _ => StopWork("asked"))
                .OnFrame(Step);
            // All of her game work ends the moment acts stops holding (link-v1.md §5, "Work never outlives
            // its permission"); the game's own reasons (not alone, death, leaving) are in Step and Work.
            link.StopWork += why => StopWork(why);
            orders.Allowed = () => link.Live && MayOrder(link.Grants);
            link.GrantsChanged += g =>
            {
                if (!MayOrder(g)) orders.Reset();
            };
            link.Ended += why =>
            {
                orders.Reset();
                StopWork("the session ended");
                log.LogInfo($"Astra Link for R.E.P.O. ended ({why})");
            };
        }

        static bool MayOrder(LinkGrants g) => g.HasTool("move") || g.HasTool("look_at");

        /// <summary>Her work ended on its own or by the game's rules (link-v1.md §5 "work_ended").</summary>
        void WorkEnded(Work.End why, int progress)
        {
            if (why == Work.End.none) return;
            log.LogInfo($"Astra Link for R.E.P.O.: her work ended ({why}, {progress})");
            link.Event("work_ended", new LinkData().Set("reason", why.ToString()).Set("progress", progress));
        }

        /// <summary>The game is closing: say the session ended, if anything still carries it.</summary>
        public void Quit()
        {
            if (state != State.Out) link.Event("session_ended");
            state = State.Out;
        }

        // ---- who may call what ---------------------------------------------------------------------------

        /// <summary>Null while you play (a level, the shop, the truck) and are alive; else why not.</summary>
        static LinkResult Playing()
        {
            if (RepoWorld.Where == "menu") return LinkResult.Refuse(LinkRefusal.NotInWorld);
            if (RepoPlayer.Dead) return LinkResult.Refuse(LinkRefusal.PlayerDead);
            if (RepoPlayer.Local == null) return LinkResult.Refuse(LinkRefusal.NotInWorld);
            return null;
        }

        /// <summary>A tool that moves or turns her: only while you play and she is drawn.</summary>
        static LinkResult Her(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            if (!AstraSdk.Drawn) return LinkResult.Refuse(LinkRefusal.NotHolding);
            return act();
        }

        static LinkResult InRun(System.Func<LinkResult> act) => Playing() ?? act();

        /// <summary>A tool about a level's loot, carts and extraction points: only in a level.</summary>
        static LinkResult InLevel(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            return RepoWorld.InLevel ? act() : LinkResult.Refuse(LinkRefusal.NotInWorld);
        }

        /// <summary>
        /// A <c>danger = "game"</c> tool: it moves the game's objects. Only in a level, alive, alone in a
        /// game of your own (link-v1.md §5, "Actions in the game": Astra checks this too, and the game holds
        /// the line itself), with "She may act in the game" granted, and her drawn (she walks to the work).
        /// </summary>
        LinkResult Game(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            if (!RepoWorld.InLevel) return LinkResult.Refuse(LinkRefusal.NotInWorld);
            if (!RepoWorld.Alone) return LinkResult.Refuse(LinkRefusal.NotAlone);
            if (!link.Acts) return LinkResult.Refuse(LinkRefusal.Busy);
            if (!AstraSdk.Drawn || !orders.HerPlaced) return LinkResult.Refuse(LinkRefusal.NotHolding);
            return act();
        }

        // ---- her ---------------------------------------------------------------------------------------

        /// <summary><c>move</c>: follow you, wait where she stands, or walk up to you. It leaves any work she
        /// does for you (you asked: no work_ended).</summary>
        LinkResult Move(string to)
        {
            if (to != "follow" && to != "stay" && to != "come") return LinkResult.Refuse(LinkRefusal.BadArgs);
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            bool working = work.Active;
            work.Stop(tell: false);
            var d = new LinkData().Set("doing", to);
            switch (to)
            {
                case "follow":
                    orders.Follow();
                    break;
                case "stay":
                    orders.Stay();
                    break;
                default:
                    orders.Come();
                    d.Set("distance_m", Round1(Flat(player.Value.Feet - orders.HerPosition)));
                    break;
            }
            if (working) d.Set("stopped_work", true);
            return LinkResult.Done(d);
        }

        LinkResult LookAt(string target)
        {
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            Vector3 at;
            switch (target)
            {
                case "player":
                    at = player.Value.Feet + Vector3.up * 1.4f;
                    break;
                case "nearest_valuable":
                case "cart":
                case "extraction":
                    if (!RepoWorld.InLevel) return LinkResult.Refuse(LinkRefusal.NotInWorld);
                    if (!Find(target, player.Value.Feet, out at)) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
                    break;
                default:
                    return LinkResult.Refuse(LinkRefusal.BadArgs);
            }
            orders.Look(at);
            return LinkResult.Done(new LinkData().Set("looking", true).Set("distance_m", Round1(Flat(at - orders.HerPosition))));
        }

        /// <summary>Where the nearest known loot, the cart or the extraction point to fill is.</summary>
        bool Find(string what, Vector3 from, out Vector3 at)
        {
            at = from;
            switch (what)
            {
                case "nearest_valuable":
                    var near = Valuables.LooseNear(from, 200f);
                    if (near.Count == 0) return false;
                    at = Valuables.Centre(near[0]);
                    return true;
                case "cart":
                    var cart = work.Cart ?? Carts.Nearest(from, 500f);
                    if (cart == null) return false;
                    at = cart.transform.position;
                    return true;
                case "extraction":
                    var point = RepoWorld.PointToFill(from);
                    if (point == null) return false;
                    at = RepoWorld.ZoneCentre(point);
                    return true;
                default:
                    return false;
            }
        }

        // ---- reading the game -------------------------------------------------------------------------

        LinkResult HaulStatus()
        {
            var d = new LinkData().Set("where", RepoWorld.Where);
            if (!RepoWorld.InLevel) return LinkResult.Done(d);
            var feet = RepoPlayer.Locate()?.Feet ?? orders.HerPosition;
            var point = RepoWorld.PointToFill(feet);
            int looseCount = 0, looseValue = 0;
            foreach (var v in Valuables.All())
                if (Valuables.Loose(v))
                {
                    looseCount++;
                    looseValue += Valuables.Value(v);
                }
            return LinkResult.Done(d
                .Set("point_goal", point != null ? RepoWorld.PointGoal(point) : 0)
                .Set("in_zone_now", RepoWorld.InZoneNow)
                .Set("points_done", RepoWorld.PointsDone)
                .Set("points_total", RepoWorld.PointsTotal)
                .Set("in_carts", InCarts())
                .Set("known_loose_count", looseCount)
                .Set("known_loose_value", looseValue));
        }

        static int InCarts()
        {
            int sum = 0;
            foreach (var c in Carts.All()) sum += Carts.Value(c);
            return sum;
        }

        LinkResult ValuablesNearby()
        {
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var p = player.Value;
            var near = Valuables.LooseNear(p.Feet, NearbyRange);
            int total = 0;
            foreach (var v in near) total += Valuables.Value(v);
            var d = new LinkData().Set("count", near.Count).Set("total_value", total);
            if (near.Count > 0)
            {
                var v = near[0];
                var at = Valuables.Centre(v);
                d.Set("nearest_value", Valuables.Value(v))
                    .Set("nearest_size", Valuables.Size(v))
                    .Set("nearest_m", Round1(Vector3.Distance(at, p.Feet)))
                    .Set("nearest_direction", Direction(p, at))
                    .Set("nearest_height", Height(p.Feet, at))
                    .Set("nearest_fragility", Fragility(v));
            }
            return LinkResult.Done(d);
        }

        /// <summary><c>monsters_nearby</c>: only the ones she sees herself, as she warns only of those.</summary>
        LinkResult MonstersNearby()
        {
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            if (!AstraSdk.Drawn) return LinkResult.Refuse(LinkRefusal.NotHolding);
            var p = player.Value;
            int count = Monsters.Nearest(astra.MonstersInSight, p.Feet, out var m);
            var d = new LinkData().Set("count", count);
            if (count > 0)
                d.Set("nearest_kind", Monsters.Kind(m.Body))
                    .Set("nearest_m", Round1(Vector3.Distance(m.Centre, p.Feet)))
                    .Set("nearest_direction", Direction(p, m.Centre))
                    .Set("nearest_height", Height(p.Feet, m.Centre));
            return LinkResult.Done(d);
        }

        LinkResult WhatIsThis()
        {
            var thing = RepoPlayer.HeldOrLookedAt(out bool held);
            var d = new LinkData();
            if (thing == null) return LinkResult.Done(d.Set("kind", "nothing").Set("held", false));
            d.Set("held", held);
            var v = Valuables.Of(thing);
            if (v != null)
            {
                return LinkResult.Done(d.Set("kind", "valuable")
                    .Set("value", Valuables.Value(v))
                    .Set("value_found", Valuables.OriginalValue(v))
                    .Set("size", Valuables.Size(v))
                    .Set("fragility", Fragility(v))
                    .Set("she_can_carry", CarryJob.Liftable(v)));
            }
            var cart = Carts.PhysGrabCartT.ClrType != null ? thing.GetComponent(Carts.PhysGrabCartT.ClrType) : null;
            if (cart != null)
                return LinkResult.Done(d.Set("kind", Carts.Small(cart) ? "small_cart" : "cart").Set("value", Carts.Value(cart)));
            return LinkResult.Done(d.Set("kind", "item"));
        }

        LinkResult WhereIs(string what)
        {
            if (what != "extraction" && what != "cart" && what != "nearest_valuable") return LinkResult.Refuse(LinkRefusal.BadArgs);
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var p = player.Value;
            if (!Find(what, p.Feet, out var at)) return LinkResult.Done(new LinkData().Set("found", false));
            var d = new LinkData()
                .Set("found", true)
                .Set("distance_m", Round1(Vector3.Distance(at, p.Feet)))
                .Set("direction", Direction(p, at))
                .Set("height", Height(p.Feet, at));
            var path = new List<Vector3>();
            var o = NavPath.Options.Default;
            o.Snap = 2.5f;
            if (NavPath.Find(p.Feet, at, path, o)) d.Set("path_m", Round1(NavPath.Length(path)));
            return LinkResult.Done(d);
        }

        // ---- her work: the cart, collecting, carrying ---------------------------------------------------

        LinkResult CartOrder(string action)
        {
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var feet = player.Value.Feet;
            if (action == "park")
            {
                bool was = work.Cart != null;
                if (was) work.Stop(tell: false);
                return LinkResult.Done(new LinkData().Set("doing", "park").Set("was_pushing", was));
            }
            CartJob.Kind kind;
            switch (action)
            {
                case "follow": kind = CartJob.Kind.Follow; break;
                case "come": kind = CartJob.Kind.Come; break;
                case "to_extraction": kind = CartJob.Kind.ToExtraction; break;
                default: return LinkResult.Refuse(LinkRefusal.BadArgs);
            }
            if (!Carts.CanPush) return LinkResult.Refuse(LinkRefusal.Failed);
            var cart = work.Cart ?? Carts.Nearest(orders.HerPosition, CartJob.Reach) ?? Carts.Nearest(feet, CartJob.Reach);
            if (cart == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            if (Carts.HeldByPlayer(cart)) return LinkResult.Refuse(LinkRefusal.Busy);
            Component point = null;
            if (kind == CartJob.Kind.ToExtraction)
            {
                point = RepoWorld.PointToFill(cart.transform.position);
                if (point == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            }
            orders.Follow();
            work.Start(new CartJob(cart, kind, point));
            log.LogInfo($"Astra Link for R.E.P.O.: she pushes the cart ({action})");
            return LinkResult.Done(new LinkData()
                .Set("doing", action)
                .Set("cart_m", Round1(Flat(cart.transform.position - orders.HerPosition)))
                .Set("cart_value", Carts.Value(cart))
                .Set("cart_items", Carts.Count(cart)));
        }

        LinkResult Collect(string around, double? maxItems)
        {
            if (around != null && around != "player" && around != "cart") return LinkResult.Refuse(LinkRefusal.BadArgs);
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var feet = player.Value.Feet;
            var cart = work.Cart ?? Carts.Nearest(feet, CartRange) ?? Carts.Nearest(orders.HerPosition, CartRange);
            if (cart == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            if (Carts.Fill(cart) >= Carts.Full) return LinkResult.Refuse(LinkRefusal.BagFull);
            bool aroundCart = around == "cart";
            var from = aroundCart ? cart.transform.position : feet;
            Component first = null;
            int known = 0;
            foreach (var v in Valuables.LooseNear(from, CarryJob.CollectRange))
            {
                if (!CarryJob.Liftable(v) || !CarryJob.Fits(v, cart)) continue;
                known++;
                if (first == null) first = v;
            }
            if (first == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            int want = maxItems.HasValue ? Mathf.Clamp((int)maxItems.Value, 1, 20) : 10;
            orders.Follow();
            work.Start(new CarryJob(first, CarryJob.Dest.Cart, cart, null, want, aroundCart));
            log.LogInfo($"Astra Link for R.E.P.O.: she collects up to {want} into the cart ({known} known near)");
            return LinkResult.Done(new LinkData()
                .Set("started", true)
                .Set("known_near", known)
                .Set("max_items", want)
                .Set("cart_m", Round1(Flat(cart.transform.position - orders.HerPosition))));
        }

        /// <summary>Lift together the valuable you hold (<see cref="LiftJob"/>): one too heavy for you alone, or
        /// any you want help with; refused when even two could not lift it.</summary>
        LinkResult HelpLift()
        {
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            // Whatever you hold, a valuable or not (R.E.P.O.: a crate of skins, with no price,
            // was refused); not a cart (it has its own tool) and not a monster's or a player's body.
            var thing = RepoPlayer.HeldOrLookedAt(out bool held);
            if (thing == null || !held || Valuables.GrabIsBeing(thing)) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            if (Carts.PhysGrabCartT.ClrType != null && thing.GetComponent(Carts.PhysGrabCartT.ClrType) != null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            var v = Valuables.Of(thing);
            float mass = Valuables.GrabMass(thing);
            if (mass > 2f * CarryJob.MaxMassPerStrength * RepoPlayer.GrabStrength) return LinkResult.Refuse(LinkRefusal.ToolTooWeak);
            var body = Valuables.GrabBody(thing);
            float far = Flat((body != null ? body.worldCenterOfMass : thing.transform.position) - orders.HerPosition);
            if (far > CarryJob.Reach) return LinkResult.Refuse(LinkRefusal.TooFar);
            orders.Follow();
            work.Start(new LiftJob(thing));
            log.LogInfo($"Astra Link for R.E.P.O.: she lifts it with you ({thing.name}{(v != null ? $", ${Valuables.Value(v)}" : "")}, {mass:0.0} kg)");
            var d = new LinkData().Set("started", true);
            if (v != null) d.Set("value", Valuables.Value(v)).Set("size", Valuables.Size(v));
            return LinkResult.Done(d.Set("distance_m", Round1(far)));
        }

        LinkResult Carry(string to)
        {
            CarryJob.Dest dest;
            switch (to)
            {
                case "cart": dest = CarryJob.Dest.Cart; break;
                case "extraction": dest = CarryJob.Dest.Extraction; break;
                case "player": dest = CarryJob.Dest.Player; break;
                default: return LinkResult.Refuse(LinkRefusal.BadArgs);
            }
            var player = RepoPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var thing = RepoPlayer.HeldOrLookedAt(out bool held);
            var v = thing != null ? Valuables.Of(thing) : null;
            if (v == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            if (!CarryJob.Liftable(v)) return LinkResult.Refuse(LinkRefusal.ToolTooWeak);
            float far = Flat(Valuables.Centre(v) - orders.HerPosition);
            if (far > CarryJob.Reach) return LinkResult.Refuse(LinkRefusal.TooFar);
            Component cart = null, point = null;
            if (dest == CarryJob.Dest.Cart)
            {
                cart = work.Cart ?? Carts.Nearest(player.Value.Feet, CartRange);
                if (cart == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
                if (!CarryJob.Fits(v, cart)) return LinkResult.Refuse(LinkRefusal.TooLarge);
            }
            else if (dest == CarryJob.Dest.Extraction)
            {
                point = RepoWorld.PointToFill(player.Value.Feet);
                if (point == null) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
            }
            orders.Follow();
            work.Start(new CarryJob(v, dest, cart, point));
            log.LogInfo($"Astra Link for R.E.P.O.: she carries a valuable to the {to} (${Valuables.Value(v)}, {Valuables.Size(v)}, {Valuables.Mass(v):0.0} kg, fragility {Valuables.FragilityOf(v):0})");
            return LinkResult.Done(new LinkData()
                .Set("started", true)
                .Set("value", Valuables.Value(v))
                .Set("size", Valuables.Size(v))
                .Set("waits_for_release", held)
                .Set("distance_m", Round1(far)));
        }

        /// <summary>End all of her game work, said back as what she was doing.</summary>
        LinkResult StopWork(string why)
        {
            string was = work.Task;
            if (work.Active)
            {
                bool asked = why == "asked";
                work.Stop(tell: !asked);
                log.LogInfo($"Astra Link for R.E.P.O.: her work stopped ({why})");
            }
            return LinkResult.Done(new LinkData().Set("stopped", true).Set("was", was == "idle" ? "nothing" : was));
        }

        // ---- what happens: events, the context, quiet --------------------------------------------------

        /// <summary>Every frame while Link is connected, whether she is drawn or not.</summary>
        void Step()
        {
            var p = RepoPlayer.Local;
            string where = RepoWorld.Where;
            bool run = where != "menu";
            bool dead = run && RepoPlayer.Dead;
            bool alone = RepoWorld.InLevel && p != null && RepoWorld.Alone;
            link.Alone(alone);
            // The game's own reasons to end her work (link-v1.md §5): another player, death, leaving.
            if (work.Active && (!alone || dead)) StopWork(!RepoWorld.InLevel ? "left the level" : dead ? "you died" : "not alone");
            if (RepoWorld.Loading)
            {
                // Between scenes: the run goes on, and nothing has happened yet.
                link.Quiet(true);
                return;
            }

            if (!run)
            {
                if (state != State.Out && !startPending) link.Event("session_ended");
                state = State.Out;
                startPending = false;
            }
            else if (p != null && !dead)
            {
                if (state == State.Out) Begin();
                else if (state == State.Dead)
                {
                    link.Event("player_revived");
                    Settle();
                }
                state = State.Alive;
            }
            else if (dead && state == State.Alive)
            {
                link.Event("player_died");
                state = State.Dead;
            }

            if (startPending && state != State.Out && link.Live)
            {
                link.Event("session_started");
                startPending = false;
            }

            link.Quiet(state == State.Out);
            if (state != State.Alive || p == null) return;
            try
            {
                NewLevel();
                Hurt(p);
                Goals();
                if (Time.unscaledTime >= nextContext)
                {
                    nextContext = Time.unscaledTime + ContextEvery;
                    SayContext(p, where);
                }
            }
            catch (System.Exception e)
            {
                if (warnedStep.Add(e.GetType().FullName + e.TargetSite)) log.LogWarning($"Astra Link for R.E.P.O.: telling Astra what happens failed this frame: {e}");
            }
        }

        /// <summary>Into a run: a session starts, she follows.</summary>
        void Begin()
        {
            orders.Reset();
            Settle();
            lastContext = null;
            nextContext = Time.unscaledTime + 2f;
            startPending = true;
            level = null;
        }

        /// <summary>A new level (or the shop, the truck): she has seen none of its loot, its goals are new.</summary>
        void NewLevel()
        {
            var now = RepoWorld.Level;
            if (ReferenceEquals(now, level)) return;
            level = now;
            Valuables.Forget();
            pointsDone = RepoWorld.PointsDone;
            allDone = RepoWorld.AllPointsDone;
            Settle();
        }

        void Settle()
        {
            highHealth = -1;
            settleUntil = Time.time + 3f;
        }

        /// <summary>A hit that took a good share of your health within half a second.</summary>
        void Hurt(object p)
        {
            var (h, max) = RepoPlayer.HealthOf(p);
            if (max <= 0) return;
            float now = Time.time;
            if (now < settleUntil || highHealth < 0)
            {
                highHealth = h;
                highHealthAt = now;
                lastHealth = h;
                return;
            }
            if (h >= highHealth || now - highHealthAt > 0.5f)
            {
                highHealth = h;
                highHealthAt = now;
            }
            lastHealth = h;
            float lost = (highHealth - h) / (float)max;
            if (lost < HurtShare || now - lastHurt < HurtEvery) return;
            lastHurt = now;
            highHealth = h;
            link.Event("player_hurt", new LinkData().Set("damage_pct", Pct(lost)).Set("health_pct", Pct(h / (float)max)));
        }

        /// <summary>An extraction point reached its goal, or the level's last one did.</summary>
        void Goals()
        {
            if (!RepoWorld.InLevel) return;
            int done = RepoWorld.PointsDone;
            bool all = RepoWorld.AllPointsDone;
            if (all && !allDone) link.Event("goal_reached", new LinkData().Set("goal", "all_extraction_points"));
            else if (done > pointsDone) link.Event("goal_reached", new LinkData().Set("goal", "extraction_point"));
            pointsDone = done;
            allDone = all;
        }

        /// <summary>What the game is like now (the <c>context</c> schema), sent when it changed.</summary>
        void SayContext(object p, string where)
        {
            var (h, max) = RepoPlayer.HealthOf(p);
            int health = max > 0 ? Pct(h / (float)max) / 5 * 5 : 100;
            var d = new LinkData().Set("where", where).Set("health_pct", health).Set("her_work", work.Task);
            string key = $"{where}|{health}|{work.Task}";
            if (RepoWorld.InLevel)
            {
                var point = RepoWorld.PointToFill(((Component)p).transform.position);
                int goal = point != null ? RepoWorld.PointGoal(point) : 0, zone = RepoWorld.InZoneNow, carts = InCarts();
                int done = RepoWorld.PointsDone, total = RepoWorld.PointsTotal;
                d.Set("point_goal", goal).Set("in_zone_now", zone).Set("in_carts", carts).Set("points_left", Mathf.Max(0, total - done));
                int count = Monsters.Nearest(astra.MonstersInSight, ((Component)p).transform.position, out var m);
                string kind = count > 0 ? Monsters.Kind(m.Body) : "none";
                d.Set("nearest_monster", kind);
                key += $"|{goal}|{zone}|{carts}|{done}|{total}|{kind}";
            }
            if (key == lastContext) return;
            if (link.Context(d)) lastContext = key;
        }

        // ---- words for the AI --------------------------------------------------------------------------

        /// <summary>Where <paramref name="at"/> is from you, as you face: one of eight.</summary>
        static string Direction(PlayerInfo p, Vector3 at)
        {
            var to = at - p.Feet;
            to.y = 0;
            var fwd = p.Forward;
            fwd.y = 0;
            if (to.sqrMagnitude < 0.01f || fwd.sqrMagnitude < 0.0001f) return "here";
            float a = Vector3.SignedAngle(fwd, to, Vector3.up); // -180..180, positive to the right
            string[] words = { "ahead", "ahead_right", "right", "behind_right", "behind", "behind_left", "left", "ahead_left" };
            int i = Mathf.RoundToInt((a < 0 ? a + 360f : a) / 45f) % 8;
            return words[i];
        }

        /// <summary>A floor up, a floor down, or about level with you.</summary>
        static string Height(Vector3 feet, Vector3 at)
        {
            float dy = at.y - feet.y;
            return dy > 2f ? "above" : dy < -1.5f ? "below" : "level";
        }

        /// <summary>The game's fragility as words: how gently it must be moved. To tune in the game.</summary>
        static string Fragility(Component v)
        {
            float f = Valuables.FragilityOf(v);
            return f < 50f ? "sturdy" : f < 90f ? "normal" : f < 130f ? "fragile" : "very_fragile";
        }

        static int Pct(float share) => Mathf.Clamp(Mathf.RoundToInt(share * 100f), 0, 100);

        static double Round1(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0 : System.Math.Round(v, 1);

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;
    }
}
