using UnityEngine;

namespace UnsteadyBody
{
    /// <summary>
    /// Emergency Brake for Monarch Wings: with it on, a double jump ends the launch, and
    /// what's left is the double jump itself.
    ///
    /// The game doesn't let the wings open while the Knight is bouncing upwards, which a
    /// pogo launch is from start to peak. So while one is going, and only with the
    /// brake on, the bounce doesn't count against them. Every other reason the game has
    /// to refuse (already used, attacking, on the ground and so on) still does.
    ///
    /// With the brake off, this does nothing: the wings add their lift to a sideways
    /// launch, as the game does by itself, and stay shut during a pogo's rise.
    /// </summary>
    internal static class WingBrake
    {
        internal static void Hook()
        {
            On.HeroController.CanDoubleJump += OnCanDoubleJump;
            On.HeroController.DoDoubleJump += OnDoDoubleJump;
        }

        private static bool Braking => Launch.Active && UnsteadyBodyMod.Settings.EmergencyBrake;

        private static bool OnCanDoubleJump(On.HeroController.orig_CanDoubleJump orig, HeroController self)
        {
            bool allowed = orig(self);
            if (allowed || !Braking || !self.cState.bouncing || !UnsteadyBodyMod.Settings.PogoLaunch) return allowed;

            self.cState.bouncing = false;
            try { return orig(self); }
            finally { self.cState.bouncing = true; }
        }

        private static void OnDoDoubleJump(On.HeroController.orig_DoDoubleJump orig, HeroController self)
        {
            if (Launch.Active) BrakeLog.AbilityStarted(self, BrakeLog.Wings);
            Vector2 launch = Launch.Active ? DashSum.LaunchVelocity(self) : Vector2.zero;
            orig(self);
            if (launch == Vector2.zero) return;

            Rigidbody2D body = self.GetComponent<Rigidbody2D>();
            if (!Braking)
            {
                BrakeLog.Summed(BrakeLog.Wings, new Vector2(0f, BrakeLog.WingSpeed(self)), launch);
                return;
            }

            DashSum.EndLaunch(self);

            // The wings take a few steps to start lifting, and until then the Knight
            // keeps the speed they had. Without this, that would be the launch's.
            if (body != null)
            {
                body.velocity = new Vector2(launch.x != 0f ? 0f : body.velocity.x, launch.y != 0f ? 0f : body.velocity.y);
            }
            BrakeLog.Stopped(BrakeLog.Wings, launch);
        }
    }
}
