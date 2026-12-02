# Alternative Special Effects - notes for continuing the work (for Claude)

Repo: https://github.com/rgreat/SeaPower.AlternativeSpecialEffects. Same pattern as the other rgreat mods (BepInEx 5 + Harmony, started by Anchor Chain,
no compile-time dependency on the game's assemblies except Noesis/UnityEngine; game types are looked up by name, a missing name = warning + feature off).

- Binocular normal view (`[Optics] BinocularsNormalView / NormalViewDayOnly`, Optics.cs) MOVED to Alternative Game Interface (`[Camera] BinocularsNormalView / BinocularsNormalViewDayOnly`, BinocularView.cs).


## Как работать с этими заметками (для Claude: не раздувать контекст)
- Этот файл — только основное (сборка, правила, архитектура, подводные камни). **Не читать целиком чужие разделы**: подробная история функций — в `DEVNOTES-ARCHIVE.md`.
- Нужная тема: `grep -n "ключевое слово" DEVNOTES-ARCHIVE.md`, затем `sed -n 'N,Mp'` по номерам строк из индекса ниже (читать только этот раздел).
- Общий код окон настроек (SettingsKit/Hub, вкладки, поиск, Ctrl+C, язык) описан в `seapower.alternativebase/README.md`, не здесь.
- В чате: большие файлы только через `grep`/`sed -n`/`Read` с offset+limit; логи — `grep`/`tail`, не целиком; вывод команд ограничивать (`| cut -c1-200 | head`).
- Новые записи: основное — сюда (коротко); подробности и история отладки — в архив, в конец, отдельным разделом.


## Состояние релиза
- 2026-11-19: версия 1.6.0 подготовлена (csproj, PluginVersion, ChangeList.txt, ChangeList-1000.txt = текст Change Log для Steam, README). Не выложена в Steam, пока пользователь не скажет; не закоммичена.

## Индекс архива (строка в DEVNOTES-ARCHIVE.md — раздел; размер в символах)
- 3 — Sea Power 0.9.0 (distance-sound system) (864)
- 12 — Settings hub under R.A.T.S. Keel (3876)
- 21 — Performance review (1.4.0, from reading the code, not profiled) (1393)
- 29 — Leak review (1.4.0) (545)
- 32 — Beta 0.9.3-261116b check (1.5.0) (1011)
- 35 — Settings window: one-line tab strip and screenshots of the tabs (settings kit, after the last r (1129)
- 38 — Settings window frame and row editors (settings kit: SettingsKit.cs, after the last release) (2467)
- 46 — Switch between the mods' settings windows (after the last release) (1433)
- 52 — Tabs, search, revert (kit) (432)
- 56 — Ctrl+C copies the text under the mouse (kit) (764)
- 59 — One shared Language (hub + kit) (1056)
- 62 — Origin of the options: which old mod each option came from (migration by [Section] Key) (1436)
- 77 — Implementation notes: fire/smoke, funnel smoke, settings pages (the section was called "Planned (7226)

## Build in the sandbox
```
dotnet build -c Release -p:ManagedDir=/home/claude/seapower.gamefiles/Managed -p:BepInExCore=/home/claude/game/bepinex/BepInEx/core -p:AnchorChainDll=/home/claude/game/ac/AnchorChain.dll
```
`nuget.config` has an empty source list (no network). Decompiled game code: `/home/claude/game/decomp`. Check the decompilation before guessing a member.

## User preferences
Replies in Russian, short; no routine boilerplate, no "not tested" disclaimers; no commit/push/release without an explicit command; project source files change only
on the user's command; mod docs in English; one .cfg switch per feature; events/hooks instead of polling; the mod supports Sea Power 0.9.0 and newer only (no compatibility with older versions);
sizes in screen pixels; labels must fit their columns; the mod zip keeps the structure (Release/, src/, csproj, docs at the root).

## Source map
- `AsePlugin.cs` plugin: cfg binds, `Entries` (what the window loads/saves), Mods-menu tick (`ModState`), cfg file watcher, `WireModules`/`ApplySettings`, `TryPatch`.
- `AnchorChainEntry.cs` entry point + `ModState` (reads the tick from usersettings.ini [LoadOrder]).
- `SettingsHub.cs` the rgreat settings hub (protocol v1), THE SAME FILE in every rgreat mod; canonical copy here. One menu entry (main menu under Mod Manager, pause menu under Options) for the settings of all installed and ticked rgreat mods.
  The mods register in a registry in `AppDomain` data (BCL types only, shared between dlls): `Register(id, title, version, order, open, active)`; `Install(harmony, gameAssembly, trace, language)` hooks `MainMenuView` ctor and `PauseMenuViewModel.Initialise(list)`.
  The first mod's hook puts the button in (main menu: a Button named `rgreatSettings`; pause: the list noted in AppDomain data `rgreat.settings.v1.pause`), the others find it. One active mod: its own title, opens its window. Several: "Alternative Mods" opens a list (Popup).
  Order: 10 Game Interface, 20 Weapons Control, 30 Damage Model, 40 Special Effects. Do not change the protocol or the logic in one copy only: edit here, copy to the others.
- `SettingsWindow.cs` table-driven window (copy of AWC's; `Add(tab, group, key, label, unit, kind, step, min, max, gameDefault)`), `Loc.cs` texts (keys `set.* tabs.* grp.* lbl.* unit.* help.*`, `menu.button`), `Release/lang/*.ini` (AWC translations reused by key; the new keys are English except ru labels).
- `Migrate.cs` first start only (no cfg file yet): reads `user/AlternativeWeaponsControl/AlternativeWeaponsControl.cfg` and `user/AdvancedDamageControl/AlternativeDamageModel.cfg` (old folder name) / `user/AlternativeDamageControl/AlternativeDamageModel.cfg` (new name, wins) and sets the same [Section]/Key values.
- `Flash.cs` flashes, fire light, fire flicker; `EffectsGuns.cs` gun effect hooks; `FireSmoke.cs`; `HideUnseen.cs`; `BubblesOff.cs`; `R.cs` reflection helpers.
- `SettingsHub.Install` does not patch the menu classes at plugin start (their static constructors register Noesis properties too early: native crash of the Release build); it waits for the end of the load screen (`LoadScreen.ExecuteLoadScreen` iterator finished) and then patches, adding the button to an already built main menu.
- Smoke colour step at the horizon (brown over the sea, grey over the sky; also in the base game): the game's colour grading `AmplifyColorEffect` has a depth mask (`CameraManager.setAmplicyColorValues`, every frame: UseDepthMask = !overcast); transparent smoke has no depth, so its grading follows the depth behind it (sea near / sky = far plane). Found with the debug switches (tab Debug: camera effects off one by one; SSMS/Sun shafts, the shader's `_FogFadeFactor`, the sky meshes - queues 2100..2999 - and our smoke fade were ruled out). Fix `ColourGradingNoDepthMask` (default on): postfix sets UseDepthMask = false. Note: switching the component off and on also removed the step (its depth mask seems broken after a re-enable) - not used, it is an accident. The debug dump 'sky and late renderers' lists the sky meshes, late renderers and the camera's components.
- The settings window keeps the scroll offset across Apply (`_keepScroll`, put back for a few frames while the rebuilt window lays out).
- `SmokeDensityFactor`: done in `Prolong` (state per effect from the game's base values): `emission.rateOverTimeMultiplier` x factor on every system of the effect (flames included; bursts are not touched), `maxParticles` raised to fit; applies to burning ships at once.
- `FireSmoke.Prolong` (postfix of `CreateFireEffect`, and once a second from `Tick` for every fire effect of the ship) + `AseFireStretch` (src/FireStretch.cs): two stages of a fire particle's life. The fire system (root `shipfire_*`, sprites carry fire then smoke) stays EXACTLY as the game made it: start lifetime and every over-lifetime curve untouched, so the first `SmokeFireShare` (30%) of each particle's life is the game's (size, alpha, frames, velocity). A particle job (`IJobParticleSystem`, scheduled from `OnParticleUpdateJobScheduled` on the system's GameObject, i.e. by the engine after its own update - no polling) multiplies `inverseStartLifetimes` by 1/`SmokeLifetimeFactor` once, when `aliveTimePercent` passes the share: the lived share stays, so all curves continue from their value k times slower (no jump, the particle does not brake: each velocity value is held k times longer). A particle is stretched once: afterwards its 1/lifetime is below a cut between the game's range of 1/lifetime (from `main.startLifetime`) and the stretched range (geometric middle of the gap; with no gap, k <= max/min life, a short-lived particle may be stretched a few times until below). A custom data mark was tried and FAILED: the custom data module writes its curve into the stream every update, the mark was lost, particles were stretched every frame, froze at 30% and never died. Spread (`SmokeSpreadGrowth` 50%, `SmokeSpreadFade` 100%): slowed particles fly k times longer, so the column's sprites end far apart; over the slowed part of the life (u = share..1 - only slowed particles are there) the system's size curve is x M and the colourOverLifetime alpha x M^-fade, M = 1 + grow (r - 1), r = (share + (1-share) x k) / (share + (1-share) x), x = 0..1 through that part; the first part keeps the game's curves (keys copied), base curves kept once in the component, rebuilt only on a setting change. Frame time: a slowed particle is removed (aliveTimePercent = 100 in the job) once its opacity (game alpha x M^-fade) stays below 2% to the end of its life (computed per system on a setting change, traced as 'removed at N%'): the grown late sprites are big, nearly transparent and still drawn with the two-pass fire shader (fill rate). SmokeDensityFactor 2 doubles all of it; with SmokeSpreadGrowth the grown sprites already close the gaps, so density 1 may be enough. `maxParticles` x (share + (1-share)k) x density, rate x `SmokeDensityFactor`. Smoke-only systems (material name has "smoke") get start lifetime x k. HISTORY (do not repeat): re-timing the curves instead (frame + size warp) never matched the game - the size and the alpha of the threshold shader (`Particles/Particle_Multi_Pass`: `_Threshold/_Min/_Multiplier`) both set the visible size, re-timing size alone was off (once 2x: `sizeOverLifetime.size` and `.x` are one curve and were warped twice). The debug dump of a new fire effect (made before our changes) lists main/shape/modules/startSize/sizeOverLifetime/sheet/subEmitters of every system. Unverified in game.
- `HideUnseen.cs`: the source of "seen" is the game's visual sensors: postfix of `SensorSystemVisual.runVisualScan` (own side only) stores the sensor's `_detectedObjects` (rebuilt in one go per scan, kept until the next); an object is seen when any list holds it. `Vehicle.IsObservedByVisual`/`DetectingSensors` are NOT used (reset at the start of every `UpdateFromECS`, Visual bit absent for a moment once per game second - blinked). Contacts become known via postfix of `Vehicle.UpdateFromECS` (record with `ReportingSide` = player). The camera is not sent to a hidden contact (prefix of `RenderPosition.switchToObject`) and lets go of one that becomes hidden (`deselectObjectAndDetachCamera`); the blocked/released target is remembered (`_pending`, cleared by any other switch) and the camera is sent back with `switchToObject` as soon as it is shown again. Wake effects are not cut off but stopped at the source so what exists fades by itself (all parented under the unit's "Particles" child by the game loaders): particle systems (bow wave, prop wash, cavitation, funnel smoke) emission off; `Ceto.AddFoamTrail.duration = 0` (no new foam, old foam ages out); `Ceto.AddWaveOverlay` (Kelvin patch, single overlay) disabled. Restored on show. The towed/dipping sonar cable (a line renderer of its own object, not part of the unit model) and the towed body are taken from `ObjectBase._obp._towedSystems` and hidden with it. Hides with `Renderer.forceRenderingOff`; no timers. Life raft lights blink: `_Interval=2` in `vessels/all_life_rafts/red_light*.ini` (value is a guess, tune in-game).

## Save / load rules (checked against the decompiled code)
- No timer outside objects of the scene; game-time deadlines (`GameTime.missionElapsedTime`, not `Time.time`: time compression caps `Time.timeScale`).
- Bubbles: the save keeps only `IsSinking`, not `_sinkTime`, and the load does not call `Sink()` or respawn the bubbles. So `BubblesOff` patches `Compartments.Sink` (postfix)
  and adds a `BubblesTimer` component to the ship's transform where the bubbles are children; it stops them after `BubblesStopMinutes` of game time and destroys itself. A ship loaded as sinking has no bubbles
  from the game, nothing to stop. The timer dies with the scene.
- No cached scene objects in statics: the sky singleton is looked up per call (guarded by `InstanceExists(false)`); the donor AudioSources and clip loudness table are bound to the `EffectsManager` instance and collected again when it is gone.
- Smoke: `FireSmoke.Tick` runs once a second per ship from the game's own `Compartments.OnFixedUpdate` prefix; per-ship state is in a `ConditionalWeakTable`.

## Data and switches
Gun hit effects (`HitEffects.cs`, [Effects] GunHitEffects, [GunHits] Class1..10): no data file and no `[Particles]` in any ini. A postfix on the `AmmunitionParameters(string, int, WeaponSystem)` constructor notes every projectile
(weak reference, state in a `ConditionalWeakTable`), keeps the game's own five hit `Effect` objects (HitDefault/Air/Ship/Ground Explosion, HitWaterSplash; taken after the game loaded the ini, so other mods' layers are in them) and, with the switch on,
puts the values of the shell's class into them in place (`_effectClassName`, `_singleEffect` = null, `_isAvailable`, `_isIgnored`, `_scale`). The class (tier 1..10) comes from the mass (`_massInKg`, kg): the first class whose upper mass (settings Class<n>UpToKg, defaults 0.4/5/8/16/28/42/110/400/1200) is not below it. The calibre is not used (checked: the game does not read the ini key Caliber, and one mass limit set fits the game's and the WW2 mod's shells differently - the older shells are lighter for the calibre). Not touched: not Projectile, no mass, star shells (the kept effects are star shell ones).
Per tier: ship = the mod's own collection ASE_Ship_1..9 (variants of the game's prefabs; `spawnEffect` picks ONE random variant of a class, so a class is a set of variants, not a combination), air / water / ground = the game's classes of effects.ini
(the table is in the code: Air, Water, Ground, ShipVariants; null in Ground = the game's value stays) and the scale of each (`Effect._scale` -> `localScale` of the spawned effect; settings Class<n>Ship/Air/Water/Ground, default table in `Scales`).
The classes ASE_Ship_n are put into the `EffectsManager` by a postfix on `EffectsLoader.load` (the manager is a mission singleton and is built again for each mission; `addEffectClass` ignores a name that exists) and once at start.
A change of a setting / the switch / the Mods tick (`ApplySettings` -> `HitEffects.Sync`) applies the values to every noted object again. A loaded game builds new AmmunitionParameters: the constructor hook handles them.
Known risk to check in the game: the effects come from `PoolManager`, and the game sets `localScale` only when `_scale` is not zero, so a scaled instance may come back from the pool for an effect with a zero scale; the mod always writes an explicit scale into the slots it manages.
Life raft lights (`RaftLights.cs`, [Effects] LifeRaftLights): the three `ase_all_life_raft*.patch.ini` in `vessels.fix` + `vessels/all_life_rafts/` are an ordinary `#!extend` layer of the mod (always loaded while the mod is ticked).
The switch shows / hides the parts drawn with the shader `Nils/Effects/MeshLights` on the rafts (`ObjectsManager._listOfAllRafts`, and a postfix of `AddObjectToItsTaskforce` for rafts that appear, also after a load).
The extend rules of the game, for reference (IniHandler): extend files of a target are read before the target, the FIRST value of a key wins, an empty `Key=` is a value.

## Open items
- Remove the moved options from AWC, ADM and the pack (only on the user's command, after this mod is published): the `[Particles]` sections from the pack's 47 files, its life raft files.
- Check in the game: both menu buttons, window over the main menu and over the pause menu, language switch with the pause menu open, the save/load check from PUBLISHING.md.
- Help texts of the ADM-origin options are English in all languages (ADM keeps its texts by hash).

## Clean-up and review (1.6.0, prepared)
Removed unused code: `R.SetF`, `R.V`, `R.Rv`, `R.Is`, `BubblesOff.Ready`, `FireSmoke.SetLifeColour`, `FireSmoke.Tinted`, `HideUnseen.Merge`, two unused reflection fields (`_eRate`, `_eRateDummy`) and an unused colour constant in the settings window. No unused language keys (keys of the ten gun hit classes are built from the class number). HideUnseen reads the two F10 cheat switches once per frame instead of once per contact update. Review: no new leaks (static tables are weak or bounded, pools capped), no per-frame allocations in the hot paths (`PreCull`, `CiwsUpdate`, flash and flicker updates); the remaining `FindObjectOfType` calls are cached or in the debug dump. Compatibility: see the beta 0.9.3 check above; the compiler warnings left are the game's/Unity's deprecated `FindObjectOfType` and an unassigned field of the shared kit.

## Release state
1.6.1: prepared, not published (Steam has 1.6.0 from Nov 18, seen on the cache-busted item page 2026-11-22; a first look at the change log showed a stale 1.5.0). Change lists, READMEs and version are changed everywhere. Re-checked 2026-11-23: Steam change log still ends at 1.6.0; build 0 errors, zip = working tree (src/RelocationGuard.cs is new and uncommitted). Nothing committed.

## Relocation guard (1.6.1)
Bug report: after a mission restart part of the terrain is not drawn; log: NullReferenceException in `EffectsManager.relocate` (`item.transform` of a destroyed GameObject in `_activeEffectsForRelocation`). `RelocationHandler.relocate` aborts there, `TerrainManager.relocateChunks` (next in order) never runs. ASE never touches that list; the source of the dead entry is not proven (the object count grows between missions). `src/RelocationGuard.cs`: Harmony prefix on `EffectsManager.relocate` removes null entries and writes one trace line with the count. If the trace never shows the line with ASE alone, the cause is another mod or the game.

## Game builds: release and the latest beta (checked 2026-11-24 for 261123, 2026-12-01 for 261130)
Targets: release 0.9.3 Build 261116 (gamefiles `Release`, `9990702`) and the latest beta (261123 `87cc0f3`, 261130 `44def0a`, branch `StableBeta`). Checked on the decompiled `Seapower-Scripts.dll` (normalized diff); nothing was run in the game. No code branch per build and no ASE change are needed.
- 261123: every game name in ASE's string literals exists in both builds; hooked/read members unchanged or changed only outside what ASE uses (`EffectsManager`, `CameraManager`, `Compartments`, `Projectile.ProcessCollision`, `Missile.ScheduleFlightEffects`, `WeaponBase.CreateDesctructionEffects`, `MissileSimulator.GetAccelerationTimes`, `AmmunitionParameters` hit-effect fields and constructor, `PauseMenuViewModel.Initialise`, `PauseMenuButton`, ...). `Singleton.InstanceExists` returns false while quitting: all ASE callers treat false as "no instance". `effects/` identical; `rn_spearfish` uses the same effect classes as `rn_mark24_mod1`, `rn_seacat` = `rn_seacat_mk2` in effect keys.
- 261130: no literal name of ASE lost since 261123. CIWS: `update` now sets `_tracers.transform.localRotation` (visual stream offset), `startFire` reads `_visualStream*`, `Tracers` child of the effect became optional. ASE `CiwsStartFire` / `CiwsUpdate` only read the `_tracers` root and `GetComponentsInChildren<ParticleSystem>` (no `Find("Tracers")`, no rotation written), so they are unaffected. CIWS overkill (`OverkillDuration`): the game calls `_ciws.startFire()` again while already firing and ends with `StopFire()` -> `_ciws.stopFire()`; ASE's start postfix is idempotent (sets `loop` on playing systems), flash and sound loop run only while `_isFiring` and keep no state, so they end with the overkill.
- Not checked: visuals in the game (tracers, muzzle flash, hiding of unseen contacts, launch/detonation flashes of the new ships). The 261130 build was not rebuilt here (AnchorChain.dll was not available in this container); the owner's check says 0 errors.

## Light limit by day (1.6.1)
Report: by day a flash can still blow the picture out into pink/green (clipped HDR channels in the game's colour grading; not reproduced here, no screenshot). The older limit (`DayBrightness` x sun, and a total of `AseFlash.Budget` 20 x `FlashPower` for the flashes alone) let a single bright flash through (hit flash peak up to 14.9 -> 7.5 by day) and did not count the fire light or the game's lights.
- `AsePlugin.CapOne`: ceiling of one light = Lerp(15 at night, `DayFlashCeiling` (cfg only, default 3) in full sun, by `_sun`) x `FlashPower`; applies to flashes (creation and every `AseFlash.Update`) and to fire lights (`AseFireFlicker.Share`).
- Total: `AseFlash.Count` adds each light's request to the frame sum (flashes and fire lights within 275 units of the camera, `AseFlash.Near`); `LimitFlash` scales by cap / (sum + game lights), never below 0.2.
- Game lights (`ExternalLoad`): `FindObjectsByType<Light>` at most once a second, only by day (`_sun` > 0.05), non-directional, enabled, within 275 units, not ours; the sum x sun. Not counted at night (ship lights would shrink the flashes for nothing).
- Life-raft lights are emissive `MeshLights` meshes toggled on/off, not `Light` components: they add no scene light, so they are not in the total.
- Trace line "lights over the day limit: ..." at most once per 30 s (asked + the game's of allowed, times, single lights cut). Off with `FlashLimit` = false (both the ceiling and the total).
- Build checked against both `Managed` folders with a stub `AnchorChain.dll` (the real one was not available in this container): 0 errors. Not tried in the game.
