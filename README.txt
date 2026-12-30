Dodge 1.1.1 (Peripeteia)
========================

Press the dodge key (V) and she does a quick side step. Press it again
and she does a dive roll.

SIDE STEP
- A fast step of about 4 m toward the direction you hold (A/D; W/S and
  diagonals work too). With no direction held, she steps toward the side
  she last moved toward.
- It starts fast and slows down at the end.

DIVE ROLL
- Press the dodge key again during the step, or just after it, and she
  dives into a roll of about 8 m.
- She pushes off, leaps head first at about hip height, catches the floor
  with her hands, rolls over her shoulders and comes back up through a
  crouch. Dodging backward does a backward roll.
- Jump as she gets up, or right after, to jump straight out of the roll.
  The jump keeps the roll's momentum. You can press jump early: from the
  moment her hands hit the floor, the press is remembered and used at the
  right moment.
- With Enhanced Combat AI (1.30.0 or newer), enemies hear the roll as far
  as sprinting: about 20 m on concrete. The side step is silent.

DOLPHIN DIVE
- Press the dodge key in the air (jumping or falling) and she dives
  forward head first with her arms out, then rolls when she lands.
- The movement keys pick the direction. Without them she dives the way
  she is already going.
- With Enhanced Combat AI (1.30.0 or newer), enemies hear her roll out of
  the dive from about 10 m.

LANDING ROLL
- Press the dodge key just before she hits the ground (in the last 0.3
  seconds) and she rolls out of a hard landing. That takes 20 damage off
  the fall. Falls hurt from about 9 m: with the roll she is unhurt up to
  about 15 m, and hurt half as much at 23 m.
- Pressing too early or hammering the key does not help. If she is
  diving already, press it again in time.
- With Enhanced Combat AI (1.30.0 or newer) the landing is quieter for
  enemies too: they hear it from about 10 m if she is unhurt, instead of
  20 m or more.

INVULNERABILITY
- Enemy bullets and melee hits miss her during the side step, the dive
  and the roll until she gets up. That goes for every melee weapon,
  bayonets and Iskander's sword too: a blow she has dodged is over.
  Explosions, fire and traps still hurt, and so do falls unless she rolls
  out of them in time.
- You can shorten it or turn it off in the settings.

LOOK AND SOUND
- Third person: the game has no dodge animations, so the mod poses her
  body. She leans into the step, dives into the roll and comes up through
  a crouch. With empty hands, her arms reach forward in the dive.
- First person: the camera rolls over with her. You can make it only
  tilt, or turn it off.
- Sounds play at the push-off and the landing, with a random one each
  time. They are built into the mod; no extra files needed.

Off an edge, her normal movement takes over and keeps the momentum.


REQUIREMENTS
------------
- Peripeteia (Steam, PC).
- BepInEx 6 bleeding edge, build 793, Unity IL2CPP x64 (the version the
  mod was tested with). The file is
      BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip
  from https://builds.bepinex.dev/projects/bepinex_be
  BepInEx 5 and the "Unity.Mono" versions do NOT work: the game is IL2CPP.


INSTALLATION
------------
1. Open the game folder: in Steam, right-click Peripeteia > Manage >
   Browse local files (the folder with Peripeteia.exe in it).
2. Extract the BepInEx zip into that folder. Next to Peripeteia.exe there
   is now a BepInEx folder, a dotnet folder, winhttp.dll and
   doorstop_config.ini.
3. Start the game once, wait for the main menu, then quit. The first start
   takes a few minutes and needs an internet connection: BepInEx downloads
   Unity's engine libraries once and builds the files mods need from them.
   After that it works offline. A black console window with BepInEx's log
   opens together with the game; that is normal.
4. Extract this mod's zip into the game folder too, so the mod ends up at
       Peripeteia\BepInEx\plugins\DodgeMod\DodgeMod.dll
5. Start the game. The console (and BepInEx\LogOutput.log) now shows
       Dodge 1.1.1 loaded - press V to dodge, again to roll, in the air
       to dolphin-dive.

Steam Deck / Linux (Proton): BepInEx only loads with this in the game's
launch options (Steam > right-click Peripeteia > Properties > General >
Launch options):
    WINEDLLOVERRIDES="winhttp=n,b" %command%

To hide the console window: in BepInEx\config\BepInEx.cfg, under
[Logging.Console], set Enabled = false.


SETTINGS
--------
The file BepInEx\config\community.peripeteia.dodge.cfg is created on the
first start (edit it while the game is closed):

[Dodge]
- Enabled             On/off. Default on.
- Key                 The dodge key. Default V. (Left Alt is the game's
                      Fluid Lean; the log warns if you pick one of the
                      game's keys.)
- StepDistance        How far a side step goes (metres). Default 4.
- StepTime            How long a side step takes (seconds). Default 0.32.
- RollDistance        How far the dive roll goes (metres). Default 8.
- RollTime            How long the roll takes, from the dive until she is
                      back on her feet (seconds). Default 0.8.
- RollWindow          A second press up to this many seconds after a side
                      step has ended still rolls. Default 0.2.
- Cooldown            Seconds after a dodge before the next one can start.
                      Default 0.4.
- Invulnerable        Bullets and melee hits miss her while dodging.
                      Default on.
- RollIFrames         How long the roll keeps her invulnerable, in seconds
                      from the dive (0 to 1.5). 1.5 = the whole roll,
                      0.62 = until she starts getting up, 0 = none.
                      Default 1.5.

[Dive]
- Enabled             The dolphin dive (dodge key in the air). Default on.
- Speed               How fast she flies forward (m/s, 4 to 16); faster
                      if she was already going faster. Default 15.
- Lift                How hard she springs up into the dive (m/s, 0 to
                      6). Default 0.
- IFrames             How long the dive keeps her invulnerable in the air
                      (seconds, 0 to 2). Default 2.
- LandingRoll         How much fall damage a landing roll takes off (0 to
                      100). 0 = off. Default 20.
- LandingWindow       How long before the ground the key has to be pressed
                      for it (seconds, 0.1 to 1). Default 0.3.

[Look]
- BodyPose            The dodge poses in third person. Default on.
- Lean                How far she leans into a side step (degrees).
                      Default 14.
- DiveHeight          How much higher her hips go at the top of the leap
                      (metres). Default 0.1.
- FirstPersonCamera   Roll = the camera rolls over with her, Tilt = it
                      only tilts and dips, Off = no camera effect.
                      Default Roll.
- CameraTilt          First person: how far the camera leans with a side
                      step (degrees). Default 5.

[Sound]
- Enabled             On/off. Default on.
- Volume              Loudness of the footstep sounds (0 to 1, 1 = like
                      her footsteps). Default 1.
- SidestepSounds      Use the mod's side step sounds (or your own from a
                      Sidestep folder). Off = her footsteps. Default on.
- SidestepVolume      Their loudness (0 to 1). Default 1.
- RollSounds          Use them for the roll's push-off too. Default on.
- RollVolume          Their loudness (0 to 1). Default 1.
- LandSounds          Use the mod's landing sounds (or your own from a
                      RollLand folder) when the roll hits the floor.
                      Off = her footstep. Default on.
- LandVolume          Their loudness (0 to 1). Default 1.
- LandEarlier         How many seconds before her hands touch the floor
                      the landing sound starts (0 to 0.35). Default 0.2.

With the Peripeteia Mod Configurator installed, the same settings are in
its menu and can be changed in-game.


UNINSTALL
---------
Delete the folder BepInEx\plugins\DodgeMod (and, if you like, the file
BepInEx\config\community.peripeteia.dodge.cfg).


CREDITS
-------
Dodge sounds: MADNESS: Project Nexus.


CHANGELOG
---------
1.8.7 - First public release (older numbering).
1.1.0 - Landing roll: press the dodge key just before a hard landing and it
hurts less.
- Enemies hear her roll on the ground and out of a dolphin dive if you use
Enhanced Combat AI.
1.1.1 - Fixed: enemies' bayonets and Iskander's sword still hit her in the
middle of a dodge. Now every melee weapon misses her.
