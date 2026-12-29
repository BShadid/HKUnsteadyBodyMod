using System.Reflection;
using UnityEngine;

namespace UnsteadyBody
{
    /// <summary>
    /// Dashing during a launch. With Emergency Brake on (the default), a dash ends the
    /// launch. With it off, the two speeds are added together.
    ///
    /// The game's dash replaces the Knight's speed outright while the launch keeps
    /// counting down underneath, so a dash used to pause a launch, which then
    /// snapped back to full speed the moment the dash ended. Added up, both count at once:
    /// dashing with a launch is faster than either, dashing against it slows them
    /// down, and dashing sideways out of a pogo launch goes diagonal.
    ///
    /// What a dash cancels stays cancelled: they leave the dash at the speed they
    /// had during it, instead of getting the lost part of the launch back. A dash
    /// that beats the launch ends it. (To give it back instead, set DashSpendsLaunch
    /// to false.)
    /// </summary>
    internal static class DashSum
    {
        private const bool DashSpendsLaunch = true;

        private static readonly FieldInfo RecoilSteps = Private("recoilSteps");
        private static readonly FieldInfo RecoilLarge = Private("recoilLarge");
        private static readonly FieldInfo BounceTimer = Private("bounceTimer");

        private static FieldInfo Private(string name) =>
            typeof(HeroController).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);

        private static bool _summing;      // the last step was a dash with a launch added
        private static Vector2 _dash;      // the dash's own speed in that step
        private static bool _hadRecoil;    // that launch was a sideways one...
        private static int _recoilStep;    // ...and this far along

        internal static void Hook() => On.HeroController.HeroDash += OnHeroDash;

        internal static void Stop() => _summing = false;

        /// <summary>Applies what a dash that has just ended used up, if that hasn't been done yet.</summary>
        internal static void Finish(HeroController hero)
        {
            if (_summing && !hero.cState.dashing && DashSpendsLaunch) Spend(hero);
            _summing = false;
        }

        /// <summary>Ends whatever launch is in progress.</summary>
        internal static void EndLaunch(HeroController hero)
        {
            hero.cState.recoilingLeft = false;
            hero.cState.recoilingRight = false;
            RecoilSteps.SetValue(hero, 0);
            if (Rising(hero))
            {
                hero.cState.bouncing = false;
                BounceTimer.SetValue(hero, 0f);
            }
            Glide.Stop();
            AngledLaunch.Stop();
        }

        // Starting a dash cancels a pogo. With the brake on, it cancels the rest of the
        // launch too. With it off, put a pogo launch back where it was, so the rise
        // carries on through the dash.
        private static void OnHeroDash(On.HeroController.orig_HeroDash orig, HeroController self)
        {
            if (Launch.Active) BrakeLog.AbilityStarted(self, "Dash");

            if (Launch.Active && UnsteadyBodyMod.Settings.EmergencyBrake)
            {
                Vector2 launch = LaunchVelocity(self);
                orig(self);
                EndLaunch(self);
                BrakeLog.Stopped("Dash", launch);
                return;
            }

            bool rising = Launch.Active && Rising(self);
            float timer = rising ? (float)BounceTimer.GetValue(self) : 0f;

            orig(self);

            if (rising && self.cState.dashing)
            {
                self.cState.bouncing = true;
                BounceTimer.SetValue(self, timer);
            }
        }

        /// <summary>Called after the game's own physics step, once the launches have been updated.</summary>
        internal static void AfterStep(HeroController hero, Rigidbody2D body)
        {
            HeroControllerStates s = hero.cState;
            if (s.transitioning || s.recoiling || s.hazardRespawning || hero.controlReqlinquished)
            {
                _summing = false;
                return;
            }

            if (s.dashing)
            {
                Vector2 launch = LaunchVelocity(hero);
                if (launch == Vector2.zero) { _summing = false; return; }

                _dash = body.velocity;
                if (Rising(hero))
                {
                    // The game has just overwritten the dash's vertical speed with the pogo's.
                    _dash.y = hero.dashingDown ? -DashSpeed(hero) : 0f;
                }

                if (!_summing) BrakeLog.Summed("Dash", _dash, launch);
                _summing = true;
                _hadRecoil = s.recoilingLeft || s.recoilingRight;
                _recoilStep = _hadRecoil ? (int)RecoilSteps.GetValue(hero) : 0;
                body.velocity = _dash + launch;
                return;
            }

            if (!_summing) return;
            _summing = false;

            // The dash just ended.
            if (DashSpendsLaunch) Spend(hero);
            Vector2 left = LaunchVelocity(hero);
            BrakeLog.After("Dash", left);
            body.velocity = new Vector2(left.x != 0f ? left.x : _dash.x, left.y);
        }

        /// <summary>The speed every launch in progress is adding right now.</summary>
        internal static Vector2 LaunchVelocity(HeroController hero)
        {
            Vector2 v = new Vector2(RecoilVelocity(hero) + Glide.Velocity, 0f) + AngledLaunch.Velocity;
            if (Rising(hero)) v.y += Launch.PogoSpeedAt(hero, (float)BounceTimer.GetValue(hero));
            return v;
        }

        internal static float RecoilVelocity(HeroController hero)
        {
            HeroControllerStates s = hero.cState;
            if (!s.recoilingLeft && !s.recoilingRight) return 0f;
            float speed = (bool)RecoilLarge.GetValue(hero) ? hero.RECOIL_HOR_VELOCITY_LONG : hero.RECOIL_HOR_VELOCITY;
            return s.recoilingRight ? speed : -speed;
        }

        private static bool Rising(HeroController hero) => hero.cState.bouncing && UnsteadyBodyMod.Settings.PogoLaunch;

        private static float DashSpeed(HeroController hero) =>
            PlayerData.instance.equippedCharm_16 && hero.cState.shadowDashing ? hero.DASH_SPEED_SHARP : hero.DASH_SPEED;

        // Takes whatever the dash was working against out of the launch.
        private static void Spend(HeroController hero)
        {
            HeroControllerStates s = hero.cState;

            float recoil = RecoilVelocity(hero);
            // Only the launch they were dashing through, not one that started since.
            bool same = _hadRecoil && (int)RecoilSteps.GetValue(hero) >= _recoilStep;
            if (recoil != 0f && same && recoil * _dash.x < 0f)
            {
                float left = Reduced(hero, recoil, _dash.x);
                if (left == 0f)
                {
                    s.recoilingLeft = false;
                    s.recoilingRight = false;
                    RecoilSteps.SetValue(hero, 0);
                }
                else
                {
                    // Launch.Apply puts the full speed back for the next launch.
                    RecoilLarge.SetValue(hero, false);
                    hero.RECOIL_HOR_VELOCITY = Mathf.Abs(left);
                }
            }

            if (Glide.Velocity * _dash.x < 0f)
            {
                float left = Reduced(hero, Glide.Velocity, _dash.x);
                Glide.Coast(Mathf.Abs(left), left >= 0f ? 1 : -1);
            }

            Vector2 angled = AngledLaunch.Velocity;
            if (angled != Vector2.zero)
            {
                if (angled.x * _dash.x < 0f) angled.x = Reduced(hero, angled.x, _dash.x);
                if (angled.y > 0f && _dash.y < 0f) angled.y = Mathf.Max(0f, angled.y + _dash.y);
                AngledLaunch.Velocity = angled;
            }

            if (Rising(hero) && _dash.y < 0f && hero.BOUNCE_VELOCITY > 0f)
            {
                float left = Launch.PogoSpeedAt(hero, (float)BounceTimer.GetValue(hero)) + _dash.y;
                if (left <= 0f)
                {
                    s.bouncing = false;
                    BounceTimer.SetValue(hero, 0f);
                }
                else
                {
                    // The rise slows evenly, so a slower rise is just one further along.
                    BounceTimer.SetValue(hero, hero.BOUNCE_TIME * (1f - left / hero.BOUNCE_VELOCITY));
                }
            }
        }

        // What's left of a sideways launch after an opposing dash: nothing, once it's
        // slower than running.
        private static float Reduced(HeroController hero, float launch, float dash)
        {
            float left = launch + dash;
            return left * launch <= 0f || Mathf.Abs(left) < hero.RUN_SPEED ? 0f : left;
        }
    }
}
