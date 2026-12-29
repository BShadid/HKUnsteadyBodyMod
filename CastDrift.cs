using System;
using System.Reflection;
using GlobalEnums;
using UnityEngine;
using Fsm = HutongGames.PlayMaker.Fsm;

namespace UnsteadyBody
{
    /// <summary>
    /// With Emergency Brake off, casting a spell or using a nail art during a launch
    /// doesn't end it: the launch carries on, and the move's own speed is added to it. A dive goes down diagonally, and a shriek
    /// happens on the way past.
    ///
    /// The game takes control of the Knight for these moves and wipes all their motion
    /// first, which used to end the launch. This remembers the launch just before that,
    /// and once one of those moves turns out to be the reason, adds it back on top of
    /// whatever speed the move sets, every physics step. When the move ends and hands
    /// control back, what's left of the launch goes back to the game's own recoil and
    /// pogo. If control was taken for any other reason (a bench, a conversation,
    /// Focus), the launch ends there as before.
    ///
    /// Landing a dive ends the launch. Room exits other than ones in the floor can't
    /// be left through in the middle of one of these moves: the game never expects it,
    /// so they stop just short and finish the move first.
    ///
    /// With Emergency Brake on (the default), the launch ends there instead: the game's
    /// own wipe does it for spells, and for nail arts, which keep the Knight's speed,
    /// the launch's part of it is taken off.
    /// </summary>
    internal static class CastDrift
    {
        private enum Phase { None, Waiting, Casting }

        // Words in the names of the states the two machines are in during these moves.
        private static readonly string[] SpellWords = { "Fireball", "Quake", "Q1", "Q2", "Scream" };
        private static readonly string[] ArtWords = { "Slash", "Cyclone" };

        // Give up if none of these moves shows itself in this many physics steps.
        private const int MaxWait = 15;

        // The Knight's speed counts as "left as we set it" within this much, which
        // covers a step of gravity.
        private const float Untouched = 1.5f;

        private const float CoastHalfLife = 0.1f;
        private const int TerrainMask = 1 << 8;

        private static readonly FieldInfo RecoilSteps = Private("recoilSteps");
        private static readonly FieldInfo RecoilLarge = Private("recoilLarge");
        private static readonly FieldInfo BounceTimer = Private("bounceTimer");

        private static FieldInfo Private(string name) =>
            typeof(HeroController).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);

        private static Phase _phase;
        private static int _waited;
        private static bool _diving;

        // The launch.
        private static Vector2 _push;     // a sideways or angled launch
        private static float _pushLeft;   // physics steps
        private static bool _angled;
        private static float _coast;      // the fade after a sideways launch, signed
        private static float _rise = -1f; // seconds into a pogo launch, or -1

        // A dive takes a falling speed this close to zero as having landed (the game
        // uses 0.2), so a rise that cancels it out mustn't leave it there.
        private const float DiveStall = 0.5f;

        // What we last added to the Knight's speed, and the total we set.
        private static bool _placed;

        // For the log: the move in progress, and which part of it.
        private static string _move;
        private static string _part;
        private static int _partSteps;
        private static Vector2 _added;
        private static Vector2 _total;

        private static HeroController _hero;
        private static Rigidbody2D _body;
        private static Collider2D _collider;
        private static PlayMakerFSM _arts;
        private static MonoMod.RuntimeDetour.Hook _fsmHook;

        private static readonly RaycastHit2D[] Hits = new RaycastHit2D[32];
        private static readonly ContactFilter2D Everything = new ContactFilter2D { useTriggers = true };

        /// <summary>A launch is carrying on through a spell or nail art.</summary>
        internal static bool Active => _phase == Phase.Casting;

        internal static void Hook()
        {
            On.HeroController.RelinquishControl += OnRelinquishControl;
            On.HeroController.RelinquishControlNotVelocity += OnRelinquishControlNotVelocity;
            On.HeroController.RegainControl += OnRegainControl;

            // A move can set the Knight's speed in its own physics step, which may run
            // after the Knight's. Add the launch again after it, so the order doesn't matter.
            MethodInfo step = typeof(Fsm).GetMethod("FixedUpdate", BindingFlags.Public | BindingFlags.Instance);
            if (step == null) UnsteadyBodyMod.Instance?.LogWarn("Couldn't find Fsm.FixedUpdate; spells may cancel launches.");
            else _fsmHook = new MonoMod.RuntimeDetour.Hook(step, (Action<Action<Fsm>, Fsm>)AfterMachineStep);
        }

        internal static void Clear()
        {
            _phase = Phase.None;
            _diving = false;
            _push = Vector2.zero;
            _pushLeft = 0f;
            _angled = false;
            _coast = 0f;
            _rise = -1f;
            _placed = false;
            _added = Vector2.zero;
            _move = null;
            _part = null;
        }

        // ---------- Control taken ----------

        private static void OnRelinquishControl(On.HeroController.orig_RelinquishControl orig, HeroController self)
        {
            if (self.controlReqlinquished || !Launch.Active)
            {
                orig(self);
                return;
            }

            bool brake = UnsteadyBodyMod.Settings.EmergencyBrake;
            Vector2 launch = DashSum.LaunchVelocity(self);
            Remember(self);
            orig(self);
            BrakeLog.ControlTaken(self);
            if (brake) BrakeLog.Stopped(MoveName(self) ?? OtherName(self), launch);
        }

        // Nail arts take control this way, which leaves the Knight's speed as it was,
        // launch included. Note how much of it is launch, so it isn't added twice.
        private static void OnRelinquishControlNotVelocity(On.HeroController.orig_RelinquishControlNotVelocity orig, HeroController self)
        {
            bool brake = !self.controlReqlinquished && Launch.Active && UnsteadyBodyMod.Settings.EmergencyBrake && !Interrupted(self);
            bool taking = !self.controlReqlinquished && Launch.Active;
            Vector2 launch = brake ? DashSum.LaunchVelocity(self) : Remember(self);
            orig(self);
            if (taking) BrakeLog.ControlTaken(self);

            Rigidbody2D body = self.GetComponent<Rigidbody2D>();
            if (body == null) return;
            if (brake)
            {
                Clear();
                body.velocity -= launch;
                BrakeLog.Stopped(MoveName(self) ?? OtherName(self), launch);
                return;
            }
            if (_phase != Phase.Waiting) return;
            _added = launch;
            _total = body.velocity;
            _placed = true;
        }

        // Returns the speed the launch was giving them.
        private static Vector2 Remember(HeroController hero)
        {
            if (hero.controlReqlinquished) return Vector2.zero; // already taken: the call does nothing
            Clear();
            if (!Launch.Active || UnsteadyBodyMod.Settings.EmergencyBrake || Interrupted(hero)) return Vector2.zero;

            Vector2 launch = DashSum.LaunchVelocity(hero);
            DashSum.Finish(hero); // a Dash Slash starts the moment its dash ends

            float recoil = DashSum.RecoilVelocity(hero);
            if (recoil != 0f)
            {
                _push = new Vector2(recoil, 0f);
                _pushLeft = hero.RECOIL_HOR_STEPS - (int)RecoilSteps.GetValue(hero);
            }
            else if (AngledLaunch.Active)
            {
                _push = AngledLaunch.Velocity;
                _pushLeft = AngledLaunch.StepsLeft;
                _angled = true;
            }
            _coast = Glide.Velocity;
            if (hero.cState.bouncing && UnsteadyBodyMod.Settings.PogoLaunch) _rise = (float)BounceTimer.GetValue(hero);

            if (_push == Vector2.zero && _coast == 0f && _rise < 0f) return Vector2.zero;

            AngledLaunch.Stop();
            Glide.Stop();
            _phase = Phase.Waiting;
            _waited = 0;
            return launch;
        }

        // ---------- Every physics step ----------

        /// <summary>Called after the game's own physics step for the Knight.</summary>
        internal static void AfterStep(HeroController hero)
        {
            if (_phase == Phase.None) return;
            if (!hero.controlReqlinquished || Interrupted(hero) || !FindParts(hero))
            {
                Clear();
                return;
            }

            string spell = hero.spellControl != null ? hero.spellControl.ActiveStateName : null;

            if (_phase == Phase.Waiting)
            {
                string art = _arts != null ? _arts.ActiveStateName : null;
                if (!Has(spell, SpellWords) && !Has(art, ArtWords))
                {
                    if (++_waited > MaxWait)
                    {
                        UnsteadyBodyMod.Verbose($"Control taken mid-launch, not by a spell or nail art (spell: {spell}, art: {art})");
                        Clear();
                    }
                    return;
                }
                _phase = Phase.Casting;
                UnsteadyBodyMod.Verbose($"Launch carries on through a cast (spell: {spell}, art: {art}): push {_push} for {_pushLeft} steps, coast {_coast}, rise {_rise}");
            }

            if (hero.cState.spellQuake) _diving = true;
            bool landed = _diving && (!hero.cState.spellQuake || (spell != null && spell.Contains("Land")));
            if (landed)
            {
                BrakeLog.After("Dive", Vector2.zero);
                Drop();
                return;
            }

            Tick(hero);
            Place(hero, Own());

            // Logged once for each part of the move, a couple of steps in, when it has set
            // its own speed.
            _move = MoveName(hero) ?? _move;
            string part = _move + (_diving ? " falling" : "");
            if (part != _part)
            {
                _part = part;
                _partSteps = 0;
            }
            if (++_partSteps == 3) BrakeLog.Summed(part, _total - _added, _added);

            // All used up: nothing is being added any more.
            if (_push == Vector2.zero && _coast == 0f && _rise < 0f)
            {
                BrakeLog.RanOut(_move);
                Clear();
            }
        }

        private static void Tick(HeroController hero)
        {
            if (_push != Vector2.zero)
            {
                if (_push.x != 0f && Blocked(new Vector2(Mathf.Sign(_push.x), 0f))) _push.x = 0f;
                if (_push.y > 0f && CeilingAhead()) _push.y = 0f;

                _pushLeft -= 1f;
                if (_pushLeft <= 0f)
                {
                    if (!hero.cState.onGround) _coast = _push.x;
                    _push = Vector2.zero;
                }
            }
            else if (_coast != 0f)
            {
                _coast *= Mathf.Pow(0.5f, Time.fixedDeltaTime / CoastHalfLife);
                if (Mathf.Abs(_coast) < hero.RUN_SPEED || hero.cState.onGround || Blocked(new Vector2(Mathf.Sign(_coast), 0f))) _coast = 0f;
            }

            if (_rise >= 0f)
            {
                _rise += Time.fixedDeltaTime;
                if (_rise >= hero.BOUNCE_TIME || CeilingAhead()) _rise = -1f;
            }
        }

        // The move's own speed: what's there now, less the launch if the total we set is
        // still there. If it isn't, the move has set its own speed since.
        private static Vector2 Own()
        {
            Vector2 own = _body.velocity;
            if (!_placed) return own;
            if (Mathf.Abs(own.x - _total.x) < Untouched) own.x -= _added.x;
            if (Mathf.Abs(own.y - _total.y) < Untouched) own.y -= _added.y;
            return own;
        }

        // Adds the launch to the move's own speed. Safe to do more than once in a step.
        private static void Place(HeroController hero, Vector2 own)
        {
            Vector2 launch = new Vector2(_push.x + _coast, _push.y);
            if (_rise >= 0f) launch.y += Launch.PogoSpeedAt(hero, _rise);
            launch = StopShortOfExit(own, launch);

            if (hero.cState.spellQuake && own.y < -DiveStall && Mathf.Abs(own.y + launch.y) < DiveStall)
            {
                launch.y = -DiveStall - own.y;
            }

            _added = launch;
            _total = own + launch;
            _placed = true;
            _body.velocity = _total;
        }

        private static void AfterMachineStep(Action<Fsm> orig, Fsm self)
        {
            if (_phase != Phase.Casting || !_placed || _hero == null || _body == null || !IsMoveMachine(self))
            {
                orig(self);
                return;
            }

            Vector2 before = _body.velocity;
            Vector2 own = Own();
            orig(self);
            if (_phase != Phase.Casting) return; // it just handed control back

            Vector2 after = _body.velocity;
            Place(_hero, new Vector2(OwnAfter(own.x, before.x, after.x), OwnAfter(own.y, before.y, after.y)));
        }

        private static bool IsMoveMachine(Fsm fsm) =>
            (_hero.spellControl != null && fsm == _hero.spellControl.Fsm) || (_arts != null && fsm == _arts.Fsm);

        // Some moves slow themselves a little every step (a dive's wind-up, a Dash
        // Slash). They do it to the total, so take it off their own speed instead of
        // the launch. A bigger change is the move setting its speed outright.
        private static float OwnAfter(float own, float before, float after)
        {
            float change = Mathf.Abs(after - before);
            return change < Untouched ? Mathf.MoveTowards(own, 0f, change) : after;
        }

        // Ends the launch and leaves them with only the move's own speed.
        private static void Drop()
        {
            _push = Vector2.zero;
            _coast = 0f;
            _rise = -1f;
            if (_placed) Place(_hero, Own());
            Clear();
        }

        // ---------- Control handed back ----------

        private static void OnRegainControl(On.HeroController.orig_RegainControl orig, HeroController self)
        {
            bool had = self.controlReqlinquished;
            string move = _move ?? "Ability";
            orig(self);
            if (had && !self.controlReqlinquished) BrakeLog.ControlBack(self);
            if (_phase == Phase.Casting && !self.controlReqlinquished && Launch.Active && !Interrupted(self))
            {
                Resume(self);
                BrakeLog.After(move, DashSum.LaunchVelocity(self));
            }
            if (!self.controlReqlinquished) Clear();
        }

        private static void Resume(HeroController hero)
        {
            HeroControllerStates s = hero.cState;
            if (_push != Vector2.zero && _pushLeft >= 1f)
            {
                if (_angled)
                {
                    AngledLaunch.Resume(_push, _pushLeft);
                }
                else
                {
                    s.recoilingRight = _push.x > 0f;
                    s.recoilingLeft = _push.x < 0f;
                    RecoilLarge.SetValue(hero, false);
                    RecoilSteps.SetValue(hero, Mathf.Max(0, Mathf.FloorToInt(hero.RECOIL_HOR_STEPS - _pushLeft)));
                    hero.RECOIL_HOR_VELOCITY = Mathf.Abs(_push.x);
                }
            }
            else if (_coast != 0f)
            {
                Glide.Coast(Mathf.Abs(_coast), _coast > 0f ? 1 : -1);
            }

            if (_rise >= 0f && _rise < hero.BOUNCE_TIME)
            {
                s.bouncing = true;
                BounceTimer.SetValue(hero, _rise);
            }
            UnsteadyBodyMod.Verbose($"Cast over, launch resumes: push {_push} for {_pushLeft} steps, coast {_coast}, rise {_rise}");
        }

        // ---------- Helpers ----------

        /// <summary>The spell or nail art in progress, for the log; null if there isn't one.</summary>
        internal static string MoveName(HeroController hero)
        {
            FindParts(hero);
            string spell = hero.spellControl != null ? hero.spellControl.ActiveStateName : null;
            if (!string.IsNullOrEmpty(spell))
            {
                if (spell.Contains("Fireball")) return "Fireball";
                if (spell.Contains("Scream")) return "Shriek";
                if (spell.Contains("Quake") || spell.StartsWith("Q1") || spell.StartsWith("Q2")) return "Dive";
            }
            string art = _arts != null ? _arts.ActiveStateName : null;
            if (!string.IsNullOrEmpty(art))
            {
                if (art.Contains("Cyclone") || art.StartsWith("Cyc ")) return "Cyclone Slash";
                if (art.Contains("G Slash")) return "Great Slash";
                if (art.Contains("Dash Slash") || art.Contains("DSlash") || art.Contains("D Slash")) return "Dash Slash";
            }
            return null;
        }

        private static string OtherName(HeroController hero) =>
            $"Something that took control (spells: {hero.spellControl?.ActiveStateName}, nail arts: {_arts?.ActiveStateName})";

        private static bool Interrupted(HeroController hero)
        {
            HeroControllerStates s = hero.cState;
            return s.transitioning || s.recoiling || s.recoilFrozen || s.dead || s.hazardDeath || s.hazardRespawning
                || GameManager.instance == null || GameManager.instance.gameState != GameState.PLAYING;
        }

        private static bool FindParts(HeroController hero)
        {
            if (hero != _hero)
            {
                _hero = hero;
                _body = hero.GetComponent<Rigidbody2D>();
                _collider = hero.GetComponent<Collider2D>();
                _arts = null;
                foreach (PlayMakerFSM fsm in hero.GetComponents<PlayMakerFSM>())
                {
                    if (fsm.FsmName == "Nail Arts") _arts = fsm;
                }
            }
            return _body != null && _collider != null;
        }

        private static bool Has(string state, string[] words)
        {
            if (string.IsNullOrEmpty(state)) return false;
            foreach (string word in words)
            {
                if (state.Contains(word)) return true;
            }
            return false;
        }

        // Solid ground right next to them on that side.
        private static bool Blocked(Vector2 direction, float within = 0.15f)
        {
            Bounds b = _collider.bounds;
            return Physics2D.BoxCast(b.center, (Vector2)b.size * 0.9f, 0f, direction, within, TerrainMask).collider != null;
        }

        // Looks a step ahead, so a dive that's still rising never bumps its head: the
        // sudden stop would count as landing.
        private static bool CeilingAhead() =>
            Blocked(Vector2.up, 0.15f + (_placed ? Mathf.Max(0f, _total.y) * Time.fixedDeltaTime : 0f));

        // Takes out the part of the launch that would carry them through a side or top
        // exit this step.
        private static Vector2 StopShortOfExit(Vector2 own, Vector2 launch)
        {
            if (launch == Vector2.zero) return launch;
            Vector2 path = own + launch;
            float speed = path.magnitude;
            if (speed < 0.01f) return launch;

            Bounds b = _collider.bounds;
            int count = Physics2D.BoxCast(b.center, (Vector2)b.size, 0f, path / speed, Everything, Hits, speed * Time.fixedDeltaTime + 0.3f);
            for (int i = 0; i < count; i++)
            {
                if (Hits[i].collider == null) continue;
                TransitionPoint gate = Hits[i].collider.GetComponent<TransitionPoint>();
                if (gate == null || gate.isADoor || string.IsNullOrEmpty(gate.targetScene)) continue;

                GatePosition side = gate.GetGatePosition();
                if (side == GatePosition.left || side == GatePosition.right) launch.x = 0f;
                else if (side == GatePosition.top) launch.y = Mathf.Min(launch.y, 0f);
            }
            return launch;
        }
    }
}
