# Alternative Special Effects

A Sea Power mod (BepInEx + RATS Keel or Anchor Chain) that collects the special effects of the 3D picture in one place and makes them tunable.

**Source code:** [rgreat/SeaPower.AlternativeSpecialEffects](https://github.com/rgreat/SeaPower.AlternativeSpecialEffects) - the mod's release repository: full source code and the released builds.

## Features

**Lights**
- Muzzle flash of guns, CIWS and machine guns; flash where a shell hits; light that follows a missile booster after launch.
- One master switch of the flashes and the fire light changes above (Lights tab, "Custom Lights and flashes", on by default): off = the mod adds no light and changes none, the fire light is as in the game, and the other options of the tab are hidden.
- One master switch of the fire and smoke changes (Fires and Smoke tab, "Custom Fire and smoke", on by default): off = the ship fire and smoke are as in the game (ships spawned earlier keep their extra fire points until a restart) and the other options of the tab are hidden. The same for the funnel smoke (Funnel Smoke tab, "Custom Funnel smoke", formerly "Funnel smoke by engine type"): off = as in the game, the rest of the tab is hidden.
- The fixes (machine gun tracers and sound, tracer angle, shell arc and speed, hit sound, colour grading without the depth mask, sinking bubbles stop) are on their own tab, Fixes, with a master switch "Custom Fixes" (first row, on by default; off = all as in the game, the rest of the tab is hidden). The Guns tab has no pages: under "Custom gun hit effects" (renamed from "Spectacular gun hit effects") go the hit effect groups at once.
- Fire light on ships: brighter and flickering by the strength of the fire. Flashes and fire light are dimmed by day; one light has a brightness ceiling and all the lights near the camera (flashes, fire light, the game's own) share a total limit, so the glare does not turn pink or green.

**Fires and sinking**
- Fire and smoke points by the ship's length, measured from its 3D model (1 / 2 / 3 / 5 instead of the game's three), each showing its own section's fire. The points sit on the ship's deck, placed by its actual hull geometry - the same deck-point algorithm as Alternative Damage Model (a shared kit file, not duplicated); ships whose hull gives no exact deck points keep the game's own ini points (the points are set as soon as the ship's hull is loaded, a moment after the spawn; the trace line marks every ship with ', deck points' or ', ini points').
- The look of a fire by its strength (small / moderate / severe thresholds and smoke opacity are settings).
- Funnel smoke of ships by engine type and load (Diesel, Steam, GasTurbine, Nuclear, Combined groups; each has its own editable density, lightness (black to white), thickness and duration from idle to full power; any single ship (Ships tab) or country (Countries tab) can get its own multipliers; `funnel_groups.txt` forces a ship into another group). A change of the engine mode affects only the new particles.
- Columns of smoke of one ship overlap in the right order, and smoke and clouds overlap in the right order too; the smoke does not change its colour sharply at the horizon.
- Neighbouring fires of one ship animate differently (each has its own random seed).
- Density of fire and smoke: a multiplier of the emitted particles.
- Ship fire smoke lasts longer before it thins out (the smoke part of the animation is 5x slower by default, a setting; the flames keep the game's speed; late sprites grow and fade).
- The sinking-bubbles effect of a wreck stops after N minutes of game time (also after a saved game is loaded).
- The 3D explosion of an exploding magazine follows the power of the blast set by Alternative Damage Model (medium / large / the ammunition ship's explosion) and has a sound and its own size setting; the smallest magazines (machine guns and the like) get a smaller medium explosion, by the power (Other tab, "Scale small magazine blasts"); magazines that explode one after another in one place of a ship (within 0.5 s, 30 m) make one common explosion of the summed power (Other tab, "Merge chained explosions"); the Debug tab can play any explosion effect at the selected ship.

**Guns and view**
- Machine gun burst and sound-loop fixes, gun hit sound fix.
- Gun tracers at the angle of the real path: the shell's vertical angle follows the game's own flight calculation from the moment of the shot and then the step it really makes (the game uses the barrel's angle for its first half second).
- Gun shells on the arc of the fire table (on by default): far shots no longer climb twice as high as the game's own ballistics say and then drop steeply; the hit point and the flight time stay the same.
- Gun shells at the speed of the fire table (on by default, works with the previous one): fast at first, slower toward the target, as the air drag does it.
- Targets of other sides that are not seen visually are not drawn in 3D, with their wakes (fading out by themselves) and sonar cables. The camera does not centre on or follow them and returns to the selected one when it becomes visible (off by default). Submarines are included only with a separate option (also off).
- More visible gun hit effects (10 classes by shell size, with their own effects and sizes, set in the window). Shells in flight get a shape, colour and size by the same classes (so big guns look different from small ones). Blinking red lights on life rafts (each switch works at once).

**Experimental (Particles tab)**
- High Quality Particles Ordering (SLOW!, off by default): the sprites of fire columns, funnel smoke, hit effects and splashes are baked and drawn in one stream sorted from far to near by the mod, instead of the game's sorting per effect. Sub-options: regroup by material (fewer draw calls), water splashes in the stream (upright and stretched sprites, joined to the nearest ship; the large flat ring stays with the game), blocks by ship (a sort per ship, blocks that overlap on the screen are joined), the distance beyond which the game draws the effects itself (1000 m).
- Fireballs of explosions are always drawn above the smoke columns.

## Settings

A settings button in the main menu (under Mod Manager) and in the pause menu (Esc, under Options) opens the settings window. With several Alternative mods installed there is one **Alternative Mods** button; it opens the window of the mod used last, and the row of the mods at the top of the window switches between them. The language is one drop-down for all of them.
The file is `Sea Power_Data/StreamingAssets/user/AlternativeSpecialEffects/AlternativeSpecialEffects.cfg`. On the first start the values of the same options are taken from the old
Alternative Weapons Control and Alternative Damage Model settings.

## Compatibility

- Supports Sea Power 0.9.2 (0.9.0 and later).
- Loaders: RATS Keel or Anchor Chain.
- Can be switched on/off in the game's Mods menu.

## Install

1. Subscribe to [RATS Keel](https://steamcommunity.com/workshop/filedetails/?id=3835527459) or [Anchor Chain](https://steamcommunity.com/workshop/filedetails/?id=3380210757) and follow instructions on mods page.
2. Subscribe to this mod (or copy the contents of `Release` to `Sea Power_Data/StreamingAssets/AlternativeSpecialEffects/`).
3. Start **Sea Power**.
4. Enable the mod in the game's **Mod Manager** and press the **Apply** button.

Source: https://github.com/rgreat/SeaPower.AlternativeSpecialEffects
