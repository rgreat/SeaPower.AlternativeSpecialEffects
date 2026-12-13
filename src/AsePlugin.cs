using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace AlternativeSpecialEffects
{
    /// <summary>
    /// Alternative Special Effects - Sea Power mod: everything that changes how the 3D picture looks and sounds.
    ///  - Lights: muzzle / missile booster / shell hit flashes, brighter and flickering fire light, day dimming.
    ///  - Fires: smoke and fire points by ship length, the look of a fire by its strength.
    ///  - Sinking: the bubbles of a wreck stop after a time (game time, also after a saved game is loaded).
    ///  - Guns: machine gun bursts and sound loop, the hit sound.
    ///  - Binoculars: normal view at the maximum zoom. 3D view: targets that are not seen are not drawn.
    /// Settings: a button in the main menu and in the pause menu (Esc in a mission) opens the settings window.
    /// Follows its tick in the game's Mods menu (Anchor Chain starts every mod folder): while it is off nothing is changed.
    /// No compile-time dependency on the game's assemblies: types and members are looked up by name.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public partial class AsePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.rgreat.seapower.alternativespecialeffects";
        public const string PluginName = "Alternative Special Effects";
        public const string PluginVersion = "1.7.0";

        public static readonly string BuildId = ReadBuildId();

        static AsePlugin _inst;
        public static AsePlugin Instance { get { return _inst; } }
        static volatile bool Enabled;                   // ticked in the game's Mods menu (always true for a BepInEx/plugins copy)
        internal static AsePlugin Active { get { return Enabled ? _inst : null; } }
        static bool _debug;
        static string _traceFile;
        bool _patchTried;
        static Type _tObjectBase;                       // SeaPower.ObjectBase: its assembly is the game's

        // ------------------------------------------------------------ settings
        public ConfigFile Cfg;
        internal ConfigEntry<string> _language;
        internal ConfigEntry<bool> _gradeNoMask, _magFx, _magMerge, _magSmall;
        internal ConfigEntry<bool> _camOffColor, _camOffUnderwater, _camOffOcclusion, _camOffBloom, _mergePs, _mergeGroup, _mergeSplit, _mergeSplash; internal ConfigEntry<float> _mergeDist;
        /// <summary>A gun fix is on: the Fixes master switch and the fix itself.</summary>
        internal static bool FixOn(ConfigEntry<bool> e) { var a = Active; return a != null && a._modFixes != null && a._modFixes.Value && e != null && e.Value; }
        internal ConfigEntry<bool> _debugEntry, _modLights, _modSmoke, _modFixes, _flashLimit, _flashMissile, _fireFlicker, _flashMuzzle, _flashHit,
                                   _mgBurstFix, _mgSoundLoop, _hitSoundFix, _tracerPitch, _shellPath, _shellSpeed, _smoke, _density, _smokeSort, _smokeCloud, _smokeKeep, _hide3d, _hideSubs, _gunHits, _raftLights;
        internal ConfigEntry<bool> _funnelOn; internal ConfigEntry<float> _funnelGlobal, _funnelGlobalThick, _funnelPowExp, _funnelPowRef, _funnelSizeExp;
        ConfigEntry<string> _funnelShips, _funnelNations;
        readonly ConfigEntry<float>[] _hitUp = new ConfigEntry<float>[HitEffects.Tiers - 1];
        readonly ConfigEntry<float>[] _hitSize = new ConfigEntry<float>[HitEffects.Tiers];
        readonly ConfigEntry<string>[] _hitModel = new ConfigEntry<string>[HitEffects.Tiers], _hitColor = new ConfigEntry<string>[HitEffects.Tiers];
        readonly ConfigEntry<float>[,] _hitScale = new ConfigEntry<float>[HitEffects.Tiers, HitEffects.Slots.Length];
        internal readonly Dictionary<string, ConfigEntry<float>[]> _funnel = new Dictionary<string, ConfigEntry<float>[]>();
        internal ConfigEntry<float> _flashPower, _firePower, _dayBright, _dayCeiling, _densityMin, _densityEnd, _smokeMod, _smokeSev, _smokeLife, _smokeShare, _smokeGrow, _smokeFade, _smokeDens, _bubbles, _magSize, _testSize;
        internal ConfigEntry<string> _testEffect;
        public static string UserDir { get; private set; }
        internal bool CfgIsNew;                         // the settings file did not exist: the old mods' values are taken over

        /// <summary>The settings the window shows (in this order).</summary>
        internal readonly List<ConfigEntryBase> Entries = new List<ConfigEntryBase>();

        static string ReadBuildId()
        {
            try
            {
                foreach (AssemblyMetadataAttribute a in typeof(AsePlugin).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false))
                    if (a.Key == "Build") return a.Value;
            }
            catch { }
            return "unknown";
        }

        static void Trace(string msg)
        {
            if (!_debug) return;
            try { File.AppendAllText(_traceFile, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine); }
            catch { }
        }

        internal static void TraceLine(string msg) { Trace(msg); }
        internal static void Say(string msg) { if (_inst != null) _inst.Logger.LogInfo(msg); }
        static void Warn(string msg) { if (_inst != null) _inst.Logger.LogWarning(msg); Trace("WARN " + msg); }

        static HarmonyMethod Hm(string name)
        {
            return new HarmonyMethod(typeof(AsePlugin).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
        }

        internal static Assembly GameAssembly()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "Seapower-Scripts") return a;
            return null;
        }

        /// <summary>The settings file: Sea Power_Data/StreamingAssets/user/AlternativeSpecialEffects/AlternativeSpecialEffects.cfg (BepInEx/config when that folder cannot be used).</summary>
        void OpenSettingsFile()
        {
            try
            {
                UserDir = Path.Combine(Path.Combine(UnityEngine.Application.streamingAssetsPath, "user"), "AlternativeSpecialEffects");
                Directory.CreateDirectory(UserDir);
                string path = Path.Combine(UserDir, "AlternativeSpecialEffects.cfg");
                CfgIsNew = !File.Exists(path);
                Cfg = new ConfigFile(path, true);
            }
            catch (Exception e)
            {
                Logger.LogWarning("Settings in StreamingAssets/user not available (" + e.Message + "); BepInEx/config is used.");
                CfgIsNew = !File.Exists(Config.ConfigFilePath);
                Cfg = Config;
                UserDir = Paths.ConfigPath;
            }
        }

        void Awake()
        {
            _inst = this;
            OpenSettingsFile();

            _modLights = Cfg.Bind("Effects", "ModLights", true, "Master switch of everything the mod does with lights: its flashes (guns, missile boosters, shell hits) and the changes of the fire light (flicker, brightness, day dimming, limits). Off = none of it: the lights are as in the game.");
            _fireFlicker = Cfg.Bind("Effects", "FireFlicker", true, "The light of a fire on a ship flickers, deeper and faster the stronger the fire (small / moderate / severe).");
            _firePower = Cfg.Bind("Effects", "FireLightPower", 3f, "Brightness of the fire light on ships (the game's own fire light multiplied; its range grows too). 1 = the game's.");
            _flashMuzzle = Cfg.Bind("Effects", "MuzzleFlashLight", true, "A short light flash at the muzzle when guns, CIWS and machine guns fire (visible at night).");
            _flashMissile = Cfg.Bind("Effects", "MissileLaunchFlashLight", true, "A light follows a missile for as long as its booster burns after launch (the booster burn time of the missile).");
            _flashHit = Cfg.Bind("Effects", "HitFlashLight", true, "A short light flash where a gun shell hits (not in the water).");
            _dayBright = Cfg.Bind("Effects", "DayBrightness", 0.5f, "Brightness of the flashes and of the fire light by day, 1 = no dimming. In full sun the lights are multiplied by this (at night they are not changed): the sun and a bright light add up and blow out into white and pink.");
            _flashPower = Cfg.Bind("Effects", "FlashPower", 1f, "Brightness and size of the flashes, 1 = default.");
            _flashLimit = Cfg.Bind("Effects", "FlashLimit", true, "All the lights alive at once (flashes, fire light, and the game's own lights near the camera by day) share a total brightness limit, and one light has a ceiling, so many hits together do not over-expose the picture.");
            _dayCeiling = Cfg.Bind("Effects", "DayFlashCeiling", 3f, "The brightest a single flash or fire light may be in full sun (at night the ceiling is 15, in between by the sun). Lower it if the glare by day still turns pink or green.");
            _modSmoke = Cfg.Bind("Effects", "ModSmoke", true, "Master switch of everything the mod changes in the fire and smoke of ships (extra fire points, the look by the fire's strength, density, lifetime, smoke order and the rest). Off = the fire and smoke are as in the game (ships spawned before keep their fire points), and the other options of the Fires and Smoke tab are hidden.");
            _smoke = Cfg.Bind("Effects", "ExtraSmokeEmitters", true,
                "Number of fire and smoke points by ship length (measured from the ship's hull geometry, the ini length only as the fallback) " +
                "instead of the game's three: under 20 m 1, under 35 m 2, under 75 m 3, from 75 m 5 " +
                "(one per section, each showing its own section's fire). Ships spawned from now on.");
            _density = Cfg.Bind("Effects", "SmokeBySeverity", true,
                "Fire looks by the fire's strength (share of its maximum) instead of the game's stages: small, moderate from " +
                "SmokeModerateFrom, severe from SmokeSevereFrom (the game: 25% / 50%); the small fire's smoke grows from " +
                "SmokeStartOpacity to SmokeEndOpacity. Only the look - damage and spreading stay the game's. Off = as in the game.");
            _densityMin = Cfg.Bind("Effects", "SmokeStartOpacity", 10f, "Small fire: smoke opacity of new particles at 0% of the fire's maximum, % of the game's.");
            _densityEnd = Cfg.Bind("Effects", "SmokeEndOpacity", 100f, "Small fire: smoke opacity of new particles at SmokeModerateFrom, % of the game's; between - evenly by the fire's strength.");
            _smokeMod = Cfg.Bind("Effects", "SmokeModerateFrom", 50f, "The moderate fire's look from this strength, % of the fire's maximum (the game: 25%).");
            _smokeLife = Cfg.Bind("Effects", "SmokeLifetimeFactor", 5f, "Ship fire smoke lasts this many times longer before it thins out (1 = as in the game).");
            _smokeShare = Cfg.Bind("Effects", "SmokeFireShare", 30f, "Ship fire sprite animation: the first part, % of its length, has the flames in it and keeps the game's speed; only the rest (smoke) is slowed by SmokeLifetimeFactor.");
            _smokeGrow = Cfg.Bind("Effects", "SmokeSpreadGrowth", 100f, "Ship fire smoke: on the slowed part of a particle's life its sprite grows, % of how much farther apart the sprites fly than in the game (0 = the game's size; 100 = in proportion).");
            _smokeFade = Cfg.Bind("Effects", "SmokeSpreadFade", 200f, "Ship fire smoke: the growing sprites get more transparent, % (100 = the opacity falls as the size grows; 0 = the game's opacity).");
            _smokeKeep = Cfg.Bind("Effects", "SmokeKeepOnStop", true, "When a fire changes its stage or goes out, the smoke already in the air stays and fades out; only new particles stop. Off = the game erases it at once.");
            _smokeCloud = Cfg.Bind("Effects", "SmokeAfterClouds", true, "Smoke (fires and funnels) and clouds overlap in the right order: before each frame every smoke column is put in front of or behind the clouds by where the cloud layer is on the line from the camera to it (the game sorts a whole cloud cell, kilometres wide, by its centre, so clouds behind a ship could cover its smoke). Off = as in the game.");
            _smokeSort = Cfg.Bind("Effects", "SmokeSortFix", true, "Columns of smoke of one ship overlap in the right order: each smoke system is sorted by the distance to its fire point, not to its bounds' centre (a tall plume's centre is high up). Off = as in the game.");
            _smokeDens = Cfg.Bind("Effects", "SmokeDensityFactor", 2f, "Density of the ship fire and smoke: the number of particles they emit is multiplied by this (1 = as in the game; default 2). Nothing else changes.");
            _funnelOn = Cfg.Bind("FunnelSmoke", "Enabled", true, "Funnel smoke of ships follows the engine type and the load: its density, lightness and thickness are set by the group below (Diesel, Steam, GasTurbine, Nuclear, Combined). A ship's group is its power system in use; funnel_groups.txt (next to the dll) forces a ship into another group. Off = as in the game.");
            _funnelGlobal = Cfg.Bind("FunnelSmoke", "GlobalDensity", 1f, "Number of funnel smoke particles of all ships, x of the game's; the groups' own values are multiplied by this. More particles cost speed: prefer GlobalThickness.");
            _funnelPowExp = Cfg.Bind("FunnelSmoke", "PowerExponent", 0.5f, "Smoke amount by the engines' power: x (horsepower / PowerReference) ^ this, limited to 1..2: a small ship keeps the game's amount, a large one gets up to twice as much. 0 = the game's amount for every ship.");
            _funnelSizeExp = Cfg.Bind("FunnelSmoke", "SizeByPower", 1f, "Size of the smoke particles by the engines' power: x (horsepower / PowerReference) ^ this. A larger ship gets bigger particles at the start, a smaller one smaller particles at the end of their life. 0 = the game's size.");
            _funnelPowRef = Cfg.Bind("FunnelSmoke", "PowerReference", 50000f, "The horsepower at which the smoke amount is the group's own (not changed by PowerExponent).");
            _funnelGlobalThick = Cfg.Bind("FunnelSmoke", "GlobalThickness", 8f, "Thickness (opacity of the particles) of the funnel smoke of all ships, x of the game's; the groups' own values are multiplied by this. Costs no speed.");
            _funnelShips = Cfg.Bind("FunnelSmoke", "Ships", "usn_cv_forrestal_75=1,1,1.5,1; usn_cv_america_79=1,1,1.5,1; usn_cv_kitty_hawk=1,1,1.5,1", "Single ships: \"ini_name=particles,duration,lightness,thickness; ...\" - multipliers of the group's values of that ship's funnel smoke (particle amount, duration, lightness, thickness; 1 = the group's). Edit them in the Ships tab.");
            _funnelNations = Cfg.Bind("FunnelSmoke", "Nations", "US=1,0.75,1,0.5", "Countries: \"nation=particles,duration,lightness,thickness; ...\" (Nation= of the ship's ini: US, Soviet, Japan ...) - multipliers of the group's values of the funnel smoke of all ships of the country; multiplied by the ship's own ones (Ships). Edit them in the Nations tab.");
            foreach (var kv in new Dictionary<string, float[]> { { "Diesel", new float[] { 1f, 2f, 25f, 15f, 0.35f, 1.5f, 0.1f, 0.3f } }, { "Steam", new float[] { 0.5f, 1.5f, 30f, 15f, 0.5f, 2f, 0.25f, 0.4f } }, { "GasTurbine", new float[] { 1f, 2f, 50f, 45f, 0.5f, 1f, 0.1f, 0.3f } }, { "Nuclear", new float[] { 0.2f, 0.4f, 80f, 80f, 0f, 0.3f, 0.1f, 0.3f } }, { "Combined", new float[] { 0.5f, 1.5f, 30f, 15f, 0.5f, 2f, 1f, 1f } } })
            {
                var e = new ConfigEntry<float>[8];
                e[0] = Cfg.Bind("FunnelSmoke", kv.Key + "DensityIdle", kv.Value[0], "Amount of funnel smoke particles of this group at low speed, x of the game's.");
                e[1] = Cfg.Bind("FunnelSmoke", kv.Key + "DensityFull", kv.Value[1], "Amount of funnel smoke particles of this group at full power, x of the game's; between - evenly by the speed (a ship that is speeding up counts as at full power).");
                e[2] = Cfg.Bind("FunnelSmoke", kv.Key + "LightIdle", kv.Value[2], "Lightness of the funnel smoke of this group at low speed, %: 0 = black, 100 = white (a neutral grey; the game's smoke is a dark brownish one).");
                e[3] = Cfg.Bind("FunnelSmoke", kv.Key + "LightFull", kv.Value[3], "Lightness of the funnel smoke of this group at full speed, %: 0 = black, 100 = white.");
                e[4] = Cfg.Bind("FunnelSmoke", kv.Key + "ThicknessIdle", kv.Value[4], "Thickness of the funnel smoke of this group at low speed (how dense it looks), x of the game's; over 1 makes it denser.");
                e[5] = Cfg.Bind("FunnelSmoke", kv.Key + "ThicknessFull", kv.Value[5], "Thickness of the funnel smoke of this group at full speed (how dense it looks), x of the game's; between - evenly by the speed.");
                e[6] = Cfg.Bind("FunnelSmoke", kv.Key + "LifeIdle", kv.Value[6], "How long the funnel smoke of this group lasts at low speed, x of the game's (the lifetime of its particles; it also makes the plume longer). Only new particles change.");
                e[7] = Cfg.Bind("FunnelSmoke", kv.Key + "LifeFull", kv.Value[7], "How long the funnel smoke of this group lasts at full speed, x of the game's; between - evenly by the speed. Only new particles change.");
                _funnel[kv.Key] = e;
            }
            _smokeSev = Cfg.Bind("Effects", "SmokeSevereFrom", 90f, "The severe fire's look from this strength, % of the fire's maximum (the game: 50%).");
            _gunHits = Cfg.Bind("Effects", "GunHitEffects", true,
                "More visible and spectacular hits of gun shells: by its mass every gun shell gets one of 10 classes, each with its own collection of the hit effects on a ship, in the air, on the water and on the ground, and a scale of each. " +
                "Off = the game's own hit effects. Takes effect at once; a shell already in the air keeps the effect it had. The classes are set in the Guns tab.");
            for (int t = 0; t < HitEffects.Tiers; t++)
            {
                if (t < HitEffects.Tiers - 1)
                    _hitUp[t] = Cfg.Bind("GunHits", "Class" + (t + 1) + "UpToKg", HitEffects.DefaultUp(t), "Class " + (t + 1) + " of the gun hit effects: shells up to this mass, kg (the next class is above). The mass is the ini key General/Mass.");
                _hitSize[t] = Cfg.Bind("GunHits", "Class" + (t + 1) + "ShellSize", HitEffects.DefaultSize(t), "Class " + (t + 1) + " of the gun hit effects: the size (length) of the shell in flight, x of the size of the ammunition's own model. Takes effect on the next shot.");
                _hitModel[t] = Cfg.Bind("GunHits", "Class" + (t + 1) + "ShellModel", HitEffects.DefaultModel(t), "Class " + (t + 1) + " of the gun hit effects: the shape of the shell in flight: game (the ammunition's own), tiny, small, medium, large. Takes effect when a mission is loaded.");
                _hitColor[t] = Cfg.Bind("GunHits", "Class" + (t + 1) + "ShellColor", HitEffects.DefaultColor(t), "Class " + (t + 1) + " of the gun hit effects: the colour of the shell in flight: game (the ammunition's own), red, darkred, yellow, green, white. Takes effect when a mission is loaded.");
                for (int sl = 0; sl < HitEffects.Slots.Length; sl++)
                    _hitScale[t, sl] = Cfg.Bind("GunHits", "Class" + (t + 1) + HitEffects.Slots[sl], HitEffects.DefaultScale(t, sl), "Class " + (t + 1) + " of the gun hit effects: the size (scale) of the effect " + new[] { "on a ship", "in the air", "on the water", "on the ground" }[sl] + ", x of the effect's own size.");
            }
            _raftLights = Cfg.Bind("Effects", "LifeRaftLights", true,
                "A blinking red light on life rafts (visible at night). Off = rafts without lights. Takes effect at once.");
            _bubbles = Cfg.Bind("Effects", "BubblesStopMinutes", 10f,
                "Minutes (game time, so time compression counts) after a ship starts to sink, when its sinking-bubbles effect stops emitting " +
                "(the game never stops it while the wreck exists). Saves resources in long missions. 0 = never, as in the game.");
            _magFx = Cfg.Bind("Effects", "MagazineEffects", true,
                "Our 3D effects of exploding magazines (with Magazine blast by ammunition on): the effect is chosen by the blast power, a large ship explosion or the ammunition ship's explosion with its sound, instead of the game's single one. Off = the game's own effect and sound. Takes effect at once.");
            _magMerge = Cfg.Bind("Effects", "MagazineChainMerge", true,
                "Magazine explosions that follow each other on one ship, near the first one, within half a second of it (a chain in one section) make ONE effect instead of several: the blast powers are summed, the effect is made 0.5 s after the first explosion in the middle of them, then the watching starts again. Needs Magazine explosion effects. Off = one effect for every magazine. Takes effect at once.");
            _magSize = Cfg.Bind("Effects", "MagazineEffectSize", 1f,
                "The size of the 3D explosion effect of an exploding magazine (with Magazine blast by ammunition on), as a multiple of the effect's own size: 1 = as it is, 0.5 = half, 2 = twice. The Debug tab can play any effect at the selected ship to choose the size by eye.");
            _magSmall = Cfg.Bind("Effects", "MagazineSmallScale", true,
                "The medium magazine explosion effect (the one below the large threshold, blast power 110) is scaled by the power of the blast: x0.4 for the smallest magazines (power 40 and less), up to x1 at power 110. With Alternative Damage Model 2.4+ a machine-gun magazine explodes with power about 15, and its effect comes out 40% of the size instead of full. Needs Magazine explosion effects. Off = the full-size medium effect for every magazine, as before. Takes effect at once.");
            _testEffect = Cfg.Bind("Debug", "TestEffect", "Ammo_ship_explosion_1", "Debug: the 3D effect that the button in the Debug tab plays at the centre of the selected ship (an effect class of the game or a single emitter), at the size of TestEffectSize.");
            _testSize = Cfg.Bind("Debug", "TestEffectSize", 1f, "Debug: the size of the effect that the button in the Debug tab plays, as a multiple of the effect's own size (1 = as it is). Its own setting; Magazine effect size is for the explosions of magazines.");
            _gradeNoMask = Cfg.Bind("Effects", "ColourGradingNoDepthMask", true, "The game's colour grading depends on the depth behind a pixel; smoke has no depth of its own, so it changed its colour sharply at the horizon (brown over the sea, grey over the sky). On: the same grading everywhere. Off = as in the game.");
            _hide3d = Cfg.Bind("UI", "HideUnobservedTargets3D", false,
                "Do not draw in the 3D view the targets of other sides that are not observed visually (known by radar, sonar or data only). Your own units are always drawn.");
            _hideSubs = Cfg.Bind("UI", "HideUnobservedSubmarines3D", false,
                "With HideUnobservedTargets3D on, submarines are hidden too. Off: submarines are always drawn (they are almost never seen visually). Only counts when HideUnobservedTargets3D is on.");
            _modFixes = Cfg.Bind("Guns", "ModFixes", true, "Master switch of the gun fixes (machine gun tracers and sound, tracer angle, shell arc and speed, hit sound, colour grading without the depth mask, sinking bubbles stop). Off = all of them are off, as in the game, and the other options of the Fixes tab are hidden.");
            _mgBurstFix = Cfg.Bind("Guns", "MachineGunBurstFix", true, "Machine guns show their muzzle burst on every shot: a pooled burst effect that is still playing is restarted.");
            _mgSoundLoop = Cfg.Bind("Guns", "MachineGunSoundLoopFix", true, "The looped fire sound of machine guns skips the silent part of its clip (a gap in the middle of a long burst).");
            _shellPath = Cfg.Bind("Guns", "ShellPathFix", true, "Gun shells fly the arc of the game's own fire table. The game aims the barrel with air drag but flies the shell on a parabola without drag, so far shots climb about twice as high as they should and then fall steeply. The hit point and the time are the same. Changes where the shells fly on the way (new shots only).");
            _shellSpeed = Cfg.Bind("Guns", "ShellSpeedFix", true, "Gun shells fly with the speed of the game's own fire table: fast at first and slower toward the target, as the air drag does it, instead of a constant speed. Works on the shots that ShellPathFix reshaped. The hit point and the time of flight are the same (new shots only).");
            _tracerPitch = Cfg.Bind("Guns", "TracerPitchFix", true, "The vertical angle of a gun shell (its tracer) follows the path it really flies: the game turns it by the barrel's angle for the first half second, which can differ from the path.");
            _hitSoundFix = Cfg.Bind("Guns", "HitSoundFix", true, "Gun hits always play their explosion sound: an effect whose sound did not start (pooled instance) is made to play it.");
            _camOffColor = Cfg.Bind("Debug", "CamOffColor", false, "Debug, for finding what changes the smoke colour at the horizon: switches this camera effect of the game off while it is on. Not saved into the game's options.");
            _camOffUnderwater = Cfg.Bind("Debug", "CamOffUnderwater", false, "Debug, for finding what changes the smoke colour at the horizon: switches this camera effect of the game off while it is on. Not saved into the game's options.");
            _camOffOcclusion = Cfg.Bind("Debug", "CamOffOcclusion", false, "Debug, for finding what changes the smoke colour at the horizon: switches this camera effect of the game off while it is on. Not saved into the game's options.");
            _camOffBloom = Cfg.Bind("Debug", "CamOffBloom", false, "Debug, for finding what changes the smoke colour at the horizon: switches this camera effect of the game off while it is on. Not saved into the game's options.");
            _mergePs = Cfg.Bind("Experimental", "HighQualityParticlesOrdering", false, "SLOW! Draws the sprites of fire columns, funnel smoke, explosions and splashes in ONE stream sorted by the distance of every sprite (not of whole particle systems), so overlapping effects always look right and stay steady when the camera turns. Costs a lot of frame time, most of all when several ships burn. Only the main camera shows them (picture in picture does not). Off by default.");
            _mergeGroup = Cfg.Bind("Experimental", "FewerParticleDrawCalls", true, "For High Quality Particles Ordering: sprites that do not overlap on the screen are regrouped by material, so fewer draw calls are made (faster). The picture should be the same; switch it off if the order of the effects looks wrong.");
            _mergeSplit = Cfg.Bind("Experimental", "ParticleBlocksByShip", true, "For High Quality Particles Ordering: the sprites are split into blocks, one per ship (the rest of the world is one more block); blocks whose sprites overlap on the screen are joined into one. Every block is sorted and regrouped by itself: smaller sorts, the same picture. Off = one sort of all the sprites. Takes effect at once.");
            _mergeSplash = Cfg.Bind("Experimental", "ParticleOrderingSplashes", true, "For High Quality Particles Ordering: the water splashes (sprites that stand upright on the water or stretch along their motion) are in the sorted stream too, as part of the nearest ship's block (closer than 300 m). Effects whose shaders need extra vertex data always stay with the game. Off = only the camera-facing sprites. The large flat splash ring always stays with the game. Takes effect at once.");
            _mergeDist = Cfg.Bind("Experimental", "ParticleOrderingDistance", 1000f, "For High Quality Particles Ordering: the distance from the camera in metres beyond which the effects of a ship (or of the world, when they have no ship) are not in the sorted stream: the game draws them itself, as without the option (far away the order of the sprites is not seen, and the merged stream gets smaller and faster). 0 = no limit. Takes effect at once.");
            _debugEntry = Cfg.Bind("General", "Debug", false, "Verbose logging and BepInEx/AlternativeSpecialEffects.trace.txt.");
            _language = Cfg.Bind("General", "Language", "",
                "Language of the mod's texts: a code of a game language (en, ru ...); empty = the game's own language. The texts are in the files lang/<code>.ini in the mod folder - edit them to translate.");

            // the order of the window's fields is the table in SettingsWindow; this list is what it loads and saves
            foreach (var en in new ConfigEntryBase[] { _modLights, _modSmoke, _modFixes, _flashMuzzle, _flashHit, _flashMissile, _flashPower, _flashLimit, _dayBright, _fireFlicker, _firePower,
                                                        _gunHits, _raftLights, _magFx, _magMerge, _magSize, _magSmall, _testEffect, _testSize, _smoke, _density, _smokeSort, _smokeCloud, _smokeKeep, _smokeDens, _densityMin, _densityEnd, _smokeMod, _smokeSev, _smokeLife, _smokeShare, _smokeGrow, _smokeFade, _bubbles, _hide3d, _hideSubs,
                                                        _mgBurstFix, _mgSoundLoop, _hitSoundFix, _tracerPitch, _shellPath, _shellSpeed, _gradeNoMask, _debugEntry, _mergePs, _mergeGroup, _mergeSplit, _mergeSplash, _mergeDist, _camOffColor, _camOffUnderwater, _camOffOcclusion, _camOffBloom, _language })
                Entries.Add(en);

            Loc.Trace = Trace; Loc.Forced = () => _language == null ? "" : _language.Value;
            Rgreat.Hub.SettingsHub.JoinLanguage(_language.Value, v => { _language.Value = v; Loc.Refresh(); });   // one language for all the rgreat mods
            Entries.Add(_funnelOn); Entries.Add(_funnelGlobal); Entries.Add(_funnelGlobalThick); Entries.Add(_funnelPowExp); Entries.Add(_funnelPowRef); Entries.Add(_funnelSizeExp); Entries.Add(_funnelShips); Entries.Add(_funnelNations);
            foreach (var e in _hitUp) if (e != null) Entries.Add(e);
            foreach (var e in _hitScale) Entries.Add(e);
            foreach (var e in _hitModel) Entries.Add(e);
            foreach (var e in _hitSize) Entries.Add(e);
            foreach (var e in _hitColor) Entries.Add(e);
            foreach (var kv in _funnel) foreach (var e in kv.Value) Entries.Add(e);
            foreach (var en in Entries) Loc.Register("help." + en.Definition.Section + "/" + en.Definition.Key, en.Description == null ? "" : en.Description.Description);

            if (CfgIsNew) { try { Migrate.FromOldMods(this); } catch (Exception e) { Logger.LogWarning("Taking over the old mods' settings failed: " + e.Message); } }

            _debug = _debugEntry.Value;
            _traceFile = Path.Combine(Paths.BepInExRootPath, "AlternativeSpecialEffects.trace.txt");
            if (_debug) { try { File.WriteAllText(_traceFile, ""); } catch { } }
            Trace(PluginName + " " + PluginVersion + " build " + BuildId);
            SettingsWindow.Trace = Trace;
            SettingsWindow.Warn = Warn;
            Cfg.SettingChanged += (s, e) => { _debug = _debugEntry.Value; ApplySettings(); };
            WireModules();
            ApplySettings();

            RefreshEnabled();
            TryPatch();
            Logger.LogInfo(PluginName + " " + PluginVersion + " (build " + BuildId + ") loaded" +
                           (ModState.Controlled ? "; follows its tick in the game's Mods menu." : "."));
        }

        void Update()
        {
            if (!_patchTried) TryPatch();
            try { SettingsWindow.Tick(); } catch (Exception e) { Trace("settings tick: " + e.Message); }
            if (_debug) HitEffects.DiagTick();
            try { MagazineFx.Tick(); } catch (Exception e) { Trace("magazine tick: " + e.Message); }
        }

        // ------------------------------------------------------------ modules and their settings

        static float Pct(float v, float lo, float hi) { return Math.Max(lo, Math.Min(hi, v)) / 100f; }

        // The Ships / Nations strings are parsed again only when their text changes (the funnel smoke asks for them once a second for every ship).
        string _nationsRaw, _shipsRaw;
        Dictionary<string, float[]> _nationsMap, _shipsMap;
        readonly Dictionary<string, float[]> _groupBuf = new Dictionary<string, float[]>();

        static float[] Multipliers(ConfigEntry<string> entry, ref string raw, ref Dictionary<string, float[]> map, string key)
        {
            string now = entry.Value;
            if (map == null || !string.Equals(raw, now, StringComparison.Ordinal))
            {
                raw = now; map = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in ShipFunnel.Parse(now)) map[it.Ini] = new[] { it.Particles, it.Duration, it.Lightness, it.Thickness };
            }
            float[] v; return key != null && map.TryGetValue(key, out v) ? v : null;
        }

        void WireModules()
        {
            HitEffects.Trace = Trace; HitEffects.Want = () => Enabled && _gunHits.Value;
            HitEffects.UpToKg = t => _hitUp[t].Value; HitEffects.Scale = (t, sl) => _hitScale[t, sl].Value;
            HitEffects.ShellSize = t => _hitSize[t].Value; HitEffects.ShellModel = t => _hitModel[t].Value; HitEffects.ShellColor = t => _hitColor[t].Value;
            RaftLights.Trace = Trace; RaftLights.Want = () => Enabled && _raftLights.Value;
            FireSmoke.Trace = Trace; FireSmoke.Verbose = () => _debug;
            FireSmoke.Custom = () => Enabled && _modSmoke.Value;
            FireSmoke.IsEnabled = () => Enabled && _modSmoke.Value && _smoke.Value;
            FireSmoke.FunnelGlobal = () => _funnelGlobal.Value;
            FireSmoke.FunnelGlobalThick = () => _funnelGlobalThick.Value; FireSmoke.FunnelPowerExp = () => _funnelPowExp.Value; FireSmoke.FunnelPowerRef = () => _funnelPowRef.Value; FireSmoke.FunnelSizeExp = () => _funnelSizeExp.Value;
            FireSmoke.FunnelOn = () => Enabled && _funnelOn.Value;
            FireSmoke.FunnelNation = n => Multipliers(_funnelNations, ref _nationsRaw, ref _nationsMap, n);
            FireSmoke.FunnelShip = ini => Multipliers(_funnelShips, ref _shipsRaw, ref _shipsMap, ini);
            FireSmoke.FunnelGroup = g =>
            {
                ConfigEntry<float>[] e; if (g == null || !_funnel.TryGetValue(g, out e)) return null;
                float[] p; if (!_groupBuf.TryGetValue(g, out p)) _groupBuf[g] = p = new float[8];   // read at once by the caller: one buffer a group
                p[0] = e[0].Value; p[1] = e[1].Value; p[2] = e[2].Value / 100f; p[3] = e[3].Value / 100f; p[4] = e[4].Value; p[5] = e[5].Value; p[6] = e[6].Value; p[7] = e[7].Value;
                return p;
            };
            ParticleMerge.On = () => Enabled && _mergePs.Value;
            ParticleMerge.Regroup = () => _mergeGroup.Value; ParticleMerge.Split = () => _mergeSplit.Value; ParticleMerge.Splashes = () => _mergeSplash.Value; ParticleMerge.MaxDist = () => Math.Max(0f, _mergeDist.Value); ParticleMerge.OwnerType = () => _tObjectBase;
            FireSmoke.SortFix = () => Enabled && _smokeSort.Value; FireSmoke.AfterClouds = () => Enabled && _smokeCloud.Value; FireSmoke.KeepOnStop = () => Enabled && _modSmoke.Value && _smokeKeep.Value;
            FireSmoke.DensityFactor = () => Enabled && _modSmoke.Value ? Math.Max(0f, Math.Min(100f, _smokeDens.Value)) : 1f;
            FireSmoke.LifeFactor = () => Enabled && _modSmoke.Value ? Math.Max(1f, Math.Min(100f, _smokeLife.Value)) : 1f;
            FireSmoke.DensityOn = () => Enabled && _modSmoke.Value && _density.Value;
            HideUnseen.Trace = Trace; HideUnseen.IsEnabled = () => Enabled && _hide3d.Value; HideUnseen.HideSubs = () => _hideSubs.Value;
            MagazineFx.Trace = Trace; MagazineFx.Log = m => { Say(m); Trace(m); }; MagazineFx.IsEnabled = () => Enabled && _magFx.Value; MagazineFx.Scale = () => Math.Max(0.01f, _magSize.Value); MagazineFx.MergeOn = () => _magMerge.Value; MagazineFx.SmallScaleOn = () => _magSmall.Value;
            BubblesOff.Trace = Trace; BubblesOff.IsEnabled = () => Enabled && _modFixes.Value && _bubbles.Value > 0f;
            BubblesOff.Minutes = () => Math.Max(0f, _bubbles.Value);
        }

        /// <summary>Settings (or the Mods tick) changed: the values the modules read as plain numbers, and the effects that must be undone.</summary>
        void ApplySettings()
        {
            FireSmoke.CamOff = () => { var l = new List<string>(); if (_camOffColor.Value) l.Add("AmplifyColorEffect"); if (_camOffUnderwater.Value) l.Add("UnderWaterPostEffect"); if (_camOffOcclusion.Value) l.Add("AmplifyOcclusionEffect"); if (_camOffBloom.Value) l.Add("AmplifyBloomEffect"); return l; };
            FireSmoke.CamOffVersion++;
            ColourGrading.NoDepthMask = () => Enabled && _modFixes.Value && _gradeNoMask.Value;
            HitEffects.Sync(); RaftLights.Sync();
            FireSmoke.StartOpacity = Pct(_densityMin.Value, 0f, 100f);
            FireSmoke.EndOpacity = Pct(_densityEnd.Value, 0f, 100f);
            FireSmoke.ModerateFrom = Pct(_smokeMod.Value, 1f, 100f);
            FireSmoke.FireShare = Pct(_smokeShare.Value, 5f, 95f);
            FireSmoke.SpreadGrow = Pct(_smokeGrow.Value, 0f, 200f); FireSmoke.SpreadFade = Pct(_smokeFade.Value, 0f, 300f);
            FireSmoke.SevereFrom = Math.Max(FireSmoke.ModerateFrom, Pct(_smokeSev.Value, 1f, 100f));
            try { if (!(Enabled && _hide3d.Value)) HideUnseen.RestoreAll(); else if (!_hideSubs.Value) HideUnseen.RestoreSubmarines(); } catch (Exception e) { Trace("RestoreAll: " + e.Message); }
        }

        // ------------------------------------------------------------ the Mods menu tick

        static void RefreshEnabled()
        {
            bool? state = ModState.Read();
            if (state == null && ModState.Controlled) Warn("Could not read the game's mod list; " + PluginName + " stays on.");
            bool now = state != false;
            if (now == Enabled) return;
            Enabled = now;
            if (ModState.Controlled)
                Say(now ? "Enabled in the game's Mods menu (" + ModState.ModId + ")." : "Disabled in the game's Mods menu (" + ModState.ModId + "); idle.");
            if (_inst != null) _inst.ApplySettings();
        }

        static WeakReference _loadIter = new WeakReference(null);

        static void LoadScreenPrefix(object __instance)
        {
            if (__instance == null || ReferenceEquals(_loadIter.Target, __instance)) return;
            _loadIter = new WeakReference(__instance);
            try { RefreshEnabled(); } catch (Exception e) { Trace("LoadScreenPrefix: " + e.Message); }
        }

        static void ModsSavedPostfix()
        {
            try { RefreshEnabled(); } catch (Exception e) { Trace("ModsSavedPostfix: " + e.Message); }
        }

        // ------------------------------------------------------------ the game's fire code: smoke points and looks

        static void SmokeInitPostfix(object __instance) { try { FireSmoke.AfterInit(__instance); } catch (Exception e) { Trace("SmokeInit: " + e.Message); } }
        static void SmokeFireStatePostfix(object __instance) { try { FireSmoke.AfterUpdateFireState(__instance); } catch (Exception e) { Trace("SmokeFireState: " + e.Message); } }
        /// <summary>Prefix of Compartments.updateFireEffect (the only way to CreateFireEffect): a ship queued for re-pointing
        /// is resolved now - the game is about to read _compartmentEffectPositions for its first fire effect.</summary>
        static void SmokeUpdateEffectPrefix(object __instance) { try { FireSmoke.BeforeUpdateEffect(__instance); } catch (Exception e) { Trace("SmokeUpdateEffect: " + e.Message); } }
        static void SmokeCreatePostfix(object __instance, object fireEffect)
        {
            if (_debug) { try { FireSmoke.DumpEffect(fireEffect); } catch { } }   // before our changes: the game's own values
            try { FireSmoke.Prolong(fireEffect); if (FireSmoke.Custom()) FireSmoke.RandomSeed(fireEffect); } catch (Exception e) { Trace("SmokeCreate: " + e.Message); }
        }
        static IEnumerable<CodeInstruction> SmokeDeactivateTranspiler(IEnumerable<CodeInstruction> ins) { return FireSmoke.DeactivateTranspiler(ins); }
        static IEnumerable<CodeInstruction> SmokeCreateTranspiler(IEnumerable<CodeInstruction> ins) { return FireSmoke.CreateFireEffectTranspiler(ins); }

        /// <summary>Once a second per ship (the game's own fixed update of its compartments): the look of the fire by its strength.</summary>
        static void SmokeTickPrefix(object __instance)
        {
            if (!Enabled) return;
            try { FireSmoke.Tick(__instance); } catch (Exception e) { Trace("SmokeTick: " + e.Message); }
        }

        // ------------------------------------------------------------ patching

        void TryPatch()
        {
            var asm = GameAssembly();
            if (asm == null) return;   // not loaded yet: next frame
            _patchTried = true;
            _tObjectBase = asm.GetType("SeaPower.ObjectBase");
            var harmony = new Harmony(PluginGuid);
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            try { HookFireFlicker(harmony, asm); } catch (Exception e) { Warn("Fire flicker failed: " + e.Message); }
            try { if (!TracerPitch.Init(harmony, asm)) Warn("Tracer pitch: game members not found."); } catch (Exception e) { Warn("Tracer pitch failed: " + e.Message); }
            try { if (!RelocationGuard.Init(harmony, asm)) Warn("Relocation guard: game members not found."); } catch (Exception e) { Warn("Relocation guard failed: " + e.Message); }
            try { if (!HitEffects.Init(harmony, asm)) Warn("Gun hit effects: game members not found; the game's own hit effects stay."); } catch (Exception e) { Warn("Gun hit effects failed: " + e.Message); }
            try { if (!RaftLights.Init(harmony, asm)) Warn("Life raft lights: game members not found; the lights cannot be switched."); } catch (Exception e) { Warn("Life raft lights failed: " + e.Message); }
            try { HookEffectsGuns(harmony, asm); } catch (Exception e) { Warn("Gun effects failed: " + e.Message); }
            try { if (!BubblesOff.Init(harmony, asm)) Warn("Sinking bubbles: game members not found; they are not stopped."); } catch (Exception e) { Warn("Sinking bubbles failed: " + e.Message); }
            try { if (!MagazineFx.Init(harmony, asm)) Warn("Magazine explosion effect: game members not found; the game's own effect stays."); } catch (Exception e) { Warn("Magazine explosion effect failed: " + e.Message); }
            try { if (!ColourGrading.Init(harmony, asm)) Warn("Colour grading: game members not found."); } catch (Exception e) { Warn("Colour grading failed: " + e.Message); }
            try { if (!HideUnseen.Init(harmony, asm)) Warn("Hide unobserved targets: game members not found."); } catch (Exception e) { Warn("Hide unobserved targets failed: " + e.Message); }
            try
            {
                var tComp = asm.GetType("SeaPower.Compartments");
                if (tComp != null && FireSmoke.Init(asm))
                {
                    harmony.Patch(tComp.GetMethod("Init", all), postfix: Hm("SmokeInitPostfix"));
                    harmony.Patch(tComp.GetMethod("UpdateFireState", all), postfix: Hm("SmokeFireStatePostfix"));
                    harmony.Patch(tComp.GetMethod("updateFireEffect", all), prefix: Hm("SmokeUpdateEffectPrefix"));
                    harmony.Patch(tComp.GetMethod("CreateFireEffect", all), postfix: Hm("SmokeCreatePostfix"), transpiler: Hm("SmokeCreateTranspiler"));
                    var tFe = asm.GetType("SeaPower.Compartments+FireEffect");
                    var deact = tFe != null ? tFe.GetMethod("Deactivate", all) : null;
                    if (deact != null) harmony.Patch(deact, transpiler: Hm("SmokeDeactivateTranspiler"));
                    else Warn("FireEffect.Deactivate not found: the game erases live fire smoke on a stage change.");
                    var fixedUpdate = tComp.GetMethod("OnFixedUpdate", all);
                    if (fixedUpdate != null) harmony.Patch(fixedUpdate, prefix: Hm("SmokeTickPrefix"));
                    else Warn("Compartments.OnFixedUpdate not found: the fire look by strength is not updated.");
                }
                else Warn("Fire smoke: game members not found; the game's three points and stages are used.");
            }
            catch (Exception e) { Warn("Fire smoke hooks failed: " + e.Message); Trace(e.ToString()); }
            try
            {
                Rgreat.Hub.SettingsHub.Register("alternative-special-effects", () => Loc.T("menu.button"), PluginVersion, 40,
                    anchor => SettingsWindow.Open(anchor as Noesis.UIElement, null), () => Enabled,
                    SettingsWindow.IsDirty, SettingsWindow.CommitKept, SettingsWindow.DiscardKept, SettingsWindow.Hide, SettingsWindow.Kept, SettingsWindow.ShotsRun);
                Rgreat.Hub.SettingsHub.Install(harmony, asm, Trace, () => Loc.Language);
            }
            catch (Exception e) { Warn("Settings menu entry failed: " + e.Message); Trace(e.ToString()); }
            try
            {
                var fm = asm.GetType("SeaPower.FileManager");
                var save = fm == null ? null : fm.GetMethod("SaveDirectories", all);
                if (save != null) harmony.Patch(save, postfix: Hm("ModsSavedPostfix"));
                var ls = asm.GetType("SeaPower.LoadScreen");
                if (ls != null)
                    foreach (var nt in ls.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                        if (nt.Name.StartsWith("<ExecuteLoadScreen>", StringComparison.Ordinal))
                        {
                            var mn = nt.GetMethod("MoveNext", all);
                            if (mn != null) harmony.Patch(mn, prefix: Hm("LoadScreenPrefix"));
                            break;
                        }
            }
            catch (Exception e) { Warn("Mods menu hooks failed: " + e.Message); }
        }
    }
}
