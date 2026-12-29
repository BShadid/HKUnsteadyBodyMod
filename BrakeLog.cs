using System.Collections.Generic;
using UnityEngine;

namespace UnsteadyBody
{
    /// <summary>
    /// Detailed Logging for what a dash, Monarch Wings, a spell or a nail art does to a
    /// launch, so it can be checked in ModLog.txt instead of by eye.
    ///
    /// With Emergency Brake on, it notes the launch an ability cut into, then watches
    /// the Knight until half a second after the ability is over. If no launch comes
    /// back and they aren't moving faster than they can by themselves, it logs BRAKE
    /// PASS, otherwise BRAKE FAIL and why. With the brake off, it logs the sum: the
    /// ability's own speed, the launch's, and the total.
    ///
    /// Speeds are (sideways, up), in the game's units a second: running is 8.3 and a
    /// dash is 20. It only reads; nothing here changes how the Knight moves.
    /// </summary>
    internal static class BrakeLog
    {
        // How long to keep watching after the ability ends.
        private const float WatchSeconds = 0.5f;

        // Faster than they can move sideways by themselves (Sprintmaster and
        // Dashmaster together give 11.5).
        private const float TooFast = 13f;

        // Faster upwards than they can move without a jump or a launch (stepping up a
        // small ledge gives them a nudge).
        private const float TooFastUp = 8f;

        // The game leaves them at dash speed for a step after a dash, so give an
        // ability's own speed this long to clear.
        private const float SettleSeconds = 0.05f;

        // Longer than any ability should keep control.
        private const float LostControlSeconds = 10f;

        // An ability this soon after a launch ran out gets a note, since it looks the
        // same as a launch being stopped.
        private const float RecentSeconds = 0.75f;

        private static bool On => UnsteadyBodyMod.Settings.DetailedLogging;

        private static bool _watching;
        private static string _ability;
        private static Vector2 _launch;
        private static bool _over;        // the ability has ended
        private static bool _jumped;
        private static bool _wallJumped;
        private static float _started;
        private static float _ended;
        private static float _topSide;
        private static float _topUp;

        private static float _lastLaunched = -100f; // when a launch was last moving them
        private static float _controlTaken = -1f;   // when an ability took control, or -1
        private static bool _warnedControl;

        /// <summary>A new launch: whatever was being watched can't be judged past this point.</summary>
        internal static void LaunchStarted()
        {
            if (_watching) Finish("ended early, launched again", false);
        }

        /// <summary>Emergency Brake on: an ability has just ended this launch.</summary>
        internal static void Stopped(string ability, Vector2 launch)
        {
            if (!On || launch == Vector2.zero) return;
            if (_watching) Finish("ended early, another ability", false);

            _watching = true;
            _ability = ability;
            _launch = launch;
            _over = false;
            _jumped = false;
            _wallJumped = false;
            _started = Time.time;
            _topSide = 0f;
            _topUp = 0f;
            _lastLaunched = -100f;
            UnsteadyBodyMod.Verbose($"Brake on: {ability} during a launch of {Show(launch)}. Checking that it stops...");
        }

        /// <summary>Emergency Brake off: an ability's speed and the launch's, added together.</summary>
        internal static void Summed(string ability, Vector2 own, Vector2 launch)
        {
            if (On) UnsteadyBodyMod.Verbose($"Brake off: {ability} {Show(own)} + launch {Show(launch)} = {Show(own + launch)}");
        }

        /// <summary>Emergency Brake off: what the launch is once the ability is over.</summary>
        internal static void After(string ability, Vector2 launch)
        {
            if (On) UnsteadyBodyMod.Verbose($"Brake off: {ability} over, launch is now {(launch == Vector2.zero ? "finished" : Show(launch))}");
        }

        /// <summary>Emergency Brake off: the launch ended by itself during an ability.</summary>
        internal static void RanOut(string ability)
        {
            if (On) UnsteadyBodyMod.Verbose($"Brake off: the launch ran out during {ability}");
        }

        /// <summary>A dash or the wings, about to happen: notes it if they came just too late to stop anything.</summary>
        internal static void AbilityStarted(HeroController hero, string ability)
        {
            if (On && !_watching && DashSum.LaunchVelocity(hero) == Vector2.zero) NoteTooLate(ability);
        }

        internal const string Wings = "Monarch Wings";

        /// <summary>How fast the wings lift them (the game uses a tenth more than a jump).</summary>
        internal static float WingSpeed(HeroController hero) => hero.JUMP_SPEED * 1.1f;

        internal static void ControlTaken(HeroController hero)
        {
            _controlTaken = Time.time;
            _warnedControl = false;
        }

        internal static void ControlBack(HeroController hero)
        {
            float taken = _controlTaken;
            _controlTaken = -1f;
            if (On && _named != null && taken >= 0f) UnsteadyBodyMod.Verbose($"Control back {Time.time - taken:0.00} s after {_named} began");
            _named = null;
        }

        private static string _named; // the ability that has control, once it's recognised

        private static void NoteTooLate(string ability)
        {
            float ago = Time.time - _lastLaunched;
            if (ago < RecentSeconds) UnsteadyBodyMod.Verbose($"{ability} came {ago:0.00} s after the last launch had already run out, so there was nothing to stop");
            _lastLaunched = -100f;
        }

        /// <summary>Called after every physics step for the Knight.</summary>
        internal static void AfterStep(HeroController hero, Rigidbody2D body)
        {
            if (!On)
            {
                _watching = false;
                return;
            }

            HeroControllerStates s = hero.cState;
            Vector2 launch = DashSum.LaunchVelocity(hero);
            if (launch != Vector2.zero || CastDrift.Active) _lastLaunched = Time.time;

            // Name the ability as soon as its machine shows which one it is.
            if (hero.controlReqlinquished && _controlTaken >= 0f)
            {
                string name = CastDrift.MoveName(hero);
                if (name != null)
                {
                    if (_named == null && !_watching && launch == Vector2.zero && !CastDrift.Active) NoteTooLate(name);
                    _named = name;
                    if (_watching && !_over) _ability = name;
                }
                if (_named != null && !_warnedControl && Time.time - _controlTaken > LostControlSeconds)
                {
                    _warnedControl = true;
                    UnsteadyBodyMod.Verbose($"CONTROL FAIL: {_named} still has control after {LostControlSeconds:0} s");
                }
            }

            if (!_watching) return;

            if (s.recoiling || s.recoilFrozen || s.transitioning || s.dead || s.hazardDeath || s.hazardRespawning)
            {
                Finish("ended early, a hit or a room change", false);
                return;
            }

            if (launch != Vector2.zero || CastDrift.Active)
            {
                Finish($"the launch came back at {Show(launch)}", true);
                return;
            }

            bool busy = s.dashing || s.backDashing || s.superDashing || hero.controlReqlinquished;
            if (busy)
            {
                // Its own movement: nothing to judge yet. A second ability in the
                // watched half second just makes the wait longer.
                _over = false;
                return;
            }
            if (!_over)
            {
                _over = true;
                _ended = Time.time;
            }

            if (Time.time - _ended < SettleSeconds) return;

            // A jump explains upward speed, and a jump off a wall explains sideways speed too.
            // Unless the wings are the ability being checked: then their own lift is allowed for.
            bool wings = _ability == Wings;
            if (s.jumping || (s.doubleJumping && !wings) || s.shroomBouncing) _jumped = true;
            if (s.wallSliding || (s.jumping && s.touchingWall)) _wallJumped = true;
            Vector2 v = body.velocity;
            if (!_wallJumped) _topSide = Mathf.Max(_topSide, Mathf.Abs(v.x));
            if (!_jumped) _topUp = Mathf.Max(_topUp, v.y);

            if (_topSide > TooFast) Finish($"still moving sideways at {_topSide:0.0}", true);
            else if (_topUp > (wings ? WingSpeed(hero) + 2f : TooFastUp)) Finish($"still rising at {_topUp:0.0}", true);
            else if (Time.time - _ended >= WatchSeconds) Finish(null, false);
        }

        private static void Finish(string why, bool failed)
        {
            _watching = false;
            if (!On) return;

            string what = $"{_ability} into a launch of {Show(_launch)}";
            if (failed)
            {
                UnsteadyBodyMod.Verbose($"BRAKE FAIL: {what}: {why}");
                return;
            }

            string seen = _over
                ? $"top speed in the {Time.time - _ended:0.00} s after it: {_topSide:0.0} sideways, {_topUp:0.0} up{(_jumped || _wallJumped ? " (up to a jump or wall)" : "")}"
                : "it hadn't finished yet";
            UnsteadyBodyMod.Verbose(why == null ? $"BRAKE PASS: {what} stopped it; {seen}" : $"Brake check {why}: {what}; no launch speed so far; {seen}");
        }

        private static string Show(Vector2 v) => $"({v.x:0.0}, {v.y:0.0})";
    }
}
