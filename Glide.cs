using UnityEngine;

namespace UnsteadyBody
{
    /// <summary>
    /// When a sideways launch runs out in mid-air, the Knight coasts on instead of
    /// stopping dead.
    ///
    /// The game's recoil pushes them for a set number of physics steps, then hands
    /// sideways movement straight back to the controls. At normal recoil speeds
    /// that cut is invisible; at launch speeds they'd go from full flight to a
    /// standstill in one step, as if they'd hit an invisible wall. Instead, their
    /// speed carries on and fades away quickly, like air resistance, until it's
    /// back to running speed.
    ///
    /// The coast ends when they land, touch a wall, take a hit, are launched again, or the game takes control (room changes and the like).
    /// The controls still work throughout: if the controls would move the Knight faster in
    /// the same direction, the controls win.
    /// </summary>
    internal static class Glide
    {
        // How quickly the coast fades: speed halves every this many seconds.
        private const float HalfLife = 0.1f;

        private static float _speed;
        private static int _direction;

        internal static bool Active => _speed > 0f;

        /// <summary>Start coasting sideways at this speed (used when an angled launch runs out).</summary>
        internal static void Coast(float speed, int direction)
        {
            _speed = speed;
            _direction = direction;
        }

        internal static void Stop() => _speed = 0f;

        /// <summary>The coast's speed right now, signed; 0 when not coasting.</summary>
        internal static float Velocity => _speed * _direction;

        internal static void Hook() => On.HeroController.FixedUpdate += OnFixedUpdate;

        private static void OnFixedUpdate(On.HeroController.orig_FixedUpdate orig, HeroController self)
        {
            HeroControllerStates s = self.cState;
            bool wasRecoiling = s.recoilingLeft || s.recoilingRight;
            int wasDirection = s.recoilingRight ? 1 : -1;

            orig(self);

            if (!Launch.Active)
            {
                _speed = 0f;
                AngledLaunch.Stop();
                DashSum.Stop();
                CastDrift.Clear();
                return;
            }

            // A spell or nail art has control: the launch carries on underneath it.
            CastDrift.AfterStep(self);

            // A pogo launch slows smoothly on the way up instead of holding one speed.
            ShapePogo(self);

            // An angled launch (Unsteady Body + Heavy Blow) drives them itself while it lasts.
            AngledLaunch.AfterStep(self);
            if (!AngledLaunch.Active) Coast(self, wasRecoiling, wasDirection);

            // Last, so it adds up everything above: a dash and any launch together.
            Rigidbody2D body = self.GetComponent<Rigidbody2D>();
            if (body == null) return;
            DashSum.AfterStep(self, body);
            BrakeLog.AfterStep(self, body);
        }

        private static void Coast(HeroController self, bool wasRecoiling, int wasDirection)
        {
            HeroControllerStates s = self.cState;

            // A sideways launch just ran out: start coasting if they're in the air.
            if (wasRecoiling && !s.recoilingLeft && !s.recoilingRight && !s.onGround && !s.touchingWall)
            {
                _speed = Mathf.Abs(self.RECOIL_HOR_VELOCITY);
                _direction = wasDirection;
            }

            if (_speed <= 0f) return;

            if (s.onGround || s.touchingWall || s.wallSliding || s.backDashing || s.superDashing
                || s.recoilingLeft || s.recoilingRight || s.recoiling || s.transitioning || s.hazardRespawning
                || self.controlReqlinquished)
            {
                _speed = 0f;
                return;
            }

            _speed *= Mathf.Pow(0.5f, Time.fixedDeltaTime / HalfLife);
            if (_speed < self.RUN_SPEED)
            {
                _speed = 0f;
                return;
            }

            if (s.dashing) return; // DashSum adds it to the dash

            Rigidbody2D body = self.GetComponent<Rigidbody2D>();
            if (body == null) return;

            // The controls set their speed during the game's own step; keep whichever
            // is faster in the coasting direction.
            float steered = body.velocity.x;
            if (steered * _direction < _speed)
            {
                body.velocity = new Vector2(_direction * _speed, body.velocity.y);
            }
        }

        private static readonly System.Reflection.FieldInfo BounceTimer =
            typeof(HeroController).GetField("bounceTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // The game holds the Knight at BOUNCE_VELOCITY for BOUNCE_TIME while bouncing,
        // and ends the bounce itself on a ceiling or a hit. This only changes the speed
        // it holds them at, using its own timer. (During a dash, DashSum does it.)
        private static void ShapePogo(HeroController self)
        {
            HeroControllerStates c = self.cState;
            if (!c.bouncing || !UnsteadyBodyMod.Settings.PogoLaunch || BounceTimer == null) return;
            // A dash carried them into a wall and they caught it: that's the end of the rise.
            if (c.wallSliding)
            {
                c.bouncing = false;
                BounceTimer.SetValue(self, 0f);
                return;
            }
            // Anything else moving them (a double jump, a hit) wins; DashSum handles dashes.
            if (c.doubleJumping || c.dashing || c.backDashing || c.superDashing
                || c.recoiling || c.transitioning || self.controlReqlinquished) return;
            Rigidbody2D body = self.GetComponent<Rigidbody2D>();
            if (body == null) return;
            float elapsed = (float)BounceTimer.GetValue(self);
            body.velocity = new Vector2(body.velocity.x, Launch.PogoSpeedAt(self, elapsed));
        }
    }
}
