# Developing Unsteady Body

## Building

1. Install the Modding API with Lumafly **before** building. The project
   compiles against the Modding API's `Assembly-CSharp.dll` and
   `MMHOOK_Assembly-CSharp.dll`.
2. Open `UnsteadyBody.csproj` and set `GameDir` to your Hollow Knight folder.
3. Run `dotnet build -c Release`.

The build copies `UnsteadyBody.dll` into
`hollow_knight_Data/Managed/Mods/Unsteady Body/` automatically. The charm icon
(`Resources/UnsteadyBody.png`) is built into the DLL, so the DLL is the only
file the mod needs.

## Logging

With **Detailed Logging** on (in the mod's options), `ModLog.txt` gets
step-by-step details: each launch's room-exit catches, momentum carries, flips
and what they updated, the charm menu's state when a flip is refused, the
language picked up, and more. Off, the log only says what the mod found at
start-up (the icon, ItemChanger) and anything that went wrong.

**Checking the Emergency Brake in the log.** Speeds are (sideways, up); running
is 8.3 and a dash is 20.

- **Brake on:** each ability used during a launch gets a result about half a
  second after it ends. `BRAKE PASS` means the launch never came back and the
  Knight wasn't moving faster than they can by themselves. `BRAKE FAIL` says
  what was still moving them. A "Brake check ended early" line means another
  launch, ability, hit or room change got in the way, so try that one again.
- **Brake off:** `Brake off:` lines show the ability's own speed, the launch's
  speed and the total, then what's left of the launch afterwards.
- **Control:** `Control back … s after …` for every spell and nail art, or
  `CONTROL FAIL` if one keeps it for 10 seconds.
- "There was nothing to stop" means the launch had run out just before.

To see these on screen while playing, set `ShowDebugLogInGame` to `true` in
`ModdingApi.GlobalSettings.json`, in the game's save folder.

## Settings file

These are on by default and aren't in the options menu, to keep it short. They
can be turned off in the mod's global settings file
(`UnsteadyBodyMod.GlobalSettings.json`, next to the game's save files), with
the game closed:

| Setting | Default | What it does |
|---|---|---|
| `PogoLaunch` | `true` | Downward strikes send them skywards. |
| `UpwardSlam` | `true` | Upward strikes in the air drop them. |
| `Sounds` | `true` | The launch whoosh, the impact thud and any other sounds the mod plays. |
| `TrackerBubble` | `true` | The off-screen bubble. |

In the same file, Horsepower is `Strength` and Cruise Control is
`CarryMomentum`: the names from before the menu's were changed, kept so players
don't lose their settings.

## Translations

All player-facing text is in `Strings.cs`, one table per language, using the
game's language codes. Anything missing in a language falls back to English.
The options menu always uses the English entries (the Modding API builds it
once, in a font without Chinese, Japanese or Korean characters); its
translations are kept in the table in case that changes.

## Test plan

Run on the exact build being released, with a fresh save unless noted.

**High risk** (must pass before every release):

1. **Buying it.** Salubra sells Steady Body with its usual icon and description,
   plus the hint "Some say it does the very opposite when turned over."
2. **Turning it over.** At a bench, select the charm: "(Dream Nail) Destabilize"
   appears at the bottom left of the description box. Press it. The charm flips;
   its name, description and icon change in the charm grid, the details panel
   and the equipped row; the prompt reads "Stabilize". Flip it back.
   Selecting an empty notch or another charm shows no prompt and doesn't flip.
3. **It stays turned over.** Save & Quit and reload: the charm is still the side
   you left it. A different save file is unaffected.
4. **Launching.** Unsteady side up and equipped: sideways strikes throw them
   backwards on the ground and in the air; downward strikes launch them
   skywards and stop at ceilings; upward strikes in the air drop them. Steady
   side up, or unequipped, everything is vanilla.
5. **Room exits at top speed.** Horsepower Ludicrous, Speed Limit Off: 4x.
   Fly out through a left, right, top and bottom exit. Each one loads the next
   room; they never fall forever or lands in the wrong place after a hazard
   respawn.
6. **Randomizer.** In a Randomizer 4 seed, pick up the charm from a randomized
   location: the pop-up shows the right icon for its side, and it can be
   turned over at a bench.
7. **Custom Knight.** With a skin applied, the charm shows the Unsteady icon in
   every place from step 2, including after reopening the menu.

**Medium risk:**

8. **Cruise Control** (option on). A launch still going at an exit continues
   into the next room from the side, top and bottom. Boss arenas that lock you
   in (False Knight) still lock.
9. **Tracker bubble.** Launch far off screen: the bubble shows them live, points
   the right way and shrinks with distance. It disappears when they're back.
10. **Sounds.** A whoosh on launch, a thud on impact with a wall, floor or
    ceiling.
11. **Another language.** Switch the game to one non-English language: the
    charm text and the Destabilize/Stabilize prompt are translated and the
    prompt still lines up with the game's own.
12. **Steady side up is off.** With the charm steady side up, strikes, pogos,
    dashes, spells and nail arts all play as in the base game. There's no on/off
    switch for the mod, in its options or in the Mods list.
13. **Nail art charge through a launch.** Hold a full nail art charge, then get
    launched sideways (a Fungal Wastes mushroom, or a sideways strike). The
    charged ring stays up with no repeated flash or sound, and the art fires on
    release.
14. **Emergency Brake on** (the default). Launch, then dash, either way: the dash is
    its normal speed and the launch is gone afterwards. The same for a dash out
    of a pogo, each spell, each nail art and Monarch Wings. The wings also open
    during a pogo's rise, which the base game doesn't allow. With no brake used,
    launches go as far as before. With Detailed Logging on, each one logs `BRAKE
    PASS`. (Nail arts charge too slowly to catch most launches: use a Ludicrous
    pogo with the Speed Limit on, and Nailmaster's Glory.)
15. **Emergency Brake off: dashing.** Against a sideways launch, on Comical or
    above: it slows them down, and the launch doesn't snap back to full speed
    when the dash ends. (On Wobbly, a dash stops it.) With a launch: faster, then
    back to launch speed. Sideways out of a pogo: diagonal, still rising.
16. **Emergency Brake off: spells and nail arts.** A dive goes diagonal and stops
    dead where it lands; a shriek, fireball or nail art happens on the way past,
    and the launch carries on after. A dive during an Absurd or Ludicrous pogo
    climbs, then falls, and only makes its shockwave on the ground. Focus,
    benches and conversations still end a launch. Control comes back every time.
17. **Emergency Brake off: casting into a room exit.** A shriek or dive carried
    into a side or top exit stops just short of it and finishes; the next room
    loads normally. A dive through a floor exit still lands in the room below.
18. **The menu and settings.** Five options: Horsepower, Speed Limit, Emergency
    Brake, Cruise Control and Detailed Logging. With a settings file from v0.1.1,
    everything keeps its value, including Pogo launch or Upward slam if they were
    off, and Emergency Brake is on.
19. **Quiet log.** With Detailed Logging off, a few minutes of play adds almost
    nothing to `ModLog.txt`.

<details>
<summary><b>Spoilers: the hidden interaction</b></summary>

With Unsteady Body (Unsteady side up) **and Heavy Blow** both equipped:

20. A low Geiger-counter crackle plays, and a green glow sits at the Knight's
    nail, flickering with each click. It follows them through turning, wall
    clinging, lying down and the Challenge pose (moving to the drawn nail once
    it's out). It hides with them in cutscenes. With `Sounds` off in the
    settings file, the glow still flickers, silently.
21. A nail strike on an enemy sets off an explosion (larger than a jelly's),
    launching them along the true angle away from the enemy. Terrain strikes
    stay four-directional. A grounded upslash doesn't explode.
22. The explosion costs them a mask (two when overcharmed) without stopping their
    flight, with the game's damage flash and muffled sound; the Geiger clicks
    muffle too. A blast that would kill them does kill them normally.
23. Nearby enemies take nail damage and are pushed back harder at higher
    Horsepower settings.

</details>

## Releasing

1. Set the version in both `UnsteadyBodyMod.cs` (`GetVersion`) and
   `UnsteadyBody.csproj`, as four numbers (`0.2.0.0`).
2. Run the high-risk checks above on that build (and the spoiler checks if
   that code changed).
3. Create a GitHub release tagged `vX.Y.Z` with `UnsteadyBody.dll` zipped as
   `UnsteadyBody.zip`.
4. Open a pull request to [modlinks](https://github.com/hk-modding/modlinks)
   updating the mod's entry: the version, the release link and the zip's
   SHA256 (without the `sha256:` prefix).

## Source files

| File | What it does |
|---|---|
| `UnsteadyBodyMod.cs` | The mod: hooks, charm name and description, options menu. |
| `UnsteadyBodySettings.cs` | Options (global) and which side is up (per save). |
| `Strings.cs` | Every player-facing text, in all ten of the game's languages. |
| `Launch.cs` | Horsepower and Speed Limit presets; scales the game's recoil and pogo values. |
| `Glide.cs` | Lets a sideways launch coast to a stop in the air instead of stalling. |
| `DashSum.cs` | Emergency Brake for dashes: ends the launch, or adds the dash to it. |
| `WingBrake.cs` | Emergency Brake for Monarch Wings, including opening them during a pogo. |
| `CastDrift.cs` | Emergency Brake for spells and nail arts: ends the launch, or carries it on through them. |
| `BrakeLog.cs` | Detailed Logging's Emergency Brake checks: pass, fail, and the speeds added up. |
| `LaunchGuard.cs` | Catches room exits skipped at high speed; continuous collision during launches. |
| `Momentum.cs` | Cruise Control: continues an unfinished launch into the next room. |
| `LaunchSounds.cs` | The launch whoosh, impact thud and flip sound. |
| `TrackerBubble.cs` | The off-screen bubble with a live view of the Knight. |
| `CharmIcon.cs` | The Unsteady icon in menus, Salubra's shop, Custom Knight and ItemChanger. |
| `CharmFlipper.cs` | Turning the charm over at a bench. |
| `FlipPrompt.cs` | The Destabilize/Stabilize button prompt in the charm menu. |
| `JellyBlast.cs` | Spoiler: the Heavy Blow explosion and its damage to enemies. |
| `AngledLaunch.cs` | Spoiler: launching along the true angle away from a struck enemy. |
| `BlastHurtsKnight.cs` | Spoiler: the explosion's damage to the Knight, without knockback. |
| `GeigerCounter.cs` | Spoiler: the Geiger-counter clicks and their damage muffle. |
| `RadiationGlow.cs` | Spoiler: the glow at the Knight's nail. |
