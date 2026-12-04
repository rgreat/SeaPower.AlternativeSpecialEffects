using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace AlternativeSpecialEffects
{
    /// <summary>
    /// The look of the explosion of a magazine (and of the other effects this mod can show on request).
    ///
    /// The mechanics are Alternative Damage Model's: it decides that a magazine explodes and how strong the blast is. It tells this mod the power of the blast
    /// through the AppDomain data <see cref="Channel"/> (a boxed float, BCL type only, so the two mods need no reference to each other; set just before
    /// BaseSystem.ExplodeSystem runs and cleared after it). Here a prefix of EffectsManager.spawnEffect takes the value and puts another effect into the
    /// parameters of that one spawn: by the power the medium or the large ship hit explosion, from <see cref="AmmoFrom"/> the ammunition ship's explosion.
    /// Without this mod the game's own effect is shown; without Alternative Damage Model the channel is never set and nothing here runs.
    ///
    /// The size of an effect: a bigger transform scale does not make a particle effect bigger as a whole (the particles of a world-space system keep their speed, lights and
    /// trails keep their size), so the size is set in the parts of the effect: size, speed and gravity of the particles, their shape, the forces, the lights, the trails, the
    /// offsets of the child emitters and the size-like fields of the scripts. The game pools its effects (an instance comes back), so what was changed is put back (from the
    /// values kept at the first change) when the instance is spawned for anything else.
    ///
    /// Debug tab: plays an effect at the centre of the ship selected in the game, and writes what the effect's sound sources look like to the trace.
    /// </summary>
    static class MagazineFx
    {
        /// <summary>AppDomain data set by Alternative Damage Model: the power of the explosion of a magazine that is going off (float).</summary>
        public const string Channel = "rgreat.blast.power";

        public static Func<bool> IsEnabled = () => false;
        public static Func<float> Scale = () => 1f;
        public static Action<string> Trace = s => { };
        public static Action<string> Log = s => { };

        public const float LargeFrom = 110f, AmmoFrom = 245f;   // blast power: from here the large ship explosion / the ammunition ship's explosion (below LargeFrom: the medium one)
        const string AmmoEffect = "Ammo_ship_explosion_1", AmmoPath = "effects/explosions/emitters/Ammo_ship_explosion_1";

        /// <summary>The effects the Debug tab can play: effect classes of the game (one variant at random) and single emitters.</summary>
        public static readonly string[] TestEffects = {
            "SmallShipHitExplosion", "MediumShipHitExplosion", "LargeShipHitExplosion", "SecondaryExplosions",
            "Ammo_ship_explosion_1", "missile_hit_ship", "missile_hit_ship_2", "missile_hit_ship_3",
            "missile_hit_ship_small_2", "missile_hit_ship_small_3", "missile_hit_ship_small_4",
            "missile_hit_ship_medium", "missile_hit_ship_medium_2",
            "missile_hit_ship_large", "missile_hit_ship_large_2", "missile_hit_ship_large_3", "missile_hit_ship_large_4",
            "bomb_hit_ground_large", "kill_life_raft" };
        static readonly HashSet<string> EffectClasses = new HashSet<string> { "SmallShipHitExplosion", "MediumShipHitExplosion", "LargeShipHitExplosion", "SecondaryExplosions" };

        static Type _tEffect, _tEp;
        static FieldInfo _fEpEffect, _fEffClass, _fEffSingle, _fEffAvail, _fEffIgnored, _fEffScale, _fEffName, _fEffPos, _fEffRot;
        static MethodInfo _mSpawn, _mRpSelected, _mLoadRes;
        static PropertyInfo _pRpInstance;
        static bool _ok;
        static bool _soundNext;           // the next effect spawned is the ammunition explosion: it gets its sound (SpawnedPostfix)
        static float _scaleNext;          // the size of the next effect spawned (0 = none)
        static bool _anyScaled;           // an effect was made bigger / smaller at least once
        static readonly HashSet<string> Reported = new HashSet<string>();

        public static bool Init(Harmony harmony, Assembly asm)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            try
            {
                _tEffect = asm.GetType("SeaPower.Effect"); _tEp = asm.GetType("SeaPower.EffectParameters");
                var tEm = asm.GetType("SeaPower.EffectsManager");
                var tRp = asm.GetType("SeaPower.RenderPosition"); var tSg = asm.GetType("SeaPower.Singleton`1"); var tRl = asm.GetType("SeaPower.ResourceLoader");
                if (_tEffect == null || _tEp == null || tEm == null) { Trace("MagazineFx: game types not found"); return false; }
                _fEpEffect = _tEp.GetField("_effect", all);
                _fEffClass = _tEffect.GetField("_effectClassName", all); _fEffSingle = _tEffect.GetField("_singleEffect", all);
                _fEffAvail = _tEffect.GetField("_isAvailable", all); _fEffIgnored = _tEffect.GetField("_isIgnored", all);
                _fEffScale = _tEffect.GetField("_scale", all); _fEffName = _tEffect.GetField("_name", all);
                _fEffPos = _tEffect.GetField("_position", all); _fEffRot = _tEffect.GetField("_localRotation", all);
                _mSpawn = tEm.GetMethod("spawnEffect", all);
                var spawnObj = tEm.GetMethod("SpawnEffectObject", all);
                if (tRp != null && tSg != null)
                {
                    _mRpSelected = tRp.GetMethod("getSelectedObject", all, null, Type.EmptyTypes, null);
                    _pRpInstance = tSg.MakeGenericType(tRp).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                }
                if (tRl != null) _mLoadRes = tRl.GetMethod("getGameObjectResource", BindingFlags.Instance | BindingFlags.Public);
                _ok = _fEpEffect != null && _fEffClass != null && _fEffSingle != null && _mSpawn != null && spawnObj != null;
                if (!_ok) { Trace("MagazineFx: game members not found; the magazine explosion keeps the game's effect"); return false; }
                harmony.Patch(_mSpawn, prefix: new HarmonyMethod(typeof(MagazineFx).GetMethod(nameof(SpawnPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                harmony.Patch(spawnObj, postfix: new HarmonyMethod(typeof(MagazineFx).GetMethod(nameof(SpawnedPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                return true;
            }
            catch (Exception e) { Trace("MagazineFx.Init: " + e.Message); return false; }
        }

        // Size of Ammo_ship_explosion_1 by the power of the blast: 0.1 at AmmoFrom up to 0.25 at AmmoPowerMax and above, on a logarithmic curve
        // (equal steps of the power ratio give equal steps of the size). Multiplied by the setting Magazine effect size.
        public const float AmmoSizeMin = 0.1f, AmmoSizeMax = 0.25f, LargeSize = 0.75f, AmmoSizeFrom = 350f, AmmoPowerMax = 850f;   // the size curve: 0.1 up to the power AmmoSizeFrom, 0.25 at AmmoPowerMax
        public static float AmmoSize(float power)
        {
            float t = (float)(Math.Log(Math.Max(power, AmmoSizeFrom) / AmmoSizeFrom) / Math.Log(AmmoPowerMax / AmmoSizeFrom));
            return AmmoSizeMin + (AmmoSizeMax - AmmoSizeMin) * Math.Max(0f, Math.Min(1f, t));
        }

        // ------------------------------------------------------------ the effect of a magazine explosion

        static void SpawnPrefix(object ep)
        {
            if (!_ok || ep == null) return;
            try
            {
                var data = AppDomain.CurrentDomain.GetData(Channel);
                if (!(data is float)) return;
                float power = (float)data;
                Trace("MagazineFx: spawnEffect during a magazine explosion, blast power " + power.ToString("0") + ", effect " + (_fEffName == null || _fEpEffect.GetValue(ep) == null ? "?" : _fEffName.GetValue(_fEpEffect.GetValue(ep))) + ", enabled " + IsEnabled());
                AppDomain.CurrentDomain.SetData(Channel, null);   // only the first effect of this explosion: the secondary explosion's
                if (power <= 0f || !IsEnabled()) return;
                var orig = _fEpEffect.GetValue(ep);
                if (orig == null) return;
                string cls = power >= AmmoFrom ? AmmoEffect : power >= LargeFrom ? "LargeShipHitExplosion" : "MediumShipHitExplosion";
                var clone = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(_tEffect);
                foreach (var f in _tEffect.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) f.SetValue(clone, f.GetValue(orig));
                if (cls == AmmoEffect) { _fEffClass.SetValue(clone, ""); _fEffSingle.SetValue(clone, LoadEffect(AmmoPath)); }
                else { _fEffClass.SetValue(clone, cls); _fEffSingle.SetValue(clone, null); }
                if (_fEffAvail != null) _fEffAvail.SetValue(clone, true);
                if (_fEffIgnored != null) _fEffIgnored.SetValue(clone, false);
                _fEpEffect.SetValue(ep, clone);
                float k = Scale();
                if (cls == "LargeShipHitExplosion") k *= LargeSize;   // the large ship explosion is a bit smaller for a magazine
                if (cls == AmmoEffect) k *= AmmoSize(power);   // the ammunition ship's explosion is huge: its own size by the power of the blast
                _soundNext = cls == AmmoEffect;
                _scaleNext = k == 1f ? 0f : Math.Max(0.001f, k);   // the effect the game spawns next is made this much bigger (SpawnedPostfix)
                Log("Magazine explosion effect: " + cls + (k == 1f ? "" : " x" + k.ToString("0.##")) + " (blast power " + power.ToString("0") + ")");
            }
            catch (Exception e) { Trace("MagazineFx.SpawnPrefix: " + e.Message); }
        }

        /// <summary>Postfix of EffectsManager.SpawnEffectObject: the effect spawned right after a size was asked for gets it; a pooled instance that had one gets its own size back.</summary>
        static void SpawnedPostfix(GameObject __result)
        {
            var go = __result;
            if (_soundNext) { _soundNext = false; if (go != null) AmmoSound(go.transform.position); }
            if (go == null) return;
            if (_scaleNext > 0f)
            {
                float k = _scaleNext; _scaleNext = 0f;
                try { SetSize(go, k); } catch (Exception e) { Trace("MagazineFx.SpawnedPostfix: " + e.Message); }
            }
            else if (_anyScaled)
            {
                SizeRec r;
                if (SizeRecs.TryGetValue(go, out r) && r.Scaled) { try { SetSize(go, 1f); } catch (Exception e) { Trace("MagazineFx.SpawnedPostfix (back): " + e.Message); } }
            }
        }

        /// <summary>The game's prefab of a single effect, by its resource path.</summary>
        static object LoadEffect(string path)
        {
            try
            {
                var tRl = _mLoadRes.DeclaringType; var tSg = _tEffect.Assembly.GetType("SeaPower.Singleton`1");
                var inst = tSg.MakeGenericType(tRl).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
                var prefab = _mLoadRes.Invoke(inst, _mLoadRes.GetParameters().Length == 2 ? new object[] { path, true } : new object[] { path });
                if (Reported.Add(path)) AudioReport(path, prefab);
                return prefab;
            }
            catch (Exception e) { Trace("MagazineFx.LoadEffect: " + e.Message); return null; }
        }

        // ------------------------------------------------------------ the size of an effect

        sealed class SizeRec { public readonly List<Action<float>> Set = new List<Action<float>>(); public bool Scaled; }
        static readonly ConditionalWeakTable<GameObject, SizeRec> SizeRecs = new ConditionalWeakTable<GameObject, SizeRec>();
        static readonly System.Text.RegularExpressions.Regex SizeName = new System.Text.RegularExpressions.Regex("radius|size|scale|width|height|speed|distance|range|length|expansion", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        static SizeRec BuildSize(GameObject go)
        {
            var r = new SizeRec();
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var p = ps;
                float sz = p.main.startSizeMultiplier, sp = p.main.startSpeedMultiplier, gr = p.main.gravityModifierMultiplier;
                r.Set.Add(k => { var m = p.main; m.startSizeMultiplier = sz * k; m.startSpeedMultiplier = sp * k; m.gravityModifierMultiplier = gr * k; });
                if (p.main.startSize3D) { float x = p.main.startSizeXMultiplier, y = p.main.startSizeYMultiplier, z = p.main.startSizeZMultiplier; r.Set.Add(k => { var m = p.main; m.startSizeXMultiplier = x * k; m.startSizeYMultiplier = y * k; m.startSizeZMultiplier = z * k; }); }
                if (p.shape.enabled) { var sc = p.shape.scale; var po = p.shape.position; r.Set.Add(k => { var s = p.shape; s.scale = sc * k; s.position = po * k; }); }
                if (p.trails.enabled) { float tw = p.trails.widthOverTrailMultiplier; r.Set.Add(k => { var t = p.trails; t.widthOverTrailMultiplier = tw * k; }); }
                var rend = p.GetComponent<ParticleSystemRenderer>();
                if (rend != null) { float mx = rend.maxParticleSize, ls = rend.lengthScale; r.Set.Add(k => { rend.maxParticleSize = Math.Min(mx * k, 1000f); rend.lengthScale = ls * k; }); }
                if (p.velocityOverLifetime.enabled) { float x = p.velocityOverLifetime.xMultiplier, y = p.velocityOverLifetime.yMultiplier, z = p.velocityOverLifetime.zMultiplier; r.Set.Add(k => { var v = p.velocityOverLifetime; v.xMultiplier = x * k; v.yMultiplier = y * k; v.zMultiplier = z * k; }); }
                if (p.forceOverLifetime.enabled) { float x = p.forceOverLifetime.xMultiplier, y = p.forceOverLifetime.yMultiplier, z = p.forceOverLifetime.zMultiplier; r.Set.Add(k => { var v = p.forceOverLifetime; v.xMultiplier = x * k; v.yMultiplier = y * k; v.zMultiplier = z * k; }); }
                if (p.limitVelocityOverLifetime.enabled) { float lm = p.limitVelocityOverLifetime.limitMultiplier; r.Set.Add(k => { var v = p.limitVelocityOverLifetime; v.limitMultiplier = lm * k; }); }
                if (p.noise.enabled) { float st = p.noise.strengthMultiplier; r.Set.Add(k => { var v = p.noise; v.strengthMultiplier = st * k; }); }
            }
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {   // where the parts sit: the offsets of the child emitters from the root
                if (t == go.transform) continue;
                var tt = t; var lp = tt.localPosition; r.Set.Add(k => tt.localPosition = lp * k);
            }
            foreach (var l in go.GetComponentsInChildren<Light>(true)) { var li = l; float range = li.range; r.Set.Add(k => li.range = range * k); }
            foreach (var t in go.GetComponentsInChildren<TrailRenderer>(true)) { var tr = t; float w = tr.widthMultiplier; r.Set.Add(k => tr.widthMultiplier = w * k); }
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                var mbc = mb;
                foreach (var f in mb.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (f.FieldType != typeof(float) || !SizeName.IsMatch(f.Name)) continue;
                    var fi = f; float v0 = (float)fi.GetValue(mbc);
                    r.Set.Add(k => fi.SetValue(mbc, v0 * k));
                }
            }
            return r;
        }

        static void SetSize(GameObject go, float k)
        {
            SizeRec r;
            if (!SizeRecs.TryGetValue(go, out r)) { if (k == 1f) return; r = BuildSize(go); SizeRecs.Add(go, r); }
            foreach (var a in r.Set) { try { a(k); } catch { } }
            r.Scaled = k != 1f;
            if (r.Scaled) _anyScaled = true;
        }

        // ------------------------------------------------------------ diagnostics and the test of an effect (Debug tab)

        static object GameSingleton(string typeName)
        {
            var asm = _tEffect.Assembly;
            var t = asm.GetType("SeaPower." + typeName); var tSg = asm.GetType("SeaPower.Singleton`1");
            return tSg.MakeGenericType(t).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
        }

        /// <summary>The audio sources and the scripts of an effect's prefab, as the game's effect sound code (PlaySoundDistanceBased.PreparePrefab) sees them, into the trace.</summary>
        public static void AudioReport(string label, object prefab)
        {
            try
            {
                var go = prefab as GameObject;
                if (go == null) { Trace("Effect audio [" + label + "]: no prefab"); return; }
                var sb = new System.Text.StringBuilder();
                sb.Append("Effect audio [").Append(label).Append("]: components on the root:");
                foreach (var c in go.GetComponents(typeof(Component))) sb.Append(' ').Append(c == null ? "null" : c.GetType().Name);
                Trace(sb.ToString());
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    var fs = new System.Text.StringBuilder();
                    foreach (var f in mb.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                        if (f.FieldType == typeof(float)) fs.Append(' ').Append(f.Name).Append('=').Append(((float)f.GetValue(mb)).ToString("0.###")).Append(SizeName.IsMatch(f.Name) ? "*" : "");
                    if (fs.Length > 0) Trace("  script " + mb.GetType().Name + " floats (* = scaled with the size):" + fs);
                }
                var tAs = Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule");
                if (tAs == null) { Trace("Effect audio [" + label + "]: no AudioModule"); return; }
                var srcs = go.GetComponentsInChildren(tAs, true);
                Trace("Effect audio [" + label + "]: " + srcs.Length + " audio source(s)");
                foreach (var s in srcs)
                {
                    object clip = tAs.GetProperty("clip").GetValue(s, null);
                    string cn = clip == null ? "(none)" : ((UnityEngine.Object)clip).name;
                    bool en = (bool)tAs.GetProperty("enabled").GetValue(s, null), awake = (bool)tAs.GetProperty("playOnAwake").GetValue(s, null), loop = (bool)tAs.GetProperty("loop").GetValue(s, null);
                    string l = cn.ToLowerInvariant();
                    bool oneShot = clip != null && !loop && !l.Contains("underwater") && !l.Contains("submissilelaunch") && !(l.StartsWith("torpedo_") && !l.StartsWith("torpedo_surface")) && !l.Contains("sonar") && !l.Contains("noisemaker") && !l.Contains("eng");
                    bool managed = en && awake && (oneShot && !l.StartsWith("thunder") || loop && l == "fire_loop");
                    Trace("  source '" + ((Component)s).gameObject.name + "': clip " + cn + ", enabled " + en + ", playOnAwake " + awake + ", loop " + loop +
                          ", volume " + tAs.GetProperty("volume").GetValue(s, null) + ", mute " + tAs.GetProperty("mute").GetValue(s, null) +
                          ", distance " + tAs.GetProperty("minDistance").GetValue(s, null) + ".." + tAs.GetProperty("maxDistance").GetValue(s, null) +
                          ", active " + ((Component)s).gameObject.activeSelf + " -> " + (managed ? "played by the game's effect sound" : "NOT played by the game's effect sound"));
                }
            }
            catch (Exception e) { Trace("MagazineFx.AudioReport: " + e.Message); }
        }

        // ------------------------------------------------------------ the sound of the ammunition explosion
        // The effect's prefab is silent. The sound is the one of a big missile hit (explosion_very_large, else explosion_large), taken with its settings from an
        // AudioSource of the game's effects, and played by the game's own distance sound (delay by distance, far clip): once, and two quieter, lower echoes.
        const float EchoGap = 0.1f;
        static readonly float[] EchoVolume = { 1f, 0.6f, 0.35f }, EchoPitch = { 1f, 0.93f, 0.86f };
        static UnityEngine.Object _soundOwner;   // the EffectsManager the donor came from
        static object _donor;                    // its AudioSource

        static object FindSoundDonor(object em)
        {
            if (_donor != null && _soundOwner != null && ReferenceEquals(_soundOwner, em)) return _donor;
            _donor = null; _soundOwner = em as UnityEngine.Object;
            var tAs = Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule");
            var dict = R.F(em, "_effectsDictionary") as System.Collections.IDictionary;
            if (dict == null || tAs == null) return null;
            object big = null, large = null;
            foreach (System.Collections.DictionaryEntry de in dict)
            {
                var g = de.Value as GameObject;
                if (g == null) continue;
                foreach (var a in g.GetComponentsInChildren(tAs, true))
                {
                    var cl = R.P(a, "clip") as UnityEngine.Object;
                    if (cl == null) continue;
                    if (cl.name == "explosion_very_large") { big = a; break; }
                    if (large == null && cl.name == "explosion_large") large = a;
                }
                if (big != null) break;
            }
            _donor = big ?? large;
            if (_donor == null) Trace("MagazineFx: no explosion_very_large / explosion_large sound among the effects: the ammunition explosion stays silent");
            return _donor;
        }

        static void AmmoSound(Vector3 pos)
        {
            try
            {
                var em = GameSingleton("EffectsManager");
                var donor = em == null ? null : FindSoundDonor(em);
                var tAs = Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule");
                var ds = em == null ? null : R.P(em, "DistanceSound");
                if (donor == null || ds == null || tAs == null) return;
                var tTime = _tEffect.Assembly.GetType("SeaPower.GameTime");
                double now = Convert.ToDouble(tTime.GetProperty("missionElapsedTime", BindingFlags.Static | BindingFlags.Public).GetValue(null, null));
                for (int i = 0; i < EchoVolume.Length; i++)
                {
                    var tmp = new GameObject("Magazine explosion sound");
                    tmp.transform.position = pos;
                    var a = tmp.AddComponent(tAs);
                    foreach (var n in new[] { "clip", "spatialBlend", "rolloffMode", "minDistance", "maxDistance", "spread", "reverbZoneMix", "priority", "outputAudioMixerGroup" }) R.SetP(a, n, R.P(donor, n));
                    R.SetP(a, "playOnAwake", false); R.SetP(a, "loop", false);
                    R.SetP(a, "volume", Math.Min(1f, R.Fl(R.P(donor, "volume")) * EchoVolume[i]));
                    R.SetP(a, "pitch", EchoPitch[i]);
                    if (i == 0)
                    {
                        var pw = em.GetType().GetMethod("PlayWorldSound", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        pw.Invoke(em, new object[] { a });   // the first one also finds the game's mixer group for the echoes
                    }
                    else
                    {
                        var group = R.F(em, "_sfxGroup");
                        R.Call(ds, "Play", a, now + EchoGap * i, R.P(a, "outputAudioMixerGroup") ?? group, false);
                    }
                    UnityEngine.Object.Destroy(tmp);
                }
                var cl = R.P(donor, "clip") as UnityEngine.Object;
                Trace("MagazineFx: ammunition explosion sound: clip " + (cl == null ? "?" : cl.name) + ", volume " + R.Fl(R.P(donor, "volume")).ToString("0.##") + ", " + EchoVolume.Length + " plays (echo every " + EchoGap + " s) at " + pos.ToString("0.#"));
            }
            catch (Exception e) { Trace("MagazineFx.AmmoSound: " + e.Message); }
        }

        /// <summary>The Debug tab's button: plays the effect at the size given at the centre of the ship selected in the game.</summary>
        public static void TestEffect(string name, float size)
        {
            try
            {
                if (!_ok) { Log("Test effect: the game's effect members were not found"); return; }
                object unit = null;
                try { var rp = _pRpInstance == null ? null : _pRpInstance.GetValue(null, null); unit = rp == null || _mRpSelected == null ? null : _mRpSelected.Invoke(rp, null); } catch { }
                var comp = unit as Component;
                if (comp == null) { Log("Test effect: select a ship first"); return; }
                var tr = comp.transform;
                if (string.IsNullOrEmpty(name)) name = AmmoEffect;
                bool isClass = EffectClasses.Contains(name);
                object prefab = null;
                if (!isClass)
                {
                    string path = "effects/explosions/emitters/" + name;
                    prefab = LoadEffect(path);
                    if (prefab == null) { Log("Test effect: no effect " + path); return; }
                    AudioReport(path + " (test)", prefab);
                }
                object eff = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(_tEffect);
                if (_fEffName != null) _fEffName.SetValue(eff, name);
                _fEffClass.SetValue(eff, isClass ? name : "");
                _fEffSingle.SetValue(eff, isClass ? null : prefab);
                if (_fEffAvail != null) _fEffAvail.SetValue(eff, true);
                if (_fEffIgnored != null) _fEffIgnored.SetValue(eff, false);
                if (_fEffPos != null) _fEffPos.SetValue(eff, Vector3.zero);
                if (_fEffRot != null) _fEffRot.SetValue(eff, Vector3.zero);
                if (_fEffScale != null) _fEffScale.SetValue(eff, Vector3.zero);
                var ctor = _tEp.GetConstructor(new[] { _tEffect, typeof(Transform), typeof(Vector3), typeof(bool), typeof(float) });
                var ep = ctor.Invoke(new object[] { eff, tr, tr.position, true, 1f });
                var em = GameSingleton("EffectsManager");
                _scaleNext = size == 1f ? 0f : Math.Max(0.001f, size);
                _soundNext = name == AmmoEffect;
                GameObject go;
                try { go = _mSpawn.Invoke(em, new object[] { ep, -1f }) as GameObject; } finally { _scaleNext = 0f; _soundNext = false; }
                if (go != null)
                {
                    var ps = go.GetComponent<ParticleSystem>();
                    if (ps != null) ps.Play();
                }
                Log("Test effect " + name + (size == 1f ? "" : " x" + size.ToString("0.##")) + " at " + tr.name + (go == null ? ": NOT spawned" : ""));
            }
            catch (Exception e) { Trace("MagazineFx.TestEffect: " + e); Log("Test effect failed: " + e.Message); }
        }
    }
}
